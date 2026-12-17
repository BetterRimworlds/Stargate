using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Repairs relationship trackers damaged by older builds and by the
    /// pre-travellerId collision path.
    ///
    /// The exact-duplicate pass is safe and idempotent, so it runs on every
    /// load. The legacy split migration only merges a destroyed world-pawn
    /// record into a live pawn when there is exactly one complete
    /// birth/backstory/race/kind/gender match on each side and both carry a
    /// Gate Traveler implant. Ambiguous records are retained and logged.
    public class StargateRelationshipRepairComponent : GameComponent
    {
        private const int CurrentRepairVersion = 5;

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

            StargateRelationshipService.RepairAllDirectRelations();

            int migrated = StargateRelationshipService.MigrateLegacySplitRecords();
            if (migrated > 0)
            {
                Log.Warning(
                    $"[Stargate] Repaired {migrated} legacy relationship record(s) "
                    + "that had been split across two ThingIDs.");
            }

            repairVersion = CurrentRepairVersion;
        }
    }
}
