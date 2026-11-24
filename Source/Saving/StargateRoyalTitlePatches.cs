// ==== Source/Saving/StargateRoyalTitlePatches.cs ====
using HarmonyLib;
using RimWorld;
using Verse;
using BetterRimworlds.Stargate.Services;

namespace BetterRimworlds.Stargate.Saving
{
    /// Repairs corrupt RoyalTitle faction references as soon as a save (or a
    /// Stargate buffer file) finishes loading, before vanilla's PostLoadInit
    /// calls AssignHeirIfNone() with the null faction.
    ///
    /// This makes existing saves self-healing instead of requiring manual XML
    /// edits. StargateRecallOperator also calls the service directly as a
    /// second line of defence for pawns rematerialized from an existing buffer.
    [HarmonyPatch(typeof(Pawn_RoyaltyTracker), nameof(Pawn_RoyaltyTracker.ExposeData))]
    public static class StargateRoyalTitleLoadPatch
    {
        public static void Prefix(Pawn_RoyaltyTracker __instance)
        {
            if (Scribe.mode != LoadSaveMode.PostLoadInit)
            {
                return;
            }

            StargateRoyalTitleService.RepairFactionReferences(__instance?.pawn);
        }
    }

    /// Last-resort guards for any null faction that survives the repair (for
    /// example a mod recreating the title later). Vanilla dereferences
    /// faction.def directly in these title-order helpers, so a single corrupt
    /// title crashes room-requirement thoughts, inheritance, and title changes.
    /// With no faction there is no title order, so the vanilla "no such title"
    /// result (null) is the only meaningful answer.
    [HarmonyPatch(typeof(RoyalTitleDefExt), nameof(RoyalTitleDefExt.GetPreviousTitle))]
    public static class StargateRoyalTitlePreviousTitleGuardPatch
    {
        public static bool Prefix(Faction faction, ref RoyalTitleDef __result)
        {
            if (faction?.def != null)
            {
                return true;
            }

            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(RoyalTitleDefExt), nameof(RoyalTitleDefExt.GetNextTitle))]
    public static class StargateRoyalTitleNextTitleGuardPatch
    {
        public static bool Prefix(Faction faction, ref RoyalTitleDef __result)
        {
            if (faction?.def != null)
            {
                return true;
            }

            __result = null;
            return false;
        }
    }

    [HarmonyPatch(typeof(RoyalTitleDefExt), nameof(RoyalTitleDefExt.GetPreviousTitle_IncludeNonRewardable))]
    public static class StargateRoyalTitlePreviousTitleIncludingNonRewardableGuardPatch
    {
        public static bool Prefix(Faction faction, ref RoyalTitleDef __result)
        {
            if (faction?.def != null)
            {
                return true;
            }

            __result = null;
            return false;
        }
    }

    /// Room-requirement thoughts are recalculated long after load, so a title
    /// broken at runtime (or by another mod after PostLoadInit) would otherwise
    /// stay corrupt until the next save load. Repair lazily before vanilla
    /// selects the title whose requirements it is about to compare.
    [HarmonyPatch(typeof(Pawn_RoyaltyTracker), nameof(Pawn_RoyaltyTracker.HighestTitleWithBedroomRequirements))]
    public static class StargateRoyalTitleBedroomRequirementRepairPatch
    {
        public static void Prefix(Pawn_RoyaltyTracker __instance)
        {
            StargateRoyalTitleService.RepairFactionReferences(__instance?.pawn);
        }
    }

    [HarmonyPatch(typeof(Pawn_RoyaltyTracker), nameof(Pawn_RoyaltyTracker.HighestTitleWithThroneRoomRequirements))]
    public static class StargateRoyalTitleThroneRoomRequirementRepairPatch
    {
        public static void Prefix(Pawn_RoyaltyTracker __instance)
        {
            StargateRoyalTitleService.RepairFactionReferences(__instance?.pawn);
        }
    }

    /// Dictionary.TryGetValue(null) throws ArgumentNullException; returning
    /// zero favor is the vanilla meaning of "no favor with that faction".
    [HarmonyPatch(typeof(Pawn_RoyaltyTracker), nameof(Pawn_RoyaltyTracker.GetFavor))]
    public static class StargateRoyalTitleNullFavorPatch
    {
        public static bool Prefix(Faction faction, ref int __result)
        {
            if (faction != null)
            {
                return true;
            }

            __result = 0;
            return false;
        }
    }
}
