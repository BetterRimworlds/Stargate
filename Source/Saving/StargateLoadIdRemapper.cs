// ==== Source/Saving/StargateLoadIdRemapper.cs ====
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
using BetterRimworlds.Stargate.Services;

namespace BetterRimworlds.Stargate.Saving;

/// Remaps load-reference IDs on things imported through the Stargate buffer.
///
/// Cross-world wormholes deep-load pawns from another save's ID space. Hediff
/// loadIDs are preserved from the origin world and are not coordinated with the
/// destination's UniqueIDsManager. That produces collisions such as:
///
///   Cannot register GateTravelerImplant ... id=Hediff_98472
///   Id already used by GateTravelerImplant ...
///
/// Always reassign imported hediff and gene loadIDs from the destination world's
/// sequences so future allocations cannot reuse them.
public static class StargateLoadIdRemapper
{
    private static readonly FieldInfo NextGeneIdField = typeof(UniqueIDsManager)
        .GetField("nextGeneID", BindingFlags.Instance | BindingFlags.NonPublic);

    public static void RemapImportedThingLoadIds(IEnumerable<Thing> things)
    {
        if (things == null)
        {
            return;
        }

        if (Find.UniqueIDsManager == null)
        {
            Log.Warning(
                "[Stargate] Cannot remap imported loadIDs: UniqueIDsManager is null."
            );
            return;
        }

        List<Thing> imported = things.ToList();
        // Genes exist only from RimWorld 1.4 (Biotech) onward.
#if !RIMWORLD12 && !RIMWORLD13
        List<Gene> importedGenes = imported.Select(thing => thing is Pawn pawn
                ? pawn : (thing as Corpse)?.InnerPawn)
            .Where(pawn => pawn?.genes != null)
            .SelectMany(pawn => pawn.genes.GenesListForReading)
            .Where(gene => gene != null).Distinct().ToList();

        if (importedGenes.Count > 0)
        {
            // Older imports may already have left IDs above the destination's
            // counter. Move past every occupied ID, not just today's collisions,
            // so later vanilla allocations remain safe too. Include the inbound
            // IDs to give every imported gene a genuinely fresh identity.
            int highestId = importedGenes.Max(gene => gene.loadID);
            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Concat(StargateOffworldTravelers.All))
            {
                if (pawn?.genes == null)
                {
                    continue;
                }

                foreach (Gene gene in pawn.genes.GenesListForReading)
                {
                    if (gene != null && gene.loadID > highestId)
                    {
                        highestId = gene.loadID;
                    }
                }
            }

            if (NextGeneIdField == null || NextGeneIdField.FieldType != typeof(int))
            {
                throw new InvalidOperationException("[Stargate] Cannot safely remap genes: UniqueIDsManager.nextGeneID is unavailable.");
            }

            int currentNextId = (int)NextGeneIdField.GetValue(Find.UniqueIDsManager);
            long nextId = Math.Max((long)currentNextId, (long)highestId + 1);
            // Vanilla resets the counter to zero when incrementing to MaxValue.
            // Check in long arithmetic before changing any IDs or the counter,
            // and reserve room for one subsequent vanilla allocation too.
            if (currentNextId < 0 || nextId + importedGenes.Count >= int.MaxValue - 1L)
            {
                throw new InvalidOperationException("[Stargate] Cannot safely remap genes: the gene ID sequence is exhausted.");
            }

            // Advance in constant time rather than consuming potentially billions
            // of IDs. Still allocate every assigned ID through the game manager.
            NextGeneIdField.SetValue(Find.UniqueIDsManager, (int)nextId);
            foreach (Gene gene in importedGenes)
            {
                gene.loadID = Find.UniqueIDsManager.GetNextGeneID();
            }

            Log.Message($"[Stargate] Remapped {importedGenes.Count} gene loadID(s) for imported Stargate cargo.");
        }
#endif

        int remappedCount = 0;

        foreach (Thing thing in imported)
        {
            remappedCount += RemapThingTree(thing);
        }

        if (remappedCount > 0)
        {
            Log.Message(
                $"[Stargate] Remapped {remappedCount} hediff loadID(s) for imported Stargate cargo."
            );
        }
    }

    private sealed class ReferenceEqualityComparer : IEqualityComparer<Pawn>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

        public bool Equals(Pawn x, Pawn y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(Pawn obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }

    public static int RemapPawnHediffLoadIds(Pawn pawn)
    {
        if (pawn?.health?.hediffSet?.hediffs == null)
        {
            return 0;
        }

        if (Find.UniqueIDsManager == null)
        {
            return 0;
        }

        int remappedCount = 0;

        foreach (Hediff hediff in pawn.health.hediffSet.hediffs)
        {
            if (hediff == null)
            {
                continue;
            }

            // Verb-giving hediff comps (ArchotechArm etc.) own a VerbTracker.
            // Their verbs persist IDs derived from the hediff ID (for example,
            // Hediff_12160_0_0_Smash), so keep those IDs in sync when the
            // hediff is moved into the destination world's ID space.
            string previousUniqueId = hediff.GetUniqueLoadID();
            int previousId = hediff.loadID;
            hediff.loadID = Find.UniqueIDsManager.GetNextHediffID();
            remappedCount++;

            remappedCount += RemapOwnedVerbLoadIds(hediff, previousUniqueId);

            if (Prefs.DevMode && previousId >= 0)
            {
                Log.Message(
                    $"[Stargate] Remapped hediff loadID {previousId} -> {hediff.loadID} " +
                    $"({hediff.def?.defName} on {pawn.LabelShortCap})."
                );
            }
        }

        return remappedCount;
    }

    /// Keeps hediff-owned verb loadIDs in sync after the hediff's own loadID
    /// changes. Verbs live on <see cref="HediffComp_VerbGiver"/> (not Hediff),
    /// and their loadIDs are prefixed by the parent hediff unique ID
    /// (for example Hediff_12160_0_0_Smash). Both import remapping and
    /// duplicate-save recovery must rewrite them before cross-ref registration.
    public static int RemapOwnedVerbLoadIds(
        Hediff hediff,
        string previousUniqueId)
    {
        if (hediff is not HediffWithComps hediffWithComps
            || hediffWithComps.comps == null
            || previousUniqueId.NullOrEmpty())
        {
            return 0;
        }

        string newUniqueId = hediff.GetUniqueLoadID();
        int remappedCount = 0;

        foreach (HediffComp comp in hediffWithComps.comps)
        {
            if (comp is not HediffComp_VerbGiver verbGiver
                || verbGiver.verbTracker?.AllVerbs == null)
            {
                continue;
            }

            foreach (Verb verb in verbGiver.verbTracker.AllVerbs)
            {
                if (verb == null || verb.loadID.NullOrEmpty())
                {
                    continue;
                }

                if (!verb.loadID.StartsWith(previousUniqueId))
                {
                    continue;
                }

                string suffix = verb.loadID.Substring(previousUniqueId.Length);
                verb.loadID = newUniqueId + suffix;
                remappedCount++;
            }
        }

        return remappedCount;
    }

    private static int RemapThingTree(Thing thing)
    {
        if (thing == null)
        {
            return 0;
        }

        int remappedCount = 0;

        if (thing is Pawn pawn)
        {
            remappedCount += RemapPawnHediffLoadIds(pawn);
        }
        else if (thing is Corpse corpse && corpse.InnerPawn != null)
        {
            remappedCount += RemapPawnHediffLoadIds(corpse.InnerPawn);
        }

        return remappedCount;
    }
}
