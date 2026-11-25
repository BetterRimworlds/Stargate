using BetterRimworlds.Stargate.Services;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate
{
    [HarmonyPatch(typeof(Pawn), "get_Suspended")]
    internal static class OffworldTravelerSuspendedPatch
    {
        private static void Postfix(Pawn __instance, ref bool __result)
        {
            if (StargateOffworldTravelers.Contains(__instance)) __result = true;
        }
    }

    [HarmonyPatch(typeof(SocialCardUtility), "GetPawnSituationLabel")]
    internal static class OffworldTravelerStatusPatch
    {
        private static bool Prefix(Pawn pawn, ref string __result)
        {
            if (!StargateOffworldTravelers.Contains(pawn)) return true;
            __result = "StargateOffworld".Translate();
            return false;
        }
    }
}
