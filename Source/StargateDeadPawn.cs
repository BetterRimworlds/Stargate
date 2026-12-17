using Verse;

namespace BetterRimworlds.Stargate
{
    // Membership means dead. This is descriptive metadata, never a pawn factory.
    public class StargateDeadPawn : IExposable
    {
        public string thingId;
        public string fullName;

        internal int NumericId
        {
            get
            {
                if (string.IsNullOrEmpty(thingId)) return -1;
                int start = thingId.Length;
                while (start > 0 && char.IsDigit(thingId[start - 1])) start--;
                return int.TryParse(thingId.Substring(start), out int id) ? id : -1;
            }
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref thingId, "thingId");
            Scribe_Values.Look(ref fullName, "fullName");
        }
    }
}
