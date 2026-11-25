using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;
using BetterRimworlds.Stargate.Services;

namespace BetterRimworlds.Stargate.Saving
{
    /// Implements the ThingID clash policy for pawns arriving through a gate.
    ///
    /// A normal departure writes the pawn to Stargate.xml and then destroys the
    /// origin object. Destroy() passes that object to WorldPawns, where its
    /// <map>-2</map> record survives with the traveller's own ThingID and
    /// GateTravelerImplant. On return, that record must be recognised, its
    /// references retargeted to the arriving object, and the destroyed record
    /// removed. Otherwise the old record and the live pawn share one ThingID
    /// and every relationship row is duplicated or bound to the ghost.
    ///
    /// A genuinely different living pawn with the same ID is still a collision:
    /// the newcomer gets a fresh ID and a "[dupe]" name.
    public static class PawnThingIdClashPolicy
    {
        private sealed class ReferenceEqualityComparer : IEqualityComparer<Pawn>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();

            public bool Equals(Pawn x, Pawn y) => ReferenceEquals(x, y);

            public int GetHashCode(Pawn obj) => RuntimeHelpers.GetHashCode(obj);
        }

        public static Dictionary<int, int> ResolveInboundClashes(IReadOnlyList<Pawn> inbound)
        {
            var remaps = new Dictionary<int, int>();
            if (inbound == null || inbound.Count == 0)
            {
                return remaps;
            }

            var inboundSet = new HashSet<Pawn>(inbound, ReferenceEqualityComparer.Instance);
            List<Pawn> existing = AllExistingPawns(inboundSet);
            var used = new HashSet<int>(existing.Select(pawn => pawn.thingIDNumber));

            foreach (Pawn pawn in inbound)
            {
                if (pawn == null || pawn.Destroyed)
                {
                    continue;
                }

                int oldId = pawn.thingIDNumber;

                // Only a destroyed but medically living record can be a
                // departure copy. A genuine death keeps its historical object,
                // even when importing an older living snapshot of that pawn.
                List<Pawn> staleCopies = existing
                    .Where(candidate => candidate != null
                        && candidate.thingIDNumber == oldId
                        && !candidate.Spawned
                        && candidate.Destroyed && !candidate.Dead
                        && StargateTravelIdentity.SameDepartureCopy(pawn, candidate))
                    .ToList();

                if (staleCopies.Count == 1)
                {
                    Pawn stale = staleCopies[0];
                    if (RemoveStaleDepartureCopy(stale, pawn, existing, inbound))
                    {
                        if (!existing.Any(candidate => candidate != stale
                                && candidate.thingIDNumber == oldId))
                        {
                            used.Remove(oldId);
                        }
                    }
                }
                else if (staleCopies.Count > 1)
                {
                    Log.Error(
                        $"[Stargate] {staleCopies.Count} destroyed records claim to be the "
                        + $"departure copy for {pawn.LabelShortCap} ({oldId}); leaving them "
                        + "alone and allocating a fresh ID for the arrival.");
                }

                if (used.Contains(oldId))
                {
                    int newId = NextFreeId(used);
                    pawn.thingIDNumber = newId;
                    PrependDupe(pawn);
                    remaps[oldId] = newId;

                    Log.Warning(
                        $"[Stargate] ThingID {oldId} is occupied in this save. "
                        + $"Renamed incoming pawn to {pawn.LabelShortCap} and remapped "
                        + $"its ThingID to {newId}.");
                    continue;
                }

                used.Add(oldId);

                // Items are allowed to change ID. If a non-pawn thing in this
                // save already owns the arriving pawn's numeric ID, move the
                // item so the numeric index keeps pointing at the pawn.
                RenumberNonPawnThingAt(oldId, pawn, used);
            }

            return remaps;
        }

        public static void ApplyRemapsToImplants(IEnumerable<Pawn> inbound, Dictionary<int, int> remaps)
        {
            if (remaps == null || remaps.Count == 0 || inbound == null)
            {
                return;
            }

            foreach (Pawn pawn in inbound)
            {
                GateTravelerImplant implant = GetImplant(pawn);
                if (implant?.relationships == null)
                {
                    continue;
                }

                foreach (StargateRelation row in implant.relationships)
                {
                    if (row == null)
                    {
                        continue;
                    }

                    if (remaps.TryGetValue(row.ownerId, out int ownerId))
                    {
                        row.ownerId = ownerId;
                    }

                    if (remaps.TryGetValue(row.otherId, out int otherId))
                    {
                        row.otherId = otherId;
                    }
                }

                StargateRelationshipService.Deduplicate(implant.relationships);
            }
        }

        private static List<Pawn> AllExistingPawns(HashSet<Pawn> inboundSet)
        {
            var seen = new HashSet<Pawn>(ReferenceEqualityComparer.Instance);
            var result = new List<Pawn>();

            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead
                .Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Concat(StargateOffworldTravelers.All))
            {
                if (pawn == null || inboundSet.Contains(pawn) || !seen.Add(pawn))
                {
                    continue;
                }

                result.Add(pawn);
            }

            return result;
        }

        private static bool RemoveStaleDepartureCopy(
            Pawn stale,
            Pawn traveler,
            List<Pawn> existing, IEnumerable<Pawn> inbound)
        {
            if (!Find.WorldPawns.Contains(stale))
            {
                Log.Warning(
                    $"[Stargate] Cannot clear stale departure copy {stale.LabelShortCap} "
                    + $"({stale.thingIDNumber}) because it is not a world pawn.");
                return false;
            }

            StargateRelationshipService.ReplaceCounterpart(stale, traveler, inbound);
            Find.WorldPawns.RemovePawn(stale);
            existing.Remove(stale);

            Log.Warning(
                $"[Stargate] Removed stale departure copy {stale.LabelShortCap} "
                + $"({stale.thingIDNumber}) and retargeted its relationships to the "
                + $"arriving {traveler.LabelShortCap}.");
            return true;
        }

        private static GateTravelerImplant GetImplant(Pawn pawn)
        {
            return StargateTravelIdentity.GetImplant(pawn);
        }

        private static void PrependDupe(Pawn pawn)
        {
            switch (pawn?.Name)
            {
                case NameTriple triple:
                    pawn.Name = new NameTriple("[dupe] " + triple.First, triple.Nick, triple.Last);
                    break;
                case NameSingle single:
                    pawn.Name = new NameTriple("[dupe] " + single.Name, single.Name, string.Empty);
                    break;
            }
        }

        private static int NextFreeId(HashSet<int> used)
        {
            int newId;
            do
            {
                newId = Find.UniqueIDsManager.GetNextThingID();
            }
            while (!used.Add(newId));

            return newId;
        }

        private static void RenumberNonPawnThingAt(int thingId, Pawn arriving, HashSet<int> used)
        {
            if (Find.Maps == null)
            {
                return;
            }

            foreach (Map map in Find.Maps)
            {
                List<Thing> things = map?.listerThings?.AllThings;
                if (things == null)
                {
                    continue;
                }

                foreach (Thing thing in things)
                {
                    if (thing == null || thing == arriving || thing is Pawn
                        || thing.thingIDNumber != thingId)
                    {
                        continue;
                    }

                    int newId = NextFreeId(used);
                    thing.thingIDNumber = newId;
                    Log.Warning(
                        $"[Stargate] ThingID {thingId} was held by item {thing.ToStringSafe()}; "
                        + $"moved the item to {newId} so the arriving pawn keeps its ThingID.");
                    return;
                }
            }
        }
    }
}
