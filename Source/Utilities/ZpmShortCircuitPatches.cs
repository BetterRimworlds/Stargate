using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate;

/// <summary>
/// Prevents roofed Archotech ZPMs from discharging in vanilla ShortCircuit ("Zzzt...")
/// explosions when a Stargate is connected to the same PowerNet.
///
/// The ZPM mod intentionally has no Harmony dependency, so its tick-based refund guard
/// only runs after RimWorld's ShortCircuitUtility has already summed StoredEnergy and
/// triggered the 25,000+ Wd explosion. Excluding stabilized ZPMs for the duration of
/// DoShortCircuit stops the explosion and battery drain while still allowing unroofed
/// ZPMs and ordinary batteries on the grid to behave normally.
/// </summary>
[HarmonyPatch(typeof(ShortCircuitUtility), nameof(ShortCircuitUtility.DoShortCircuit))]
internal static class ZpmShortCircuitPatches
{
    public static void Prefix(Building culprit, out List<CompPowerBattery> __state)
    {
        __state = null;

        PowerNet net = culprit?.PowerComp?.PowerNet;
        if (net?.batteryComps == null || net.batteryComps.Count == 0)
        {
            return;
        }

        if (!HasStargateOnNet(net))
        {
            return;
        }

        List<CompPowerBattery> hidden = null;
        for (int i = net.batteryComps.Count - 1; i >= 0; i--)
        {
            CompPowerBattery battery = net.batteryComps[i];
            if (!IsStabilizedZpm(battery))
            {
                continue;
            }

            hidden ??= new List<CompPowerBattery>();
            hidden.Add(battery);
            net.batteryComps.RemoveAt(i);
        }

        __state = hidden;
    }

    public static void Finalizer(Building culprit, List<CompPowerBattery> __state)
    {
        if (__state == null || __state.Count == 0)
        {
            return;
        }

        PowerNet net = culprit?.PowerComp?.PowerNet;
        if (net?.batteryComps == null)
        {
            return;
        }

        for (int i = __state.Count - 1; i >= 0; i--)
        {
            CompPowerBattery battery = __state[i];
            if (!net.batteryComps.Contains(battery))
            {
                net.batteryComps.Add(battery);
            }
        }
    }

    private static bool HasStargateOnNet(PowerNet net)
    {
        return ContainsStargate(net.powerComps)
            || ContainsStargate(net.transmitters)
            || ContainsStargate(net.batteryComps);
    }

    private static bool ContainsStargate<T>(List<T> comps) where T : CompPower
    {
        if (comps == null)
        {
            return false;
        }

        for (int i = 0; i < comps.Count; i++)
        {
            if (comps[i]?.parent?.def?.defName == "Stargate")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsStabilizedZpm(CompPowerBattery battery)
    {
        if (battery?.parent == null)
        {
            return false;
        }

        bool isZpm = battery.parent.def?.defName == "ArchotechZPM"
            || battery.GetType().Name == "CompZPMBattery";
        if (!isZpm)
        {
            return false;
        }

        return battery.parent.Spawned
            && battery.parent.Map != null
            && battery.parent.Map.roofGrid.Roofed(battery.parent.Position);
    }
}
