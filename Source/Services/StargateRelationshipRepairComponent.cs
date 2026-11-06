// ==== Source/Services/StargateRelationshipRepairComponent.cs ====
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Repairs relationship trackers that were damaged by older Stargate builds.
    /// The repair runs once per save after loading, using the GateTravelerImplant
    /// snapshots as the source of truth.
    public class StargateRelationshipRepairComponent : GameComponent
    {
        // Version 2 adds ghost world-pawn cleanup before relationship rebuild.
        // Version 3 rebuilt snapshots with rename-proof identity.
        // Version 4 narrows that identity to birth tick plus backstory, so
        // unrelated same-named colonists are no longer treated as duplicates.
        private const int CurrentRepairVersion = 4;

        private int repairVersion = 0;

        public StargateRelationshipRepairComponent(Game game)
        {
        }

        public override void ExposeData()
        {
            base.ExposeData();

            Scribe_Values.Look(ref repairVersion, "stargateRelationshipRepairVersion", 0);
        }

        public override void LoadedGame()
        {
            base.LoadedGame();

            // Ghost detection is cheap and should run on every load, not only
            // once when a repair version is introduced.
            StargatePawnService.RemoveGhostWorldPawns();

            // Run independently of the relationship repair version. A partner
            // can arrive after an older save has already completed its repair.
            StargatePsychicBondService.RestorePsychicBonds();

            if (repairVersion >= CurrentRepairVersion)
            {
                return;
            }

            Log.Message("[Stargate] Repairing relationships damaged by an older build.");
            StargatePawnService.RebuildRelationships();
            repairVersion = CurrentRepairVersion;
        }
    }
}
