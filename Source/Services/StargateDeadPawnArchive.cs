using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    internal static class StargateDeadPawnArchive
    {
        internal static HashSet<string> ExistingIdentities()
        {
            return new HashSet<string>(PawnsFinder.All_AliveOrDead
                .Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Where(p => p != null && !p.Discarded).Select(p => p.ThingID));
        }

        internal static List<Pawn> Collect(IEnumerable<Thing> travelers)
        {
            var things = travelers.ToList();
            var travelingIds = new HashSet<string>(things.OfType<Pawn>().Select(p => p.ThingID));
            var requested = new HashSet<string>(things.OfType<Pawn>()
                .SelectMany(p => p.health?.hediffSet?.hediffs.OfType<GateTravelerImplant>()
                    ?? Enumerable.Empty<GateTravelerImplant>())
                .SelectMany(i => i.deadPawns ?? new List<StargateDeadPawn>())
                .Where(record => record != null).Select(record => record.thingId));
            return StargateRelationshipService.BuildLookup().Values
                .Where(p => p.Dead && requested.Contains(p.ThingID) && !travelingIds.Contains(p.ThingID))
                .GroupBy(p => p.ThingID).Select(group => group.First()).ToList();
        }

        internal static void Register(IEnumerable<Pawn> archive)
        {
            var existing = ExistingIdentities();
            foreach (Pawn pawn in archive ?? Enumerable.Empty<Pawn>())
            {
                // Never infer death, remap identity, or materialize an archive as a traveler.
                if (pawn == null || !pawn.Dead || pawn.Discarded || !existing.Add(pawn.ThingID))
                    continue;
                Find.WorldPawns.PassToWorld(pawn, PawnDiscardDecideMode.KeepForever);
            }
        }
    }
}
