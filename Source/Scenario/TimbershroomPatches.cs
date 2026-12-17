// ==== Source/Scenario/TimbershroomPatches.cs ====
#if RIMWORLD16 || RIMWORLD17
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate;

/// RimWorld 1.6 introduced <c>Plant_Timbershroom</c> — a vanilla <c>cavePlant</c>
/// with the default <c>cavePlantWeight</c> of 1. Tok'ra caverns are soil under
/// natural thin roofs, so the vanilla wild-plant spawner (<see cref="GenStep_Plants"/>
/// at mapgen and the runtime regrow in <see cref="WildPlantSpawner"/>) happily
/// scatters — and slowly regrows — Timbershrooms across the map, alongside the
/// bioluminescent flora the CavernArchitect plants deliberately.
///
/// The Tok'ra base is meant to be lit only by bioluminescent cave flora, so skip
/// Timbershroom when the target map is one of our sealed (Tok'ra) maps. Every wild
/// plant spawn path funnels through <see cref="WildPlantSpawner.SpawnPlant"/>, so a
/// single prefix covers both map generation and in-game regrowth. Vanilla caves on
/// other maps are untouched.
[StaticConstructorOnStartup]
public static class TimbershroomPatches
{
    private const string TimbershroomDefName = "Plant_Timbershroom";

    static TimbershroomPatches()
    {
        var harmony = new Harmony("betterrimworlds.stargate.timbershrooms");

        var spawnPlant = AccessTools.Method(
            typeof(WildPlantSpawner),
            nameof(WildPlantSpawner.SpawnPlant),
            new[] { typeof(ThingDef), typeof(Map), typeof(IntVec3), typeof(bool) });
        if (spawnPlant == null)
        {
            Log.Warning("BetterRimworlds.Stargate: WildPlantSpawner.SpawnPlant not found; Timbershroom patch skipped.");
            return;
        }

        harmony.Patch(
            spawnPlant,
            prefix: new HarmonyMethod(typeof(TimbershroomPatches), nameof(SpawnPlant_Prefix))
        );
    }

    public static bool SpawnPlant_Prefix(ThingDef plant, Map map)
    {
        if (plant?.defName != TimbershroomDefName) return true;

        var sealedComp = map.GetComponent<MapComponent_SealedFromSky>();
        return sealedComp?.isSealed != true;
    }
}
#endif
