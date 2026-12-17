using System.Linq;
using Verse;

namespace BetterRimworlds.Stargate
{
    /// <summary>
    /// Stable, read-only entry point for other mods.
    ///
    /// Building_Stargate and StargateBuffer are deliberately internal: their
    /// state machine (buffers, capacitor charge, file-backed matter streams)
    /// must stay under this mod's control. Do not widen this surface beyond
    /// the queries another mod actually needs.
    /// </summary>
    public static class StargateApi
    {
        /// <summary>
        /// True when a Stargate on <paramref name="map"/> has an active
        /// outgoing wormhole, i.e. its event horizon is holding matter and
        /// "Dial Out" is available. This is the same state that drives the
        /// active gate graphic.
        /// </summary>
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

        /// <summary>
        /// Convenience overload for the currently viewed map.
        /// </summary>
        public static bool HasActiveOutgoingWormhole()
        {
            return HasActiveOutgoingWormhole(Find.CurrentMap);
        }
    }
}
