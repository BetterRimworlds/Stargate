using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Identity checks used while resolving a saved relationship target.
    ///
    /// The fingerprint is backstory plus birth tick, and it is what decides
    /// identity. A display name can be edited at any time, and a surname alone
    /// is shared by unrelated families, so neither is safe on its own. Birth
    /// tick separates same-named colonists from the same colony, and backstory
    /// separates colonists born at the same tick. Numeric IDs remain the anchor
    /// whenever the fingerprint is unavailable.
    internal static class StargatePawnIdentity
    {
        internal readonly struct Fingerprint
        {
            internal readonly long BirthTicks;
            internal readonly object Childhood;
            internal readonly object Adulthood;

            internal Fingerprint(long birthTicks, object childhood, object adulthood)
            {
                BirthTicks = birthTicks;
                Childhood = childhood;
                Adulthood = adulthood;
            }

            public bool Equals(Fingerprint other)
            {
                return BirthTicks == other.BirthTicks
                    && object.Equals(Childhood, other.Childhood)
                    && object.Equals(Adulthood, other.Adulthood);
            }

            public override bool Equals(object obj)
            {
                return obj is Fingerprint other && Equals(other);
            }

            public override int GetHashCode()
            {
                return (BirthTicks.GetHashCode() * 397)
                    ^ (Childhood?.GetHashCode() ?? 0)
                    ^ (Adulthood?.GetHashCode() ?? 0);
            }
        }

        internal static bool SameRecord(Pawn incoming, Pawn existing)
        {
            if (incoming == null || existing == null || incoming.def != existing.def
                || incoming.gender != existing.gender)
            {
                return false;
            }

            // The fingerprint is stable across renames, which is the case that
            // split returning travellers into a second identity.
            if (TryFingerprint(incoming, out Fingerprint incomingPrint)
                && TryFingerprint(existing, out Fingerprint existingPrint))
            {
                return incomingPrint.Equals(existingPrint);
            }

            return incoming.thingIDNumber == existing.thingIDNumber
                ? NamesMatch(incoming.Name, existing.Name)
                : NamesEqual(incoming.Name, existing.Name);
        }

        /// True only when both records carry a fingerprint and it agrees.
        /// Use this where a mutable name must never be allowed to decide.
        internal static bool SamePerson(Pawn first, Pawn second)
        {
            if (first == null || second == null || first.def != second.def
                || first.gender != second.gender)
            {
                return false;
            }

            return TryFingerprint(first, out Fingerprint firstPrint)
                && TryFingerprint(second, out Fingerprint secondPrint)
                && firstPrint.Equals(secondPrint);
        }

        internal static bool TryFingerprint(Pawn pawn, out Fingerprint fingerprint)
        {
            fingerprint = default;

            if (pawn?.story == null || pawn.ageTracker == null)
            {
                return false;
            }

#if RIMWORLD12 || RIMWORLD13
            object childhood = pawn.story.childhood;
            object adulthood = pawn.story.adulthood;
#else
            object childhood = pawn.story.Childhood;
            object adulthood = pawn.story.Adulthood;
#endif

            if (childhood == null && adulthood == null)
            {
                return false;
            }

            fingerprint = new Fingerprint(pawn.ageTracker.BirthAbsTicks, childhood, adulthood);
            return true;
        }

        internal static bool HasBackstoryIdentity(Pawn pawn)
        {
            return TryFingerprint(pawn, out _);
        }

        internal static bool BackstoriesMatch(Pawn first, Pawn second)
        {
            return TryFingerprint(first, out Fingerprint firstPrint)
                && TryFingerprint(second, out Fingerprint secondPrint)
                && object.Equals(firstPrint.Childhood, secondPrint.Childhood)
                && object.Equals(firstPrint.Adulthood, secondPrint.Adulthood);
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
