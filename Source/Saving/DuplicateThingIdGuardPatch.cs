// ==== Source/Saving/DuplicateThingIdGuardPatch.cs ====
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BetterRimworlds.Stargate.Saving
{
    /// Keeps LoadedObjectDirectory.RegisterLoaded from failing when an imported
    /// thing reuses an ID that already exists in the destination world.
    ///
    /// Stargate cargo comes from another save's ID space, so a pawn can arrive
    /// as Thing_Human679 while an unrelated item here is Apparel_FlakVest679.
    /// RimWorld 1.4+ indexes things by the bare thingIDNumber as well as the
    /// full load ID, and the second registration throws
    ///
    ///   Exception registering Verse.Pawn ... with unique thing ID 679:
    ///   System.ArgumentException: An item with the same key has already been added.
    ///
    /// The full load IDs differ, so the newcomer is still resolvable; only the
    /// numeric fallback index is ambiguous. Keep the existing numeric mapping
    /// and register the newcomer by load ID instead of changing its ID (which
    /// would invalidate every saved reference to it). If the full load ID is
    /// genuinely duplicated too, move the newcomer to a fresh ID.
    [HarmonyPatch(typeof(LoadedObjectDirectory), nameof(LoadedObjectDirectory.RegisterLoaded))]
    public static class DuplicateThingIdGuardPatch
    {
        // Introduced in RimWorld 1.4; absent in 1.2 and 1.3, where things are
        // registered by full load ID only.
        private static readonly FieldInfo AllThingsByThingIdField =
            AccessTools.Field(typeof(LoadedObjectDirectory), "allThingsByThingID");

        // RimWorld 1.4+ keys LoadIDsWantedBank dictionaries by (IExposable parent, string path).
        // Because Thing.GetHashCode() returns thingIDNumber, mutating thingIDNumber during
        // LoadedObjectDirectory.RegisterLoaded (after LoadingVars, before ResolvingCrossRefs)
        // orphans every pending cross-reference on that Thing unless we remove and re-insert
        // its dictionary entries around the ID change.
        private static readonly FieldInfo IdsReadField =
            AccessTools.Field(typeof(LoadIDsWantedBank), "idsRead");

        private static readonly FieldInfo IdListsReadField =
            AccessTools.Field(typeof(LoadIDsWantedBank), "idListsRead");

        private static readonly FieldInfo SaveablesToPostLoadField =
            AccessTools.Field(typeof(PostLoadIniter), "saveablesToPostLoad");

        public static bool Prefix(
            LoadedObjectDirectory __instance,
            ILoadReferenceable reffable,
            Dictionary<string, ILoadReferenceable> ___allObjectsByLoadID
        )
        {
            if (reffable is not Thing thing || ___allObjectsByLoadID == null)
            {
                return true;
            }

            string uniqueId = thing.GetUniqueLoadID();

            bool uniqueIdTaken =
                ___allObjectsByLoadID.TryGetValue(uniqueId, out var existing)
                && !ReferenceEquals(existing, thing);

            if (uniqueIdTaken)
            {
                // Rule: a pawn's ThingID is never changed by a generic load.
                // Live duplicate pawns are handled by PawnThingIdClashPolicy
                // when they arrive through a gate.
                if (thing is Pawn)
                {
                    Log.Warning(
                        $"[Stargate] Duplicate pawn load ID {uniqueId} left unchanged; "
                        + "pawn ThingIDs are never rewritten during load."
                    );
                    return true;
                }

                RemapThingToFreshId(thing);
                return true;
            }

            var allThingsByThingId =
                AllThingsByThingIdField?.GetValue(__instance)
                    as Dictionary<int, ILoadReferenceable>;

            if (allThingsByThingId == null
                || !allThingsByThingId.TryGetValue(thing.thingIDNumber, out var existingThing)
                || ReferenceEquals(existingThing, thing))
            {
                return true;
            }

            // The full load ID is unique but the numeric ID belongs to another
            // thing. Register the former ourselves and skip vanilla's failing
            // numeric add.
            ___allObjectsByLoadID.Add(uniqueId, thing);

            Log.Warning(
                $"[Stargate] Thing ID {thing.thingIDNumber} is shared by "
                + $"{thing.ToStringSafe()} and {existingThing.ToStringSafe()}. "
                + $"Kept the existing numeric mapping and registered the newcomer "
                + $"as {uniqueId}."
            );

            return false;
        }

        private static void RemapThingToFreshId(Thing thing)
        {
            if (Find.UniqueIDsManager == null || thing is Pawn)
            {
                return;
            }

            int previousId = thing.thingIDNumber;
            int newId;

            do
            {
                newId = Find.UniqueIDsManager.GetNextThingID();
            }
            while (newId == previousId);

            RehashThingInScribeLoader(thing, () => thing.thingIDNumber = newId);

            Log.Warning(
                $"[Stargate] Remapped duplicate thing ID {previousId} -> {newId} "
                + $"({thing.ToStringSafe()}) while registering loaded objects."
            );
        }

        internal static void RehashThingInScribeLoader(Thing thing, Action mutateThingId)
        {
            LoadIDsWantedBank loadIds = Scribe.loader?.crossRefs?.loadIDs;
            IDictionary idsRead = loadIds != null ? IdsReadField?.GetValue(loadIds) as IDictionary : null;
            IDictionary idListsRead = loadIds != null ? IdListsReadField?.GetValue(loadIds) as IDictionary : null;
            HashSet<IExposable> postLoadSet =
                Scribe.loader?.initer != null
                    ? SaveablesToPostLoadField?.GetValue(Scribe.loader.initer) as HashSet<IExposable>
                    : null;

            List<DictionaryEntry> removedSingles = RemoveEntriesForParent(idsRead, thing);
            List<DictionaryEntry> removedLists = RemoveEntriesForParent(idListsRead, thing);
            bool removedFromPostLoad = postLoadSet != null && postLoadSet.Remove(thing);

            try
            {
                mutateThingId();
            }
            finally
            {
                ReinsertEntries(idsRead, removedSingles);
                ReinsertEntries(idListsRead, removedLists);
                if (removedFromPostLoad)
                {
                    postLoadSet.Add(thing);
                }
            }
        }

        internal static List<DictionaryEntry> RemoveEntriesForParent(IDictionary dict, object parent)
        {
            if (dict == null || dict.Count == 0 || parent == null)
            {
                return null;
            }

            List<DictionaryEntry> matching = null;
            FieldInfo item1Field = null;

            foreach (DictionaryEntry entry in dict)
            {
                object key = entry.Key;
                if (key == null)
                {
                    continue;
                }

                if (item1Field == null)
                {
                    item1Field = key.GetType().GetField("Item1");
                    if (item1Field == null)
                    {
                        return null;
                    }
                }

                if (ReferenceEquals(item1Field.GetValue(key), parent))
                {
                    if (matching == null)
                    {
                        matching = new List<DictionaryEntry>();
                    }

                    matching.Add(entry);
                }
            }

            if (matching != null)
            {
                for (int i = 0; i < matching.Count; i++)
                {
                    dict.Remove(matching[i].Key);
                }
            }

            return matching;
        }

        internal static void ReinsertEntries(IDictionary dict, List<DictionaryEntry> entries)
        {
            if (dict == null || entries == null)
            {
                return;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                dict[entries[i].Key] = entries[i].Value;
            }
        }
    }
}
