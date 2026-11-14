using System;
using System.Linq;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Identity used only to recognise a traveller's own destroyed departure
    /// record. It is deliberately not used to decide that two arbitrary pawns
    /// are the same person.
    internal static class StargateTravelIdentity
    {
        internal static string EnsureTravelerId(GateTravelerImplant implant)
        {
            if (implant == null)
            {
                return null;
            }

            if (string.IsNullOrEmpty(implant.travelerId))
            {
                implant.travelerId = Guid.NewGuid().ToString("N");
            }

            return implant.travelerId;
        }

        internal static string GetTravelerId(Pawn pawn)
        {
            return GetImplant(pawn)?.travelerId;
        }

        internal static GateTravelerImplant GetImplant(Pawn pawn)
        {
            if (pawn?.health?.hediffSet?.hediffs == null)
            {
                return null;
            }

            return pawn.health.hediffSet.hediffs
                .OfType<GateTravelerImplant>()
                .FirstOrDefault();
        }

        /// <summary>
        /// The normal Stargate departure path destroys the outbound object,
        /// leaving a world-pawn record with the same ThingID and the same
        /// traveller ID as the copy written to Stargate.xml. That pair is the
        /// only thing this method is intended to recognise.
        /// </summary>
        internal static bool SameDepartureCopy(Pawn incoming, Pawn existing)
        {
            if (incoming == null || existing == null || ReferenceEquals(incoming, existing))
            {
                return false;
            }

            if (incoming.thingIDNumber != existing.thingIDNumber)
            {
                return false;
            }

            string incomingTraveler = GetTravelerId(incoming);
            string existingTraveler = GetTravelerId(existing);

            if (!string.IsNullOrEmpty(incomingTraveler)
                && !string.IsNullOrEmpty(existingTraveler))
            {
                return string.Equals(incomingTraveler, existingTraveler, StringComparison.Ordinal);
            }

            // One or both records predate travellerId. Match them only when the
            // complete birth/backstory fingerprint agrees and both records
            // carry the Gate Traveler implant. This is the same evidence the
            // old identity code used, restricted to the local departure copy
            // (which cannot have drifted because it was created at departure).
            return LegacyFingerprintMatches(incoming, existing);
        }

        internal static bool LegacyFingerprintMatches(Pawn first, Pawn second)
        {
            if (first == null || second == null
                || first.def != second.def
                || first.kindDef != second.kindDef
                || first.gender != second.gender)
            {
                return false;
            }

            if (GetImplant(first) == null || GetImplant(second) == null)
            {
                return false;
            }

            return TryFingerprint(first, out Fingerprint firstPrint)
                && TryFingerprint(second, out Fingerprint secondPrint)
                && firstPrint.Equals(secondPrint);
        }

        private static bool TryFingerprint(Pawn pawn, out Fingerprint fingerprint)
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

        private readonly struct Fingerprint : IEquatable<Fingerprint>
        {
            private readonly long birthTicks;
            private readonly object childhood;
            private readonly object adulthood;

            internal Fingerprint(long birthTicks, object childhood, object adulthood)
            {
                this.birthTicks = birthTicks;
                this.childhood = childhood;
                this.adulthood = adulthood;
            }

            public bool Equals(Fingerprint other)
            {
                return this.birthTicks == other.birthTicks
                    && object.Equals(this.childhood, other.childhood)
                    && object.Equals(this.adulthood, other.adulthood);
            }

            public override bool Equals(object obj)
            {
                return obj is Fingerprint other && this.Equals(other);
            }

            public override int GetHashCode()
            {
                return (this.birthTicks.GetHashCode() * 397)
                    ^ (this.childhood?.GetHashCode() ?? 0)
                    ^ (this.adulthood?.GetHashCode() ?? 0);
            }
        }
    }
}
