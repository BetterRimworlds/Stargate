using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// ThingID-keyed relationship capture and restore.
    ///
    /// Rules:
    ///   * A pawn's ThingID is the relationship mapper. Nothing here inspects
    ///     names, genders or backstories.
    ///   * Both sides of every relationship are captured: rows the traveler
    ///     owns AND rows another pawn owns that point at the traveler.
    ///   * Restore only fills in missing rows; it never deletes anything.
    internal static class StargateRelationshipService
    {
        private static readonly FieldInfo BackReferencesField =
            typeof(Pawn_RelationsTracker).GetField(
                "pawnsWithDirectRelationsWithMe",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo GainedOrLostMethod =
            typeof(Pawn_RelationsTracker).GetMethod(
                "GainedOrLostDirectRelation",
                BindingFlags.Instance | BindingFlags.NonPublic);

        internal static PawnRelationDef Define(string defName)
        {
            return DefDatabase<PawnRelationDef>.GetNamedSilentFail(defName);
        }

        /// Captures both directions of every relationship that touches
        /// <paramref name="pawn"/>: its own rows, plus every other pawn's rows
        /// whose target is this pawn.
        internal static List<StargateRelation> Capture(Pawn pawn, IEnumerable<Pawn> allPawns)
        {
            var result = new Dictionary<string, StargateRelation>();
            if (pawn?.relations == null)
            {
                return new List<StargateRelation>();
            }

            int pawnId = pawn.thingIDNumber;

            foreach (DirectPawnRelation relation in pawn.relations.DirectRelations)
            {
                Add(result, pawnId, relation);
            }

            foreach (Pawn other in allPawns ?? Enumerable.Empty<Pawn>())
            {
                if (other == null || other == pawn || other.relations?.DirectRelations == null)
                {
                    continue;
                }

                foreach (DirectPawnRelation relation in other.relations.DirectRelations)
                {
                    if (relation?.otherPawn != pawn)
                    {
                        continue;
                    }

                    Add(result, other.thingIDNumber, relation);
                }
            }

            return result.Values.ToList();
        }

        private static void Add(Dictionary<string, StargateRelation> result, int ownerId, DirectPawnRelation relation)
        {
            if (relation?.def == null || relation.otherPawn == null || relation.def.implied)
            {
                return;
            }

            var row = new StargateRelation(ownerId, relation.otherPawn.thingIDNumber, relation.def.defName);
            if (!result.ContainsKey(row.Key))
            {
                result[row.Key] = row;
            }
        }

        internal static void MergeInto(List<StargateRelation> target, IEnumerable<StargateRelation> extra)
        {
            if (target == null || extra == null)
            {
                return;
            }

            var keys = new HashSet<string>(target.Where(r => r != null).Select(r => r.Key));
            foreach (StargateRelation row in extra)
            {
                if (row == null || string.IsNullOrEmpty(row.relationship))
                {
                    continue;
                }

                if (keys.Add(row.Key))
                {
                    target.Add(row.Clone());
                }
            }
        }

        internal static void Deduplicate(List<StargateRelation> rows)
        {
            if (rows == null || rows.Count < 2)
            {
                return;
            }

            var keys = new HashSet<string>();
            rows.RemoveAll(row => row == null || !keys.Add(row.Key));
        }

        internal static Dictionary<int, Pawn> BuildLookup(IEnumerable<Pawn> extra = null)
        {
            var lookup = new Dictionary<int, Pawn>();

            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead
                .Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Concat(extra ?? Enumerable.Empty<Pawn>()))
            {
                if (pawn == null || pawn.Destroyed)
                {
                    continue;
                }

                lookup[pawn.thingIDNumber] = pawn;
            }

            return lookup;
        }

        /// Fills in every missing row stored on the implant's owner. Rows that
        /// involve pawns not present in this save are retained for a later
        /// world; nothing is discarded.
        internal static int RestoreAll(Pawn pawn, IReadOnlyDictionary<int, Pawn> lookup)
        {
            GateTravelerImplant implant = GetImplant(pawn);
            if (implant?.relationships == null || lookup == null)
            {
                return 0;
            }

            int added = 0;
            int pawnId = pawn.thingIDNumber;

            foreach (StargateRelation row in implant.relationships.ToList())
            {
                if (row == null || string.IsNullOrEmpty(row.relationship))
                {
                    continue;
                }

                PawnRelationDef def = Define(row.relationship);
                if (def == null || def.implied)
                {
                    continue;
                }

                int ownerId = row.ownerId >= 0 ? row.ownerId : pawnId;

                // The row is owned by the traveler: restore traveler -> other.
                if (ownerId == pawnId)
                {
                    if (row.otherId == pawnId || !lookup.TryGetValue(row.otherId, out Pawn other))
                    {
                        continue;
                    }

                    added += Ensure(pawn, other, def) ? 1 : 0;
                    continue;
                }

                // The row is owned by somebody else but points at the traveler:
                // restore that pawn's side (this is the "both sides" half).
                if (row.otherId == pawnId && lookup.TryGetValue(ownerId, out Pawn owner) && owner != pawn)
                {
                    added += Ensure(owner, pawn, def) ? 1 : 0;
                }
            }

            return added;
        }

        private static GateTravelerImplant GetImplant(Pawn pawn)
        {
            if (pawn?.health?.hediffSet?.hediffs == null)
            {
                return null;
            }

            return pawn.health.hediffSet.hediffs.OfType<GateTravelerImplant>().FirstOrDefault();
        }

        /// Adds a relation only when that side is missing. If the reflexive
        /// reverse already exists, the missing half copies its start tick
        /// instead of creating a duplicate reciprocal row.
        internal static bool Ensure(Pawn pawn, Pawn otherPawn, PawnRelationDef def)
        {
            if (pawn?.relations == null || otherPawn?.relations == null || def == null
                || pawn == otherPawn || def.implied)
            {
                return false;
            }

            if (pawn.relations.DirectRelations.Any(rel =>
                    rel?.def == def && rel.otherPawn == otherPawn))
            {
                return false;
            }

            DirectPawnRelation reverse = def.reflexive
                ? otherPawn.relations.DirectRelations.FirstOrDefault(rel =>
                    rel?.def == def && rel.otherPawn == pawn)
                : null;

            if (reverse == null)
            {
                pawn.relations.AddDirectRelation(def, otherPawn);
                return true;
            }

            pawn.relations.DirectRelations.Add(new DirectPawnRelation
            {
                def = def,
                otherPawn = otherPawn,
                startTicks = reverse.startTicks
            });

            AddBackReference(pawn.relations, otherPawn);
            AddBackReference(otherPawn.relations, pawn);
            NotifyTracker(pawn.relations);
            NotifyTracker(otherPawn.relations);
            return true;
        }

        private static void AddBackReference(Pawn_RelationsTracker tracker, Pawn pawn)
        {
            if (BackReferencesField?.GetValue(tracker) is HashSet<Pawn> backReferences)
            {
                backReferences.Add(pawn);
            }
        }

        private static void NotifyTracker(Pawn_RelationsTracker tracker)
        {
            if (GainedOrLostMethod == null)
            {
                return;
            }

            try
            {
                GainedOrLostMethod.Invoke(tracker, null);
            }
            catch (Exception exception)
            {
                Log.Warning("[Stargate] Could not refresh a relation tracker: " + exception.Message);
            }
        }

        /// <summary>
        /// Repoints every in-memory relation that referenced <paramref name="oldPawn"/>
        /// at <paramref name="newPawn"/>. Used when a destroyed/dead world-pawn
        /// record is replaced by the arriving traveler. Duplicate rows are
        /// collapsed and missing reflexive halves are recreated, because moving
        /// a row in place can otherwise leave two rows to the live pawn.
        /// </summary>
        internal static void ReplaceCounterpart(Pawn oldPawn, Pawn newPawn)
        {
            if (oldPawn == null || newPawn == null || oldPawn == newPawn)
            {
                return;
            }

            List<Pawn> all = AllPawns();
            if (!all.Any(pawn => ReferenceEquals(pawn, newPawn)))
            {
                all.Add(newPawn);
            }

            var changedTrackers = new HashSet<Pawn>(PawnReferenceComparer.Instance);

            foreach (Pawn pawn in all)
            {
                if (pawn == null || pawn == oldPawn || pawn.relations?.DirectRelations == null)
                {
                    continue;
                }

                List<DirectPawnRelation> rows = pawn.relations.DirectRelations;
                bool changed = false;

                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    DirectPawnRelation relation = rows[i];
                    if (relation?.otherPawn != oldPawn)
                    {
                        continue;
                    }

                    // The arriving pawn must never be given a self-relation to
                    // its own destroyed departure copy.
                    if (ReferenceEquals(pawn, newPawn))
                    {
                        rows.RemoveAt(i);
                        changed = true;
                        continue;
                    }

                    bool alreadyLive = rows.Any(other => other != null
                        && other != relation
                        && other.def == relation.def
                        && other.otherPawn == newPawn);

                    if (alreadyLive)
                    {
                        rows.RemoveAt(i);
                    }
                    else
                    {
                        relation.otherPawn = newPawn;
                    }

                    changed = true;
                }

                if (changed)
                {
                    changedTrackers.Add(pawn);
                }
            }

            // Retargeting a reflexive row must leave a matching half on the
            // arriving pawn. Ensure adds only the missing half and preserves
            // the existing start tick.
            foreach (Pawn pawn in changedTrackers)
            {
                foreach (DirectPawnRelation relation in pawn.relations.DirectRelations
                    .Where(row => row?.otherPawn == newPawn && row.def?.reflexive == true)
                    .ToList())
                {
                    Ensure(newPawn, pawn, relation.def);
                }
            }

            DeduplicateTrackers(all);
            RebuildBackReferences(all);
            NotifyAll(all);
        }

        /// <summary>
        /// Removes exact duplicate direct rows (same def and same counterpart
        /// object). This is safe for existing saves: distinct Parent targets and
        /// distinct romance partners are different counterpart objects and are
        /// preserved.
        /// </summary>
        internal static void RepairAllDirectRelations()
        {
            List<Pawn> all = AllPawns();
            DeduplicateTrackers(all);
            RebuildBackReferences(all);
            NotifyAll(all);
        }

        /// <summary>
        /// One-way migration for records split by older builds that used a
        /// different ThingID for the same traveller. A destroyed world-pawn
        /// record is merged into the single live pawn whose complete
        /// birth/backstory/race/kind/gender fingerprint matches and which also
        /// carries a Gate Traveler implant. Ambiguous matches are left alone.
        /// </summary>
        internal static int MigrateLegacySplitRecords()
        {
            List<Pawn> all = AllPawns();
            List<Pawn> destroyed = all
                .Where(pawn => pawn.Destroyed
                    && !pawn.Discarded
                    && pawn.relations != null
                    && StargateTravelIdentity.GetImplant(pawn) != null
                    && Find.WorldPawns.Contains(pawn))
                .ToList();
            List<Pawn> live = all
                .Where(pawn => !pawn.Dead
                    && !pawn.Destroyed
                    && !pawn.Discarded
                    && pawn.relations != null
                    && StargateTravelIdentity.GetImplant(pawn) != null)
                .ToList();

            if (destroyed.Count == 0 || live.Count == 0)
            {
                return 0;
            }

            var destroyedMatches = new Dictionary<Pawn, List<Pawn>>(PawnReferenceComparer.Instance);
            var liveMatches = new Dictionary<Pawn, List<Pawn>>(PawnReferenceComparer.Instance);

            foreach (Pawn stale in destroyed)
            {
                List<Pawn> matches = live
                    .Where(candidate => StargateTravelIdentity.LegacyFingerprintMatches(candidate, stale))
                    .ToList();

                if (matches.Count == 0)
                {
                    continue;
                }

                destroyedMatches[stale] = matches;

                foreach (Pawn match in matches)
                {
                    if (!liveMatches.TryGetValue(match, out List<Pawn> list))
                    {
                        list = new List<Pawn>();
                        liveMatches[match] = list;
                    }

                    list.Add(stale);
                }
            }

            int migrated = 0;

            foreach (KeyValuePair<Pawn, List<Pawn>> pair in destroyedMatches)
            {
                Pawn stale = pair.Key;

                if (pair.Value.Count != 1)
                {
                    Log.Warning(
                        $"[Stargate] Legacy duplicate record {stale.LabelShortCap} "
                        + $"({stale.thingIDNumber}) has {pair.Value.Count} live fingerprint "
                        + "matches; leaving it unresolved.");
                    continue;
                }

                Pawn livePawn = pair.Value[0];

                if (!liveMatches.TryGetValue(livePawn, out List<Pawn> staleMatches)
                    || staleMatches.Count != 1)
                {
                    Log.Warning(
                        $"[Stargate] Live pawn {livePawn.LabelShortCap} "
                        + $"({livePawn.thingIDNumber}) has more than one destroyed fingerprint "
                        + "match; leaving the legacy duplicate unresolved.");
                    continue;
                }

                ReplaceCounterpart(stale, livePawn);

                if (Find.WorldPawns.Contains(stale))
                {
                    Find.WorldPawns.RemovePawn(stale);
                }

                migrated++;
                Log.Warning(
                    $"[Stargate] Merged legacy destroyed record {stale.LabelShortCap} "
                    + $"({stale.thingIDNumber}) into live {livePawn.LabelShortCap} "
                    + $"({livePawn.thingIDNumber}).");
            }

            if (migrated > 0)
            {
                RepairAllDirectRelations();
            }

            return migrated;
        }

        private static List<Pawn> AllPawns()
        {
            var seen = new HashSet<Pawn>(PawnReferenceComparer.Instance);
            var result = new List<Pawn>();

            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead
                .Concat(Find.WorldPawns.AllPawnsAliveOrDead))
            {
                if (pawn != null && seen.Add(pawn))
                {
                    result.Add(pawn);
                }
            }

            return result;
        }

        private static void DeduplicateTrackers(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn pawn in pawns)
            {
                List<DirectPawnRelation> rows = pawn?.relations?.DirectRelations;
                if (rows == null || rows.Count < 2)
                {
                    continue;
                }

                var groups = new Dictionary<RelationKey, List<int>>();
                for (int i = 0; i < rows.Count; i++)
                {
                    DirectPawnRelation row = rows[i];
                    if (row?.def == null || row.otherPawn == null)
                    {
                        continue;
                    }

                    var key = new RelationKey(row.def, row.otherPawn);
                    if (!groups.TryGetValue(key, out List<int> indices))
                    {
                        indices = new List<int>();
                        groups[key] = indices;
                    }

                    indices.Add(i);
                }

                foreach (List<int> indices in groups.Values)
                {
                    if (indices.Count < 2)
                    {
                        continue;
                    }

                    int keep = indices[0];
                    PawnRelationDef def = rows[keep].def;

                    if (def.reflexive)
                    {
                        foreach (int index in indices)
                        {
                            Pawn other = rows[index].otherPawn;
                            if (other?.relations?.DirectRelations != null
                                && other.relations.DirectRelations.Any(row =>
                                    row?.def == def && row.otherPawn == pawn))
                            {
                                keep = index;
                                break;
                            }
                        }
                    }

                    for (int i = indices.Count - 1; i >= 0; i--)
                    {
                        int index = indices[i];
                        if (index != keep)
                        {
                            rows.RemoveAt(index);
                        }
                    }
                }
            }
        }

        private static void RebuildBackReferences(IEnumerable<Pawn> pawns)
        {
            List<Pawn> list = pawns.Where(pawn => pawn?.relations != null).ToList();

            foreach (Pawn pawn in list)
            {
                if (BackReferencesField?.GetValue(pawn.relations) is HashSet<Pawn> set)
                {
                    set.Clear();
                }
            }

            foreach (Pawn pawn in list)
            {
                foreach (DirectPawnRelation relation in pawn.relations.DirectRelations)
                {
                    if (relation?.otherPawn?.relations == null)
                    {
                        continue;
                    }

                    if (BackReferencesField?.GetValue(relation.otherPawn.relations) is HashSet<Pawn> incoming)
                    {
                        incoming.Add(pawn);
                    }

                    if (relation.def?.reflexive == true
                        && BackReferencesField?.GetValue(pawn.relations) is HashSet<Pawn> outgoing)
                    {
                        outgoing.Add(relation.otherPawn);
                    }
                }
            }
        }

        private static void NotifyAll(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn pawn in pawns)
            {
                NotifyTracker(pawn?.relations);
            }
        }

        private readonly struct RelationKey : IEquatable<RelationKey>
        {
            private readonly PawnRelationDef def;
            private readonly Pawn other;

            internal RelationKey(PawnRelationDef def, Pawn other)
            {
                this.def = def;
                this.other = other;
            }

            public bool Equals(RelationKey other)
            {
                return this.def == other.def && ReferenceEquals(this.other, other.other);
            }

            public override bool Equals(object obj)
            {
                return obj is RelationKey other && this.Equals(other);
            }

            public override int GetHashCode()
            {
                return ((this.def?.GetHashCode() ?? 0) * 397)
                    ^ RuntimeHelpers.GetHashCode(this.other);
            }
        }

        private sealed class PawnReferenceComparer : IEqualityComparer<Pawn>
        {
            internal static readonly PawnReferenceComparer Instance = new PawnReferenceComparer();

            public bool Equals(Pawn x, Pawn y) => ReferenceEquals(x, y);

            public int GetHashCode(Pawn obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
