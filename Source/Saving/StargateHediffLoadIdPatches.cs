// ==== Source/Saving/StargateHediffLoadIdPatches.cs ====
using System;
using System.Collections.Generic;
using HarmonyLib;
using Verse;

namespace BetterRimworlds.Stargate.Saving;

/// Recovers saves that already contain duplicate hediff loadIDs (typically from
/// older Stargate imports that preserved foreign IDs).
///
/// During ResolveAllCrossReferences, each ILoadReferenceable is registered by
/// GetUniqueLoadID(). A second hediff with the same loadID would otherwise log:
///
///   Cannot register ... GateTravelerImplant ... Id already used by ...
///
/// and fail to register, breaking later cross-references. Remap the colliding
/// hediff onto a fresh destination-world ID before registration.
///
/// Verb-owning hediffs (ArchotechArm and similar) also persist verb loadIDs
/// under the hediff unique-ID prefix. Rewrite those in the same pass so verb
/// registration does not collide and the next save/load stays consistent.
///
/// Because this Prefix executes outside vanilla LoadedObjectDirectory.RegisterLoaded's
/// try/catch, it must stay defensive against orphaned mod hediffs (hediff.def == null)
/// and never allow an exception to abort ScribeLoader.FinalizeLoading().
[HarmonyPatch(typeof(LoadedObjectDirectory), nameof(LoadedObjectDirectory.RegisterLoaded))]
public static class StargateHediffLoadIdPatches
{
    private const int MaxAllocationAttempts = 100_000;

    public static void Prefix(
        ILoadReferenceable reffable,
        Dictionary<string, ILoadReferenceable> ___allObjectsByLoadID
    )
    {
        if (reffable is not Hediff hediff || hediff.def == null)
        {
            return;
        }

        if (___allObjectsByLoadID == null || Find.UniqueIDsManager == null)
        {
            return;
        }

        try
        {
            // Capture before reassignment: verbs use this as their loadID prefix.
            string previousUniqueId = hediff.GetUniqueLoadID();
            if (string.IsNullOrEmpty(previousUniqueId))
            {
                return;
            }

            if (!___allObjectsByLoadID.TryGetValue(previousUniqueId, out ILoadReferenceable existing)
                || ReferenceEquals(existing, hediff))
            {
                return;
            }

            int previousId = hediff.loadID;
            string newUniqueId = null;
            for (int attempt = 0; attempt < MaxAllocationAttempts; attempt++)
            {
                hediff.loadID = Find.UniqueIDsManager.GetNextHediffID();
                newUniqueId = hediff.GetUniqueLoadID();
                if (!string.IsNullOrEmpty(newUniqueId)
                    && !___allObjectsByLoadID.ContainsKey(newUniqueId))
                {
                    break;
                }
            }

            if (string.IsNullOrEmpty(newUniqueId) || ___allObjectsByLoadID.ContainsKey(newUniqueId))
            {
                hediff.loadID = previousId;
                return;
            }

            // Parents register before nested verbs, so this runs early enough for
            // the verbs' own RegisterLoaded calls to use the rewritten IDs.
            int remappedVerbs = StargateLoadIdRemapper.RemapOwnedVerbLoadIds(
                hediff,
                previousUniqueId
            );

            string verbNote = remappedVerbs > 0
                ? $" (also remapped {remappedVerbs} owned verb loadID(s))"
                : string.Empty;

            string pawnLabel = hediff.pawn?.def != null
                ? hediff.pawn.LabelShortCap
                : "unknown pawn";

            Log.Warning(
                $"[Stargate] Remapped duplicate hediff loadID {previousId} -> {hediff.loadID} " +
                $"({hediff.def.defName} on {pawnLabel}) " +
                $"to repair save corruption from cross-world Stargate travel.{verbNote}"
            );
        }
        catch (Exception ex)
        {
            Log.Warning(
                $"[Stargate] Skipped duplicate hediff loadID check for {hediff.GetType().Name}: {ex.Message}"
            );
        }
    }
}
