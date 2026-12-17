using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate;

/// Powers every luminescent wall from a hidden conduit buried in its own cell.
///
/// Luminescent walls are power consumers (CompPowerTrader, 1 W). RimWorld draws
/// a visible wire from a consumer to the transmitter it is connected to
/// (CompPower.PostPrintOnto) unless that transmitter is a hidden conduit. During
/// map generation the walls are built before the conduit ring, so
/// PowerConnectionMaker.ConnectAllConnectorsToTransmitter latches each wall onto
/// whichever conduit happens to spawn first - often several tiles away - and it
/// is never re-linked when a nearer conduit appears later. That is what leaves
/// the base covered in strewn wires.
///
/// This pass gives each luminescent wall a hidden conduit on its own cell
/// (hidden conduits were added in 1.5 and are allowed to share wall cells) and
/// then reconnects the wall to the nearest transmitter, which is that conduit.
/// The wall stays powered, and no wire is drawn because the transmitter is
/// hidden. On 1.2-1.4 there is no hidden-conduit def, so the walls are simply
/// reconnected to the nearest transmitter instead.
internal static class LuminescentWallPower
{
    private const string WallDefPrefix = "BR_Luminescent";
    private const string WallDefSuffix = "Wall";
    private const string HiddenConduitDefName = "HiddenConduit";

    private static ThingDef hiddenConduitDef;
    private static bool hiddenConduitDefResolved;

    private static ThingDef HiddenConduitDef
    {
        get
        {
            if (!hiddenConduitDefResolved)
            {
                hiddenConduitDef = DefDatabase<ThingDef>.GetNamedSilentFail(HiddenConduitDefName);
                hiddenConduitDefResolved = true;
            }

            return hiddenConduitDef;
        }
    }

    /// True for the Luminescent Walls mod's wall defs (limestone, sandstone,
    /// marble, granite, slate, plasteel...), which are all power consumers.
    public static bool IsLuminescentWall(Thing thing)
    {
        ThingDef def = thing?.def;
        if (def == null || !def.ConnectToPower)
        {
            return false;
        }

        string defName = def.defName;
        return defName != null
            && defName.StartsWith(WallDefPrefix)
            && defName.EndsWith(WallDefSuffix);
    }

    /// Repairs every player-owned luminescent wall on the map. Safe to call
    /// repeatedly: walls already sitting on their own conduit are left alone.
    public static void PowerAll(Map map)
    {
        if (map?.listerThings == null)
        {
            return;
        }

        // ToList(): PowerWall may spawn a hidden conduit, which mutates the
        // lister while we are walking it.
        foreach (Thing thing in map.listerThings.AllThings.ToList())
        {
            if (thing == null || thing.Destroyed || !thing.Spawned)
            {
                continue;
            }

            if (!IsLuminescentWall(thing) || !IsPlayerPower(thing))
            {
                continue;
            }

            try
            {
                PowerWall(map, thing);
            }
            catch (Exception e)
            {
                Log.Warning(
                    "BetterRimworlds.Stargate: failed to power luminescent wall at " +
                    thing.Position + ": " + e
                );
            }
        }
    }

    /// Ensures <paramref name="wall"/> has a conduit on its own cell and is
    /// connected to the nearest transmitter.
    public static void PowerWall(Map map, Thing wall)
    {
        if (map == null || wall == null || wall.Destroyed || !wall.Spawned)
        {
            return;
        }

        CompPower consumer = wall.TryGetComp<CompPower>();
        if (consumer == null)
        {
            return;
        }

        EnsureHiddenConduit(map, wall);

        CompPower transmitter = PowerConnectionMaker.BestTransmitterForConnector(wall.Position, map);
        if (transmitter == null || consumer.connectParent == transmitter)
        {
            return;
        }

        // Re-point the wall at the closest transmitter. This is what removes the
        // long wire the wall latched onto during generation.
        PowerConnectionMaker.DisconnectFromPowerNet(consumer);
        consumer.ConnectToTransmitter(transmitter);

        map.mapDrawer.MapMeshDirty(
            wall.Position,
#if RIMWORLD15 || RIMWORLD16 || RIMWORLD17
            MapMeshFlagDefOf.PowerGrid,
#else
            MapMeshFlag.PowerGrid,
#endif
            regenAdjacentCells: true,
            regenAdjacentSections: false
        );
    }

    private static bool IsPlayerPower(Thing thing)
    {
        if (thing.Faction == Faction.OfPlayer)
        {
            return true;
        }

        Map map = thing.Map;
        return map != null && map.areaManager.Home[thing.Position];
    }

    /// Spawns a hidden conduit inside the wall's cell when the cell has no
    /// conduit yet. Never destroys anything to make room: a wall that cannot
    /// take a conduit simply keeps the connection it already has.
    private static void EnsureHiddenConduit(Map map, Thing wall)
    {
        ThingDef conduitDef = HiddenConduitDef;
        if (conduitDef == null)
        {
            return;
        }

        IntVec3 cell = wall.Position;
        if (!cell.InBounds(map) || HasConduitAt(map, cell))
        {
            return;
        }

        // Mirrors BlueprintSpawner.SpawnConduitAt: conduits may share wall
        // cells, but never spawn over another building or item.
        if (GenSpawn.WouldWipeAnythingWith(
                cell,
                Rot4.North,
                conduitDef,
                map,
                thing => thing.def.category == ThingCategory.Building
                         || thing.def.category == ThingCategory.Item))
        {
            return;
        }

        Thing conduit = ThingMaker.MakeThing(conduitDef);
        Thing spawned = GenSpawn.Spawn(conduit, cell, map, Rot4.North, WipeMode.Vanish);
        if (spawned != null && spawned.def.CanHaveFaction && wall.Faction == Faction.OfPlayer)
        {
            spawned.SetFaction(Faction.OfPlayer);
        }
    }

    private static bool HasConduitAt(Map map, IntVec3 cell)
    {
        return map.thingGrid.ThingsListAt(cell).Any(PowerConduitUtility.IsConduit);
    }
}

/// Newly constructed luminescent walls are powered as soon as they spawn.
/// Scenario-built walls spawn without a faction and are handled by the explicit
/// <see cref="LuminescentWallPower.PowerAll"/> calls in the scenario code.
[HarmonyPatch(typeof(Thing), nameof(Thing.SpawnSetup))]
internal static class LuminescentWallPowerSpawnPatch
{
    public static void Postfix(Thing __instance, Map map, bool respawningAfterLoad)
    {
        if (respawningAfterLoad)
        {
            return;
        }

        if (__instance?.def == null || __instance.Faction != Faction.OfPlayer)
        {
            return;
        }

        if (!LuminescentWallPower.IsLuminescentWall(__instance))
        {
            return;
        }

        LuminescentWallPower.PowerWall(map, __instance);
    }
}

/// Repairs existing saves: after every map load (and after map generation)
/// reconnect all luminescent walls to their own hidden conduits.
[HarmonyPatch(typeof(Map), nameof(Map.FinalizeInit))]
internal static class LuminescentWallPowerMapInitPatch
{
    public static void Postfix(Map __instance)
    {
        LuminescentWallPower.PowerAll(__instance);
    }
}
