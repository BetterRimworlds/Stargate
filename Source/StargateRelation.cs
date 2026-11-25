using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate
{
    /// One relationship row, keyed exclusively by numeric ThingIDs.
    ///
    /// Both endpoints are stored so a traveler's implant can carry the other
    /// side of a relationship it does not own itself (for example a parent's
    /// implant can carry the child -> parent rows, and a child's implant can
    /// carry both Parent rows). Names, genders and backstories are never used
    /// for matching.
    public class StargateRelation : IExposable
    {
        /// ThingID of the pawn that owns this relationship row.
        /// -1 means "the owner of the implant this row is stored on" and is only
        /// used when loading snapshots written by older builds.
        public int ownerId = -1;

        /// ThingID of the other pawn. Serialized as "pawn" so old snapshots
        /// (and their numeric target) still load.
        public int otherId = -1;

        public string relationship;
        public int startTicks = -1;
        // A resolved snapshot must not resurrect a relationship later removed in play.
        public bool resolved;

        public StargateRelation()
        {
        }

        public StargateRelation(int ownerId, int otherId, string relationship)
        {
            this.ownerId = ownerId;
            this.otherId = otherId;
            this.relationship = relationship;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref this.ownerId, "owner", -1);
            Scribe_Values.Look(ref this.otherId, "pawn", -1);
            Scribe_Values.Look(ref this.relationship, "relationship");
            Scribe_Values.Look(ref this.startTicks, "startTicks", -1);
            Scribe_Values.Look(ref this.resolved, "resolved", false);
        }

        public StargateRelation Clone()
        {
            return new StargateRelation(this.ownerId, this.otherId, this.relationship)
            { startTicks = this.startTicks, resolved = this.resolved };
        }

        public string Key => this.ownerId + ":" + this.otherId + ":" + (this.relationship ?? string.Empty);
    }
}
