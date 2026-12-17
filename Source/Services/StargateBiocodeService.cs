// ==== Source/Services/StargateBiocodeService.cs ====
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Preserves and rebinds CompBiocodable.codedPawn references across Stargate transfers.
    ///
    /// SaveThings.load() runs an isolated ScribeLoader whose LoadedObjectDirectory only
    /// contains Things inside that single Stargate.xml batch. Any biocoded item arriving
    /// separately from its owner pawn resolves codedPawn to null while keeping biocoded=True
    /// and biocodedPawnLabel. Similarly, when StargateOffworldTravelers.Reconcile() replaces
    /// a retained departure copy with the returning pawn, any biocoded item still referencing
    /// the retained copy must be retargeted to the returning pawn.
    public static class StargateBiocodeService
    {
        private static readonly Type CompBiocodableType =
            AccessTools.TypeByName("RimWorld.CompBiocodable")
            ?? AccessTools.TypeByName("RimWorld.CompBiocodableWeapon");

        private static readonly FieldInfo BiocodedField =
            CompBiocodableType != null ? AccessTools.Field(CompBiocodableType, "biocoded") : null;

        private static readonly FieldInfo CodedPawnField =
            CompBiocodableType != null ? AccessTools.Field(CompBiocodableType, "codedPawn") : null;

        // Persona weapons keep the previous bond here when the live biocode is cleared.
        private static readonly Type CompBladelinkWeaponType =
            AccessTools.TypeByName("RimWorld.CompBladelinkWeapon");

        private static readonly FieldInfo OldBondedPawnField =
            CompBladelinkWeaponType != null ? AccessTools.Field(CompBladelinkWeaponType, "oldBondedPawn") : null;

        private static readonly PropertyInfo WorldObjectsProperty =
            typeof(Find).GetProperty("WorldObjects");

        private static readonly FieldInfo HaulSourcesField =
            AccessTools.Field(typeof(ListerThings), "haulSources");

        private static readonly Dictionary<Type, PropertyInfo> AllThingsProperties =
            new Dictionary<Type, PropertyInfo>();

        /// Captures Thing unique loadID -> codedPawn loadID from an inbound Stargate.xml
        /// tree before Scribe.loader.FinalizeLoading() resolves (and potentially nulls)
        /// cross-references to pawns outside the batch.
        public static Dictionary<string, string> CaptureXmlBiocodes(XmlNode root)
        {
            var captured = new Dictionary<string, string>(StringComparer.Ordinal);
            if (root == null)
            {
                return captured;
            }

            XmlNodeList biocodedNodes = root.SelectNodes(".//*[biocoded and codedPawn and id]");
            if (biocodedNodes == null)
            {
                return captured;
            }

            foreach (XmlNode node in biocodedNodes)
            {
                string biocodedText = node.SelectSingleNode("biocoded")?.InnerText?.Trim();
                if (!string.Equals(biocodedText, "True", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string codedPawnLoadId = node.SelectSingleNode("codedPawn")?.InnerText?.Trim();
                if (string.IsNullOrEmpty(codedPawnLoadId)
                    || string.Equals(codedPawnLoadId, "null", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string thingId = node.SelectSingleNode("id")?.InnerText?.Trim();
                if (string.IsNullOrEmpty(thingId))
                {
                    continue;
                }

                string thingUniqueLoadId = thingId.StartsWith("Thing_", StringComparison.Ordinal)
                    ? thingId
                    : "Thing_" + thingId;

                captured[thingUniqueLoadId] = codedPawnLoadId;
            }

            return captured;
        }

        /// Rebinds biocoded items in an inbound Stargate batch whose codedPawn resolved to
        /// null because the owner pawn was not in the same Stargate.xml batch. If the owner
        /// is not yet present in this world, queues the binding in <paramref name="pendingBiocodes"/>
        /// for automatic rebinding when the owner arrives in a later batch.
        public static int RestoreInboundBiocodes(
            IEnumerable<Thing> inboundThings,
            IReadOnlyDictionary<string, string> capturedBiocodes,
            IReadOnlyDictionary<int, Pawn> pawnLookup,
            IDictionary<string, string> pendingBiocodes)
        {
            if (inboundThings == null || capturedBiocodes == null || capturedBiocodes.Count == 0
                || CompBiocodableType == null || BiocodedField == null || CodedPawnField == null)
            {
                return 0;
            }

            int restored = 0;
            var visited = new HashSet<Thing>(ThingReferenceComparer.Instance);

            foreach (Thing thing in EnumerateThingTree(inboundThings, visited))
            {
                ThingComp comp = GetBiocodableComp(thing);
                if (comp == null || !IsBiocoded(comp) || GetCodedPawn(comp) != null)
                {
                    continue;
                }

                string thingUniqueLoadId = thing.GetUniqueLoadID();
                if (string.IsNullOrEmpty(thingUniqueLoadId)
                    || !capturedBiocodes.TryGetValue(thingUniqueLoadId, out string codedPawnLoadId)
                    || string.IsNullOrEmpty(codedPawnLoadId))
                {
                    continue;
                }

                Pawn owner = ResolvePawn(codedPawnLoadId, pawnLookup);
                if (owner != null)
                {
                    SetCodedPawn(comp, owner);
                    pendingBiocodes?.Remove(thingUniqueLoadId);
                    restored++;
                }
                else if (pendingBiocodes != null)
                {
                    pendingBiocodes[thingUniqueLoadId] = codedPawnLoadId;
                }
            }

            if (restored > 0)
            {
                Log.Message($"[Stargate] Rebound {restored} biocoded item(s) to their owner pawn(s).");
            }

            return restored;
        }

        /// Rebinds previously queued biocoded items whose owner pawns are now present in
        /// <paramref name="pawnLookup"/> (for example, gear sent in an earlier Stargate batch
        /// before the owner arrived).
        public static int ResolvePendingBiocodes(
            IReadOnlyDictionary<int, Pawn> pawnLookup,
            IDictionary<string, string> pendingBiocodes,
            IEnumerable<Thing> extraRoots = null)
        {
            if (pendingBiocodes == null || pendingBiocodes.Count == 0 || pawnLookup == null
                || CompBiocodableType == null || BiocodedField == null || CodedPawnField == null)
            {
                return 0;
            }

            int restored = 0;
            var visited = new HashSet<Thing>(ThingReferenceComparer.Instance);

            foreach (Thing thing in EnumerateWorldThings(extraRoots, visited))
            {
                string thingUniqueLoadId = thing.GetUniqueLoadID();
                if (string.IsNullOrEmpty(thingUniqueLoadId)
                    || !pendingBiocodes.TryGetValue(thingUniqueLoadId, out string codedPawnLoadId))
                {
                    continue;
                }

                ThingComp comp = GetBiocodableComp(thing);
                if (comp == null || !IsBiocoded(comp))
                {
                    pendingBiocodes.Remove(thingUniqueLoadId);
                    continue;
                }

                if (GetCodedPawn(comp) != null)
                {
                    pendingBiocodes.Remove(thingUniqueLoadId);
                    continue;
                }

                Pawn owner = ResolvePawn(codedPawnLoadId, pawnLookup);
                if (owner != null)
                {
                    SetCodedPawn(comp, owner);
                    pendingBiocodes.Remove(thingUniqueLoadId);
                    restored++;
                }
            }

            if (restored > 0)
            {
                Log.Message($"[Stargate] Rebound {restored} pending biocoded item(s) after owner arrival.");
            }

            return restored;
        }

        /// Retargets any biocoded item currently bound to <paramref name="retained"/> (a
        /// StargateOffworldTravelers departure copy) to the returning <paramref name="arrival"/> pawn.
        public static int RetargetBiocodedItems(
            Pawn retained,
            Pawn arrival,
            IEnumerable<Thing> extraRoots = null)
        {
            if (retained == null || arrival == null || ReferenceEquals(retained, arrival)
                || CompBiocodableType == null || CodedPawnField == null)
            {
                return 0;
            }

            int retargeted = 0;
            var visited = new HashSet<Thing>(ThingReferenceComparer.Instance);

            foreach (Thing thing in EnumerateWorldThings(extraRoots, visited))
            {
                foreach (ThingComp comp in BiocodableComps(thing))
                {
                    if (RetargetComp(comp, retained, arrival))
                    {
                        retargeted++;
                    }
                }
            }

            if (retargeted > 0)
            {
                Log.Message(
                    $"[Stargate] Retargeted {retargeted} biocoded item(s) from retained departure copy "
                    + $"to returning {arrival.LabelShortCap} ({arrival.thingIDNumber})."
                );
            }

            return retargeted;
        }

        /// Repairs live references to departure copies that are no longer in a pawn
        /// registry. A matching saved ThingID alone cannot identify a traveler.
        public static int RebindReturningOwners(
            IEnumerable<Pawn> arrivals,
            IEnumerable<Thing> extraRoots = null)
        {
            if (arrivals == null || CompBiocodableType == null || CodedPawnField == null)
            {
                return 0;
            }

            var byIdentity = arrivals.Where(pawn => pawn != null && !pawn.Dead && !pawn.Destroyed)
                .Select(pawn => (Pawn: pawn, Id: StargateTravelIdentity.GetTravelerId(pawn)))
                .Where(entry => !string.IsNullOrEmpty(entry.Id))
                .GroupBy(entry => entry.Id, StringComparer.Ordinal)
                .Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single().Pawn, StringComparer.Ordinal);
            if (byIdentity.Count == 0)
            {
                return 0;
            }

            Pawn FindReplacement(Pawn coded)
            {
                if (coded == null || coded.Dead || coded.Spawned)
                {
                    return null;
                }

                string identity = StargateTravelIdentity.GetTravelerId(coded);
                return !string.IsNullOrEmpty(identity) && byIdentity.TryGetValue(identity, out Pawn arrival)
                    ? arrival
                    : null;
            }

            int rebound = 0;
            var visited = new HashSet<Thing>(ThingReferenceComparer.Instance);
            foreach (Thing thing in EnumerateWorldThings(extraRoots, visited))
            {
                foreach (ThingComp comp in BiocodableComps(thing))
                {
                    if (ReplacePawnReferences(comp, FindReplacement))
                    {
                        rebound++;
                    }
                }
            }

            if (rebound > 0)
            {
                Log.Message($"[Stargate] Rebound stale live owner references on {rebound} biocodable component(s).");
            }

            return rebound;
        }

        internal static Pawn ResolvePawn(string codedPawnLoadId, IReadOnlyDictionary<int, Pawn> pawnLookup)
        {
            if (string.IsNullOrEmpty(codedPawnLoadId) || pawnLookup == null)
            {
                return null;
            }

            if (TryParseThingIdNumber(codedPawnLoadId, out int idNumber)
                && pawnLookup.TryGetValue(idNumber, out Pawn byId)
                && byId != null
                && string.Equals(byId.GetUniqueLoadID(), codedPawnLoadId, StringComparison.Ordinal))
            {
                return byId;
            }

            return pawnLookup.Values.FirstOrDefault(
                p => p != null && string.Equals(p.GetUniqueLoadID(), codedPawnLoadId, StringComparison.Ordinal)
            );
        }

        internal static bool TryParseThingIdNumber(string loadId, out int idNumber)
        {
            idNumber = -1;
            if (string.IsNullOrEmpty(loadId))
            {
                return false;
            }

            int end = loadId.Length - 1;
            int start = end;
            while (start >= 0 && loadId[start] >= '0' && loadId[start] <= '9')
            {
                start--;
            }

            int digitStart = start + 1;
            if (digitStart > end)
            {
                return false;
            }

            return int.TryParse(loadId.Substring(digitStart), out idNumber);
        }

        private static bool IsStaleOwner(Pawn coded, Pawn retained, Pawn arrival)
        {
            if (coded == null || arrival == null || ReferenceEquals(coded, arrival))
            {
                return false;
            }

            // The departure object itself. This is the in-session case: the item
            // still holds the pre-departure instance, and the arrival is a new object.
            if (retained != null && ReferenceEquals(coded, retained))
            {
                return true;
            }

            string codedTraveler = StargateTravelIdentity.GetTravelerId(coded);
            string arrivalTraveler = StargateTravelIdentity.GetTravelerId(arrival);
            if (!string.IsNullOrEmpty(codedTraveler)
                && string.Equals(codedTraveler, arrivalTraveler, StringComparison.Ordinal))
            {
                return true;
            }

            // Legacy destroyed world-pawn copies share a ThingID and backstory
            // when one side predates travelerId.
            if (retained != null && StargateTravelIdentity.SameDepartureCopy(retained, coded))
            {
                return true;
            }

            return StargateTravelIdentity.SameDepartureCopy(arrival, coded);
        }

        private static IEnumerable<ThingComp> BiocodableComps(Thing thing)
        {
            if (CompBiocodableType == null || thing is not ThingWithComps withComps || withComps.AllComps == null)
            {
                yield break;
            }

            foreach (ThingComp comp in withComps.AllComps)
            {
                if (comp != null && CompBiocodableType.IsInstanceOfType(comp))
                {
                    yield return comp;
                }
            }
        }

        private static ThingComp GetBiocodableComp(Thing thing)
        {
            foreach (ThingComp comp in BiocodableComps(thing))
            {
                return comp;
            }

            return null;
        }

        private static bool RetargetComp(ThingComp comp, Pawn retained, Pawn arrival)
        {
            return ReplacePawnReferences(comp, pawn => IsStaleOwner(pawn, retained, arrival) ? arrival : null);
        }

        private static bool ReplacePawnReferences(ThingComp comp, Func<Pawn, Pawn> findReplacement)
        {
            // Both fields can independently point at an obsolete pawn.
            return ReplacePawnReference(comp, CodedPawnField, findReplacement)
                | ReplacePawnReference(comp, OldBondedPawnField, findReplacement);
        }

        private static bool ReplacePawnReference(ThingComp comp, FieldInfo field, Func<Pawn, Pawn> findReplacement)
        {
            if (field == null || !field.DeclaringType.IsInstanceOfType(comp)
                || !(field.GetValue(comp) is Pawn previous))
            {
                return false;
            }

            Pawn replacement = findReplacement(previous);
            if (replacement == null || ReferenceEquals(previous, replacement))
            {
                return false;
            }

            field.SetValue(comp, replacement);
            return true;
        }

        private static bool IsBiocoded(ThingComp comp)
        {
            return BiocodedField?.GetValue(comp) is bool b && b;
        }

        private static Pawn GetCodedPawn(ThingComp comp)
        {
            return CodedPawnField?.GetValue(comp) as Pawn;
        }

        private static void SetCodedPawn(ThingComp comp, Pawn pawn)
        {
            CodedPawnField?.SetValue(comp, pawn);
        }

        private static IEnumerable<Thing> EnumerateWorldThings(IEnumerable<Thing> extraRoots, HashSet<Thing> visited)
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

            return EnumerateThingTree(roots, visited);
        }

        // Shelves and stockpiles spawn their contents, but outfit stands, bookcases,
        // transport pods, and deep-storage comps keep items out of ListerThings.AllThings.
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

        private static IEnumerable<Thing> EnumerateThingTree(IEnumerable<Thing> roots, HashSet<Thing> visited)
        {
            if (roots == null)
            {
                yield break;
            }

            var stack = new Stack<Thing>();
            foreach (Thing root in roots)
            {
                if (root != null)
                {
                    stack.Push(root);
                }
            }

            while (stack.Count > 0)
            {
                Thing current = stack.Pop();
                // RimWorld 1.6 Thing implements IEquatable<Thing> by thingIDNumber + def.
                // A HashSet<Thing> would then treat the live item and a same-ID duplicate
                // as one object and skip whichever was seen second.
                if (current == null || !visited.Add(current))
                {
                    continue;
                }

                yield return current;
                PushHeldThings(current, stack);
            }
        }

        private static void PushHeldThings(Thing current, Stack<Thing> stack)
        {
            if (current is Pawn pawn)
            {
                if (pawn.apparel?.WornApparel != null)
                {
                    foreach (Thing item in pawn.apparel.WornApparel)
                    {
                        if (item != null) stack.Push(item);
                    }
                }

                if (pawn.equipment?.AllEquipmentListForReading != null)
                {
                    foreach (Thing item in pawn.equipment.AllEquipmentListForReading)
                    {
                        if (item != null) stack.Push(item);
                    }
                }

                if (pawn.inventory?.innerContainer != null)
                {
                    PushOwner(pawn.inventory.innerContainer, stack);
                }

                if (pawn.carryTracker?.CarriedThing != null)
                {
                    stack.Push(pawn.carryTracker.CarriedThing);
                }
            }

            if (current is IThingHolder holder)
            {
                PushOwner(holder.GetDirectlyHeldThings(), stack);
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
                        stack.Push(thing);
                    }
                }
            }

            if (current is ThingWithComps withComps && withComps.AllComps != null)
            {
                foreach (ThingComp comp in withComps.AllComps)
                {
                    if (comp is IThingHolder compHolder)
                    {
                        PushOwner(compHolder.GetDirectlyHeldThings(), stack);
                    }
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

        // RimWorld 1.6 hashes Thing by thingIDNumber. Identity here must be the instance.
        private sealed class ThingReferenceComparer : IEqualityComparer<Thing>
        {
            public static readonly ThingReferenceComparer Instance = new ThingReferenceComparer();

            public bool Equals(Thing x, Thing y) => ReferenceEquals(x, y);

            public int GetHashCode(Thing obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
