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
        private const int CurrentRepairVersion = 2;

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

            // A destroyed dead-list record reports as Missing until its health
            // state says Dead. This is safe to repeat on every load. Off-world
            // Gate Travelers are skipped inside, so they keep reading as Missing.
            StargatePawnService.MarkDestroyedWorldPawnsDead();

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
