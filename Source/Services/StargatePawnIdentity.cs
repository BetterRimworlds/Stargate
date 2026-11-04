using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Identity checks used while resolving a saved relationship target.
    /// Numeric IDs remain the anchor; the short name check only permits a
    /// changed surname for the same first and nick names.
    internal static class StargatePawnIdentity
    {
        internal static bool SameRecord(Pawn incoming, Pawn existing)
        {
            if (incoming == null || existing == null || incoming.def != existing.def
                || incoming.gender != existing.gender)
            {
                return false;
            }

            return incoming.thingIDNumber == existing.thingIDNumber
                ? NamesMatch(incoming.Name, existing.Name)
                : NamesEqual(incoming.Name, existing.Name);
        }

        internal static bool Matches(Pawn candidate, StargateRelation relationship)
        {
            if (candidate == null || relationship == null)
            {
                return false;
            }

            if (relationship.pawnGender != Gender.None
                && candidate.gender != relationship.pawnGender)
            {
                return false;
            }

            return NamesMatch(candidate.Name, relationship.pawnName);
        }

        internal static bool Matches(Pawn candidate, int expectedThingId, StargateRelation relationship)
        {
            return candidate != null
                && candidate.thingIDNumber == expectedThingId
                && Matches(candidate, relationship);
        }

        internal static void PersistResolvedId(StargateRelation relationship, int resolvedThingId)
        {
            if (relationship != null)
            {
                relationship.pawnID = resolvedThingId;
            }
        }

        internal static bool NamesMatch(Name candidate, Name snapshot)
        {
            if (candidate == null || snapshot == null)
            {
                return candidate == null && snapshot == null;
            }

            if (candidate.Equals(snapshot))
            {
                return true;
            }

            NameTriple candidateTriple = candidate as NameTriple;
            NameTriple snapshotTriple = snapshot as NameTriple;
            return candidateTriple != null
                && snapshotTriple != null
                && candidateTriple.First == snapshotTriple.First
                && candidateTriple.Nick == snapshotTriple.Nick;
        }

        internal static bool NamesEqual(Name first, Name second)
        {
            if (first == null || second == null)
            {
                return first == null && second == null;
            }

            return first.Equals(second);
        }
    }
}
