using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.Stargate
{
    public static class StargateApi
    {
        public static bool HasActiveOutgoingWormhole(Map map)
        {
            if (map == null)
            {
                return false;
            }

            return map.listerThings.AllThings
                .OfType<Building_Stargate>()
                .Any(gate => gate != null && !gate.Destroyed && gate.HasThingsInBuffer());
        }

        public static bool HasActiveOutgoingWormhole()
        {
            return HasActiveOutgoingWormhole(Find.CurrentMap);
        }

        public static IReadOnlyList<Thing> GetOutgoingBufferContents(Map map)
        {
            return OutgoingGates(map).SelectMany(gate => gate.GetDirectlyHeldThings()).ToArray();
        }

        public static IReadOnlyList<Thing> GetOutgoingBufferContents()
        {
            return GetOutgoingBufferContents(Find.CurrentMap);
        }

        public static bool TryAddToOutgoingBuffer(Map map, Thing thing)
        {
            if (map == null || thing == null || thing.Destroyed || thing.holdingOwner != null
                || thing.stackCount <= 0 || (thing.Spawned && thing.Map != map)
                || (thing is Pawn pawn ? pawn.IsWorldPawn() : thing.def?.category != ThingCategory.Item))
            {
                return false;
            }

            return OutgoingGates(map).Any(gate => gate.TryAddToOutgoingBuffer(thing));
        }

        public static bool TryAddToOutgoingBuffer(Thing thing)
        {
            return TryAddToOutgoingBuffer(Find.CurrentMap, thing);
        }

        public static bool TryTakeFromOutgoingBuffer(Map map, Thing thing)
        {
            return map != null && thing?.holdingOwner?.Owner is Building_Stargate gate
                && gate.Map == map && gate.TryTakeFromOutgoingBuffer(thing);
        }

        public static bool TryTakeFromOutgoingBuffer(Thing thing)
        {
            return TryTakeFromOutgoingBuffer(Find.CurrentMap, thing);
        }

        private static IEnumerable<Building_Stargate> OutgoingGates(Map map)
        {
            return map == null
                ? Array.Empty<Building_Stargate>()
                : map.listerThings.AllThings.OfType<Building_Stargate>().Where(gate => gate.CanEditOutgoingBuffer);
        }
    }
}
