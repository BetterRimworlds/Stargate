using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    internal static class StargateRelationshipSnapshot
    {
        internal static List<StargateRelation> Capture(Pawn pawn, IEnumerable<Pawn> candidates)
        {
            var captured = new List<StargateRelation>();
            if (pawn == null)
            {
                return captured;
            }

            foreach (DirectPawnRelation relation in pawn.relations?.DirectRelations
                ?? new List<DirectPawnRelation>())
            {
                if (relation?.def == null || relation.otherPawn == null)
                {
                    continue;
                }

                captured.Add(new StargateRelation(relation.otherPawn, relation.def.defName, relation));
            }

            foreach (Pawn candidate in candidates ?? Enumerable.Empty<Pawn>())
            {
                if (candidate == null || candidate == pawn)
                {
                    continue;
                }

                foreach (DirectPawnRelation relation in candidate.relations?.DirectRelations
                    ?? new List<DirectPawnRelation>())
                {
                    if (relation?.def?.defName != "Bond" || relation.otherPawn != pawn)
                    {
                        continue;
                    }

                    captured.Add(new StargateRelation(candidate, relation.def.defName, relation));
                }
            }

            return captured
                .GroupBy(relation => new { relation.pawnID, relation.relationship })
                .Select(group => group.First())
                .ToList();
        }

        // Keep this list explicit: family relations and modded defs are not
        // mutually exclusive merely because they concern the same pawn.
        // Vanilla divorce/remarriage remove Spouse/ExSpouse respectively;
        // romance and breakup similarly replace Lover/Fiance with ExLover.
        internal static bool Incompatible(string first, string second)
        {
            return (first == "Spouse" && second == "ExSpouse")
                || (first == "ExSpouse" && second == "Spouse")
                || (first == "Spouse" && second == "Fiance")
                || (first == "Fiance" && second == "Spouse")
                || (first == "Spouse" && second == "Lover")
                || (first == "Lover" && second == "Spouse")
                || (first == "Lover" && second == "Fiance")
                || (first == "Fiance" && second == "Lover")
                || (first == "ExLover" && (second == "Lover" || second == "Fiance"))
                || (second == "ExLover" && (first == "Lover" || first == "Fiance"));
        }

        internal static List<StargateRelation> Merge(
            IEnumerable<StargateRelation> saved, IEnumerable<StargateRelation> live)
        {
            var snapshot = new List<StargateRelation>(saved ?? Enumerable.Empty<StargateRelation>());
            var current = live.ToList();

            // Positive live evidence supersedes an incompatible saved state even
            // when that live entry was already present in the snapshot.
            snapshot.RemoveAll(existing => existing != null && current.Any(rel =>
                existing.pawnID == rel.pawnID && Incompatible(existing.relationship, rel.relationship)));

            foreach (var rel in current)
            {
                if (rel == null)
                {
                    continue;
                }

                // Merge each live pair individually. Multi-valued relation types
                // (Parent, Child, Sibling, Kin, ExSpouse) legitimately hold many
                // entries, so wholesale replacement by relationship type would
                // drop saved counterparts that are merely not visible in the
                // partially loaded live tracker.
                bool alreadyKnown = snapshot.Any(existing => existing != null
                    && existing.relationship == rel.relationship
                    && existing.pawnID == rel.pawnID);

                if (alreadyKnown)
                {
                    continue;
                }

                // Positive live evidence supersedes conflicting saved states for
                // the same pawn only (engagement -> marriage, breakup, divorce).
                snapshot.RemoveAll(existing => existing != null
                    && existing.pawnID == rel.pawnID
                    && Incompatible(existing.relationship, rel.relationship));

                snapshot.Add(rel);
            }

            return snapshot;
        }

        internal static bool HasConflictingLiveRelation(Pawn pawn, Pawn counterpart, string relationship)
        {
            // Romantic relations above are reflexive in vanilla. Consult BOTH
            // trackers before AddDirectRelation can propagate a stale snapshot
            // to the other pawn, independent of which snapshot rebuilds first.
            return HasConflict(pawn, counterpart, relationship)
                || HasConflict(counterpart, pawn, relationship);
        }

        /// Collapses entries that ended up describing the same counterpart, for
        /// example when a dead record was retargeted onto the living pawn whose
        /// relation was already captured under the live ID.
        internal static void Deduplicate(List<StargateRelation> relationships)
        {
            if (relationships == null || relationships.Count < 2)
            {
                return;
            }

            var seen = new HashSet<string>();
            relationships.RemoveAll(relationship =>
                relationship == null
                || !seen.Add(relationship.pawnID + ":" + (relationship.relationship ?? string.Empty)));
        }

        private static bool HasConflict(Pawn pawn, Pawn counterpart, string relationship)
        {
            return pawn?.relations?.DirectRelations?.Any(rel => rel?.otherPawn == counterpart
                && rel.def != null && Incompatible(relationship, rel.def.defName)) == true;
        }
    }
}
