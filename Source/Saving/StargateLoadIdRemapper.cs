// ==== Source/Saving/StargateLoadIdRemapper.cs ====
using System;
using System.Collections;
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
/// Cross-world wormholes deep-load pawns and cargo from another save's ID space.
/// Imported hediff loadIDs, gene loadIDs, non-pawn ThingIDs, and owned verb
/// loadIDs are not coordinated with the destination's UniqueIDsManager and would
/// otherwise collide during subsequent save/reload.
///
/// Always reassign imported hediff loadIDs, gene loadIDs, and non-pawn ThingIDs
/// (plus their owned verb loadIDs) from the destination world's sequences while
/// preserving Pawn ThingIDs under PawnThingIdClashPolicy.
public static class StargateLoadIdRemapper
{
    private static readonly FieldInfo NextGeneIdField = typeof(UniqueIDsManager)
        .GetField("nextGeneID", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo VerbTrackerVerbsField = typeof(VerbTracker)
        .GetField("verbs", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly PropertyInfo WorldObjectsProperty =
        typeof(Find).GetProperty("WorldObjects");

    private static readonly FieldInfo HaulSourcesField = typeof(ListerThings)
        .GetField("haulSources", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly Dictionary<Type, PropertyInfo> AllThingsProperties =
        new Dictionary<Type, PropertyInfo>();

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

        List<Thing> imported = EnumerateThingTree(things).ToList();
        // Genes exist only from RimWorld 1.4 (Biotech) onward.
#if !RIMWORLD12 && !RIMWORLD13
        List<Gene> importedGenes = imported.OfType<Pawn>()
            .Where(pawn => pawn.genes != null)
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

        foreach (Pawn pawn in imported.OfType<Pawn>())
        {
            remappedCount += RemapPawnHediffLoadIds(pawn);
        }

        if (remappedCount > 0)
        {
            Log.Message(
                $"[Stargate] Remapped {remappedCount} hediff loadID(s) for imported Stargate cargo."
            );
        }
    }

    /// Recursively walks every Thing imported by a Stargate recall batch —
    /// top-level cargo, pawn apparel, equipment, inventory, carried things,
    /// corpses, and nested IThingHolder containers — and assigns every non-pawn
    /// Thing a fresh destination-world ThingID while remapping owned verb
    /// loadIDs and any queued pending-biocode keys in lockstep.
    ///
    /// Arriving Pawn ThingIDs are never modified here (they are governed by
    /// PawnThingIdClashPolicy), and newly allocated IDs never collide with
    /// existing destination-world Things or arriving pawns.
    public static int RemapImportedNonPawnThingIds(
        IEnumerable<Thing> roots,
        IEnumerable<Thing> extraOccupiedRoots = null,
        IDictionary<string, string> pendingBiocodesToRekey = null)
    {
        if (roots == null)
        {
            return 0;
        }

        if (Find.UniqueIDsManager == null)
        {
            Log.Warning(
                "[Stargate] Cannot remap imported non-pawn ThingIDs: UniqueIDsManager is null."
            );
            return 0;
        }

        List<Thing> rootList = roots.Where(thing => thing != null).ToList();
        if (rootList.Count == 0)
        {
            return 0;
        }

        IEnumerable<Thing> occupiedRoots = extraOccupiedRoots == null
            ? rootList
            : rootList.Concat(extraOccupiedRoots);
        HashSet<int> occupiedIds = CollectOccupiedThingIds(occupiedRoots);

        Dictionary<string, string> rekeyedPending = null;
        HashSet<string> rekeyedOldKeys = null;
        int remappedThings = 0;
        int remappedVerbs = 0;

        foreach (Thing thing in EnumerateThingTree(rootList))
        {
            if (thing is Pawn)
            {
                continue;
            }

            if (!AssignFreshNonPawnThingId(
                thing,
                occupiedIds,
                out string previousUniqueLoadId,
                out string newUniqueLoadId,
                out int verbCount))
            {
                continue;
            }

            remappedThings++;
            remappedVerbs += verbCount;

            if (pendingBiocodesToRekey != null
                && !string.IsNullOrEmpty(previousUniqueLoadId)
                && !string.IsNullOrEmpty(newUniqueLoadId)
                && pendingBiocodesToRekey.TryGetValue(previousUniqueLoadId, out string codedPawnLoadId))
            {
                rekeyedPending ??= new Dictionary<string, string>(StringComparer.Ordinal);
                rekeyedOldKeys ??= new HashSet<string>(StringComparer.Ordinal);
                rekeyedPending[newUniqueLoadId] = codedPawnLoadId;
                rekeyedOldKeys.Add(previousUniqueLoadId);
            }
        }

        if (rekeyedOldKeys != null && pendingBiocodesToRekey != null)
        {
            foreach (string oldKey in rekeyedOldKeys)
            {
                pendingBiocodesToRekey.Remove(oldKey);
            }

            foreach (KeyValuePair<string, string> entry in rekeyedPending)
            {
                pendingBiocodesToRekey[entry.Key] = entry.Value;
            }
        }

        if (remappedThings > 0)
        {
            string verbNote = remappedVerbs > 0
                ? $" and {remappedVerbs} owned verb loadID(s)"
                : string.Empty;
            Log.Message(
                $"[Stargate] Remapped {remappedThings} imported non-pawn ThingID(s){verbNote} "
                + "for Stargate recall."
            );
        }

        return remappedThings;
    }

    internal static bool AssignFreshNonPawnThingId(
        Thing thing,
        HashSet<int> occupiedIds,
        out string previousUniqueLoadId,
        out string newUniqueLoadId,
        out int remappedVerbCount)
    {
        previousUniqueLoadId = null;
        newUniqueLoadId = null;
        remappedVerbCount = 0;

        if (thing == null || thing is Pawn || Find.UniqueIDsManager == null)
        {
            return false;
        }

        if (thing.def == null || !thing.def.HasThingIDNumber)
        {
            return false;
        }

        previousUniqueLoadId = thing.GetUniqueLoadID();
        List<(IVerbOwner Owner, string PreviousOwnerId)> verbOwners = CaptureVerbOwners(thing);

        int newId = AllocateNextFreeThingId(occupiedIds);
        thing.thingIDNumber = newId;
        newUniqueLoadId = thing.GetUniqueLoadID();

        if (verbOwners != null)
        {
            foreach ((IVerbOwner owner, string previousOwnerId) in verbOwners)
            {
                remappedVerbCount += RemapOwnedVerbLoadIds(owner, previousOwnerId);
            }
        }

        return true;
    }

    internal static int AllocateNextFreeThingId(HashSet<int> occupiedIds)
    {
        int newId;
        do
        {
            newId = Find.UniqueIDsManager.GetNextThingID();
        }
        while (newId < 0 || (occupiedIds != null && !occupiedIds.Add(newId)));

        return newId;
    }

    internal static HashSet<int> CollectOccupiedThingIds(IEnumerable<Thing> extraRoots = null)
    {
        var occupied = new HashSet<int>();
        foreach (Thing thing in EnumerateWorldThings(extraRoots))
        {
            if (thing != null && thing.thingIDNumber >= 0)
            {
                occupied.Add(thing.thingIDNumber);
            }
        }

        return occupied;
    }

    internal static IEnumerable<Thing> EnumerateWorldThings(IEnumerable<Thing> extraRoots = null)
    {
        var roots = new List<Thing>();

        if (Find.Maps != null)
        {
            foreach (Map map in Find.Maps)
            {
                if (map?.listerThings?.AllThings != null)
                {
                    roots.AddRange(map.listerThings.AllThings);
                }
            }
        }

        foreach (Pawn pawn in PawnsFinder.All_AliveOrDead)
        {
            if (pawn != null)
            {
                roots.Add(pawn);
            }
        }

        if (Find.WorldPawns?.AllPawnsAliveOrDead != null)
        {
            foreach (Pawn pawn in Find.WorldPawns.AllPawnsAliveOrDead)
            {
                if (pawn != null)
                {
                    roots.Add(pawn);
                }
            }
        }

        foreach (Pawn pawn in StargateOffworldTravelers.All)
        {
            if (pawn != null)
            {
                roots.Add(pawn);
            }
        }

        if (extraRoots != null)
        {
            foreach (Thing extra in extraRoots)
            {
                if (extra != null)
                {
                    roots.Add(extra);
                }
            }
        }

        AddHaulSources(roots);
        AddWorldObjects(roots);

        return EnumerateThingTree(roots);
    }

    internal static IEnumerable<Thing> EnumerateThingTree(IEnumerable<Thing> roots)
    {
        if (roots == null)
        {
            yield break;
        }

        var visitedThings = new HashSet<Thing>(ObjectReferenceComparer<Thing>.Instance);
        var visitedHolders = new HashSet<IThingHolder>(ObjectReferenceComparer<IThingHolder>.Instance);
        var thingStack = new Stack<Thing>();
        var holderStack = new Stack<IThingHolder>();
        var childHolders = new List<IThingHolder>();

        foreach (Thing root in roots)
        {
            if (root != null)
            {
                thingStack.Push(root);
            }
        }

        while (thingStack.Count > 0 || holderStack.Count > 0)
        {
            while (holderStack.Count > 0)
            {
                IThingHolder holder = holderStack.Pop();
                if (holder == null || !visitedHolders.Add(holder))
                {
                    continue;
                }

                if (holder is Thing holderThing)
                {
                    thingStack.Push(holderThing);
                }

                PushOwner(holder.GetDirectlyHeldThings(), thingStack);

                childHolders.Clear();
                holder.GetChildHolders(childHolders);
                for (int i = 0; i < childHolders.Count; i++)
                {
                    if (childHolders[i] != null)
                    {
                        holderStack.Push(childHolders[i]);
                    }
                }
            }

            if (thingStack.Count == 0)
            {
                break;
            }

            Thing current = thingStack.Pop();
            if (current == null || !visitedThings.Add(current))
            {
                continue;
            }

            yield return current;
            PushHeldThings(current, thingStack, holderStack);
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
            if (hediff == null || hediff.def == null)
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
        if (hediff == null
            || hediff.def == null
            || hediff is not HediffWithComps hediffWithComps
            || hediffWithComps.comps == null
            || string.IsNullOrEmpty(previousUniqueId))
        {
            return 0;
        }

        string newUniqueId = hediff.GetUniqueLoadID();
        if (string.IsNullOrEmpty(newUniqueId)
            || string.Equals(previousUniqueId, newUniqueId, StringComparison.Ordinal))
        {
            return 0;
        }

        int remappedCount = 0;

        foreach (HediffComp comp in hediffWithComps.comps)
        {
            if (comp is not HediffComp_VerbGiver verbGiver || verbGiver.verbTracker == null)
            {
                continue;
            }

            List<Verb> verbs = GetExistingVerbs(verbGiver.verbTracker);
            if (verbs == null)
            {
                continue;
            }

            remappedCount += RewriteVerbLoadIdPrefix(verbs, previousUniqueId, newUniqueId);
        }

        return remappedCount;
    }

    /// Keeps verb loadIDs on any <see cref="IVerbOwner"/> (such as
    /// <see cref="CompEquippable"/>, apparel verb owners, or a remapped pawn)
    /// in sync after the owning Thing's ThingID changes.
    public static int RemapOwnedVerbLoadIds(
        IVerbOwner owner,
        string previousOwnerId)
    {
        if (owner == null || string.IsNullOrEmpty(previousOwnerId))
        {
            return 0;
        }

        VerbTracker tracker = owner.VerbTracker;
        if (tracker == null)
        {
            return 0;
        }

        string newOwnerId = owner.UniqueVerbOwnerID();
        if (string.IsNullOrEmpty(newOwnerId)
            || string.Equals(previousOwnerId, newOwnerId, StringComparison.Ordinal))
        {
            return 0;
        }

        List<Verb> verbs = GetExistingVerbs(tracker);
        if (verbs == null)
        {
            return 0;
        }

        return RewriteVerbLoadIdPrefix(verbs, previousOwnerId, newOwnerId);
    }

    private static List<(IVerbOwner Owner, string PreviousOwnerId)> CaptureVerbOwners(Thing thing)
    {
        List<(IVerbOwner Owner, string PreviousOwnerId)> captured = null;

        if (thing is IVerbOwner thingVerbOwner)
        {
            string prevId = thingVerbOwner.UniqueVerbOwnerID();
            if (!string.IsNullOrEmpty(prevId))
            {
                captured ??= new List<(IVerbOwner, string)>();
                captured.Add((thingVerbOwner, prevId));
            }
        }

        if (thing is ThingWithComps withComps && withComps.AllComps != null)
        {
            foreach (ThingComp comp in withComps.AllComps)
            {
                if (comp is IVerbOwner compVerbOwner)
                {
                    string prevId = compVerbOwner.UniqueVerbOwnerID();
                    if (!string.IsNullOrEmpty(prevId))
                    {
                        captured ??= new List<(IVerbOwner, string)>();
                        captured.Add((compVerbOwner, prevId));
                    }
                }
            }
        }

        return captured;
    }

    private static List<Verb> GetExistingVerbs(VerbTracker tracker)
    {
        if (tracker == null)
        {
            return null;
        }

        // Read the backing field when available so we do not eagerly trigger
        // InitVerbsFromZero() on uninitialized trackers during load/remapping.
        if (VerbTrackerVerbsField != null)
        {
            return VerbTrackerVerbsField.GetValue(tracker) as List<Verb>;
        }

        return tracker.AllVerbs;
    }

    private static int RewriteVerbLoadIdPrefix(
        List<Verb> verbs,
        string previousPrefix,
        string newPrefix)
    {
        int remappedCount = 0;

        for (int i = 0; i < verbs.Count; i++)
        {
            Verb verb = verbs[i];
            if (verb == null || string.IsNullOrEmpty(verb.loadID))
            {
                continue;
            }

            if (!HasLoadIdPrefix(verb.loadID, previousPrefix))
            {
                continue;
            }

            string suffix = verb.loadID.Substring(previousPrefix.Length);
            verb.loadID = newPrefix + suffix;
            remappedCount++;
        }

        return remappedCount;
    }

    private static bool HasLoadIdPrefix(string loadId, string prefix)
    {
        if (!loadId.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        return loadId.Length == prefix.Length || loadId[prefix.Length] == '_';
    }

    private static void PushHeldThings(Thing current, Stack<Thing> thingStack, Stack<IThingHolder> holderStack)
    {
        if (current is Pawn pawn)
        {
            if (pawn.apparel?.WornApparel != null)
            {
                foreach (Thing item in pawn.apparel.WornApparel)
                {
                    if (item != null) thingStack.Push(item);
                }
            }

            if (pawn.equipment?.AllEquipmentListForReading != null)
            {
                foreach (Thing item in pawn.equipment.AllEquipmentListForReading)
                {
                    if (item != null) thingStack.Push(item);
                }
            }

            if (pawn.inventory?.innerContainer != null)
            {
                PushOwner(pawn.inventory.innerContainer, thingStack);
            }

            if (pawn.carryTracker?.CarriedThing != null)
            {
                thingStack.Push(pawn.carryTracker.CarriedThing);
            }
        }
        else if (current is Corpse corpse && corpse.InnerPawn != null)
        {
            thingStack.Push(corpse.InnerPawn);
        }

        if (current is IThingHolder holder)
        {
            holderStack.Push(holder);
        }

        // Caravan.GetDirectlyHeldThings() is only the pawn list. Loose cargo
        // lives on Caravan.AllThings via CaravanInventoryUtility.
        PropertyInfo allThings = AllThingsProperty(current.GetType());
        if (allThings?.GetValue(current) is IEnumerable extra)
        {
            foreach (object entry in extra)
            {
                if (entry is Thing thing && !ReferenceEquals(thing, current))
                {
                    thingStack.Push(thing);
                }
            }
        }

        if (current is ThingWithComps withComps && withComps.AllComps != null)
        {
            foreach (ThingComp comp in withComps.AllComps)
            {
                if (comp is IThingHolder compHolder)
                {
                    holderStack.Push(compHolder);
                }
            }
        }
    }

    private static void AddHaulSources(List<Thing> roots)
    {
        if (HaulSourcesField == null || Find.Maps == null)
        {
            return;
        }

        foreach (Map map in Find.Maps)
        {
            if (map?.listerThings == null
                || HaulSourcesField.GetValue(map.listerThings) is not IEnumerable sources)
            {
                continue;
            }

            foreach (object source in sources)
            {
                if (source is Thing thing)
                {
                    roots.Add(thing);
                }
            }
        }
    }

    private static void AddWorldObjects(List<Thing> roots)
    {
        object worldObjects = WorldObjectsProperty?.GetValue(null);
        if (worldObjects == null)
        {
            return;
        }

        if (worldObjects.GetType().GetProperty("AllWorldObjects")?.GetValue(worldObjects) is not IEnumerable all)
        {
            return;
        }

        foreach (object entry in all)
        {
            if (entry is Thing thing)
            {
                roots.Add(thing);
            }
        }
    }

    private static PropertyInfo AllThingsProperty(Type type)
    {
        if (!AllThingsProperties.TryGetValue(type, out PropertyInfo property))
        {
            property = type.GetProperty("AllThings");
            AllThingsProperties[type] = property;
        }

        return property;
    }

    private static void PushOwner(ThingOwner owner, Stack<Thing> stack)
    {
        if (owner == null)
        {
            return;
        }

        for (int i = 0; i < owner.Count; i++)
        {
            Thing item = owner[i];
            if (item != null)
            {
                stack.Push(item);
            }
        }
    }

    private sealed class ObjectReferenceComparer<T> : IEqualityComparer<T> where T : class
    {
        public static readonly ObjectReferenceComparer<T> Instance = new ObjectReferenceComparer<T>();

        public bool Equals(T x, T y)
        {
            return ReferenceEquals(x, y);
        }

        public int GetHashCode(T obj)
        {
            return RuntimeHelpers.GetHashCode(obj);
        }
    }
}
