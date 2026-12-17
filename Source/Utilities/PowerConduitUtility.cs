using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate;

/// Version-safe conduit identification. BuildingProperties.isPowerConduit only
/// exists from RimWorld 1.5 on, so the defs are matched by name.
internal static class PowerConduitUtility
{
    public static bool IsConduitDef(ThingDef def)
    {
        return def != null
            && (def == ThingDefOf.PowerConduit
                || def.defName == "HiddenConduit"
                || def.defName == "WaterproofConduit");
    }

    public static bool IsConduit(Thing thing)
    {
        return thing != null && IsConduitDef(thing.def);
    }
}
