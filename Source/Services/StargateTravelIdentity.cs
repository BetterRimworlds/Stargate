using System;
using System.Linq;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Identity used to reconcile explicitly retained offworld departures, and
    /// to recognise legacy destroyed departure copies. It is deliberately not
    /// used to merge arbitrary untracked pawns.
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

            // One or both records predate travellerId. Match the local departure
            // copy by race/kind/gender and backstory. BirthAbsTicks cannot be
            // compared here: timeline correction mutates it in transit, and
            // repeated legacy round trips leave the two copies arbitrarily far
            // apart even though they are the same pawn with the same ThingID.
            return LegacyDepartureIdentityMatches(incoming, existing);
        }

        internal static bool LegacyFingerprintMatches(Pawn first, Pawn second)
        {
            if (!LegacyIdentityFieldsMatch(first, second))
            {
                return false;
            }

            return TryFingerprint(first, out Fingerprint firstPrint)
                && TryFingerprint(second, out Fingerprint secondPrint)
                && firstPrint.Equals(secondPrint);
        }

        private static bool LegacyDepartureIdentityMatches(Pawn first, Pawn second)
        {
            if (!LegacyIdentityFieldsMatch(first, second))
            {
                return false;
            }

            return TryBackstory(first, out object firstChildhood, out object firstAdulthood)
                && TryBackstory(second, out object secondChildhood, out object secondAdulthood)
                && object.Equals(firstChildhood, secondChildhood)
                && object.Equals(firstAdulthood, secondAdulthood);
        }

        private static bool LegacyIdentityFieldsMatch(Pawn first, Pawn second)
        {
            if (first == null || second == null
                || first.def != second.def
                || first.kindDef != second.kindDef
                || first.gender != second.gender)
            {
                return false;
            }

            return GetImplant(first) != null && GetImplant(second) != null;
        }

        private static bool TryBackstory(Pawn pawn, out object childhood, out object adulthood)
        {
            childhood = null;
            adulthood = null;

            if (pawn?.story == null)
            {
                return false;
            }

#if RIMWORLD12 || RIMWORLD13
            childhood = pawn.story.childhood;
            adulthood = pawn.story.adulthood;
#else
            childhood = pawn.story.Childhood;
            adulthood = pawn.story.Adulthood;
#endif

            return childhood != null || adulthood != null;
        }

        private static bool TryFingerprint(Pawn pawn, out Fingerprint fingerprint)
        {
            fingerprint = default;

            if (pawn?.ageTracker == null
                || !TryBackstory(pawn, out object childhood, out object adulthood))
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
