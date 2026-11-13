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

    /// Describes one inbound pawn whose numeric ID changed. The saved name is
    /// included so a relationship snapshot can be updated only when it really
    /// points at that pawn, not at an unrelated thing that reused the old ID.
    public sealed class PawnIdRemap
    {
        public readonly int PreviousId;
        public readonly int NewId;
        public readonly Name PawnName;
        public readonly Gender PawnGender;

        public PawnIdRemap(int previousId, int newId, Name pawnName)
            : this(previousId, newId, pawnName, Gender.None)
        {
        }

        public PawnIdRemap(int previousId, int newId, Name pawnName, Gender pawnGender)
        {
            this.PreviousId = previousId;
            this.NewId = newId;
            this.PawnName = pawnName;
            this.PawnGender = pawnGender;
        }
    }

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
            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead))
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

    /// Gives imported pawns a destination-world thingIDNumber when their saved ID
    /// is already used by another pawn. Cross-world buffers carry IDs from the
    /// origin save's sequence, which can collide with unrelated pawns here.
    public static int RemapCollidingPawnThingIds(IEnumerable<Pawn> importedPawns)
    {
        return RemapCollidingPawnThingIds(importedPawns, out _);
    }

    public static int RemapCollidingPawnThingIds(
        IEnumerable<Pawn> importedPawns,
        out List<PawnIdRemap> remaps)
    {
        remaps = new List<PawnIdRemap>();

        if (importedPawns == null || Find.UniqueIDsManager == null)
        {
            return 0;
        }

        List<Pawn> inbound = importedPawns.Where(pawn => pawn != null).ToList();

        if (inbound.Count == 0)
        {
            return 0;
        }

        // Pawn.GetHashCode() uses thingIDNumber, so use reference identity: two
        // distinct imported pawns with the same ID must still both be considered.
        var inboundSet = new HashSet<Pawn>(inbound, ReferenceEqualityComparer.Instance);
        var usedIds = new HashSet<int>();

        foreach (Pawn pawn in PawnsFinder.All_AliveOrDead)
        {
            if (pawn != null && !inboundSet.Contains(pawn))
            {
                usedIds.Add(pawn.thingIDNumber);
            }
        }

        foreach (Pawn pawn in Find.WorldPawns.AllPawnsAliveOrDead)
        {
            if (pawn != null && !inboundSet.Contains(pawn))
            {
                usedIds.Add(pawn.thingIDNumber);
            }
        }

        int remappedCount = 0;

        foreach (Pawn pawn in inbound)
        {
            if (usedIds.Add(pawn.thingIDNumber))
            {
                continue;
            }

            int previousId = pawn.thingIDNumber;
            int newId;

            do
            {
                newId = Find.UniqueIDsManager.GetNextThingID();
            }
            while (!usedIds.Add(newId));

            pawn.thingIDNumber = newId;
            remaps.Add(new PawnIdRemap(previousId, newId, pawn.Name, pawn.gender));
            remappedCount++;

            Log.Warning(
                $"[Stargate] Remapped duplicate pawn thingID {previousId} -> {newId} " +
                $"({pawn.LabelShortCap}) to avoid cross-world ID collisions."
            );
        }

        return remappedCount;
    }

    /// Rewrites snapshot relation IDs after their pawns were remapped. A
    /// name check prevents a relation from being reassigned to a different
    /// pawn that merely shared the old numeric ID.
    public static int ApplyPawnIdRemapsToRelationships(
        IEnumerable<StargateRelation> relationships,
        IReadOnlyList<PawnIdRemap> remaps)
    {
        if (relationships == null || remaps == null || remaps.Count == 0)
        {
            return 0;
        }

        var remapsByPreviousId = new Dictionary<int, List<PawnIdRemap>>();

        foreach (PawnIdRemap remap in remaps)
        {
            if (!remapsByPreviousId.TryGetValue(remap.PreviousId, out List<PawnIdRemap> candidates))
            {
                candidates = new List<PawnIdRemap>();
                remapsByPreviousId[remap.PreviousId] = candidates;
            }

            candidates.Add(remap);
        }

        int updatedCount = 0;

        foreach (StargateRelation relationship in relationships)
        {
            if (relationship == null
                || !remapsByPreviousId.TryGetValue(relationship.pawnID, out List<PawnIdRemap> candidates))
            {
                continue;
            }

            PawnIdRemap match;

            if (candidates.Count == 1)
            {
                // The saved ID is the strongest evidence available: exactly one
                // inbound pawn held it, so this entry belongs to that pawn. A
                // nickname or given-name change during transit must not strand
                // the entry on an ID that is about to belong to someone else.
                match = candidates[0];
            }
            else
            {
                List<PawnIdRemap> matchingCandidates = candidates.Where(candidate =>
                    (relationship.pawnGender == Gender.None
                        || candidate.PawnGender == Gender.None
                        || candidate.PawnGender == relationship.pawnGender)
                    && StargatePawnIdentity.NamesMatch(candidate.PawnName, relationship.pawnName)).ToList();

                // Preserve an exact full-name match when it uniquely identifies
                // the target. Otherwise a shared old ID and first/nick names are
                // insufficient when more than one inbound pawn fits.
                List<PawnIdRemap> exactCandidates = matchingCandidates.Where(candidate =>
                    StargatePawnIdentity.NamesEqual(candidate.PawnName, relationship.pawnName)).ToList();

                match = exactCandidates.Count == 1
                    ? exactCandidates[0]
                    : exactCandidates.Count > 1 || matchingCandidates.Count != 1
                        ? null
                        : matchingCandidates[0];
            }

            if (match == null || relationship.pawnID == match.NewId)
            {
                continue;
            }

            relationship.pawnID = match.NewId;
            updatedCount++;
        }

        return updatedCount;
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
