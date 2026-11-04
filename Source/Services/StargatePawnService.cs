// ==== Source/Services/StargatePawnService.cs ====
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    public static class StargatePawnService
    {
        private static IEnumerable<Pawn> GetAllAlivePawns()
        {
            // Include world pawns and gravship/temporary pawns, not just pawns on
            // loaded maps. A colonist left behind on another world can still be
            // tracked as a world pawn, and its GateTravelerImplant snapshot is the
            // only place its relationships survive a cross-world trip.
            return PawnsFinder.All_AliveOrDead
                .Where(pawn => pawn != null && !pawn.Dead && !pawn.Destroyed);
        }

        public static void RebuildRelationships()
        {
            // Remove duplicate dead world-pawn records before resolving
            // snapshots. Their relationships are merged into the live pawns
            // first, so the normal rebuild below can restore anything that was
            // only stored on the ghost.
            RemoveGhostWorldPawns();

            var implantDef = HediffDef.Named("GateTravelerImplant");
            var alivePawns = GetAllAlivePawns().ToList();
            ILookup<int, Pawn> alivePawnsById = alivePawns.ToLookup(pawn => pawn.thingIDNumber);
            var missingPawns = new List<MissingRelationshipMapping>();

            foreach (var pawn in alivePawns)
            {
                if (pawn?.health?.hediffSet == null || !pawn.health.hediffSet.HasHediff(implantDef))
                {
                    continue;
                }

                var gateTravelImplant = pawn.health.hediffSet.hediffs
                    .OfType<GateTravelerImplant>()
                    .FirstOrDefault();

                if (gateTravelImplant?.relationships == null)
                {
                    continue;
                }

                // Merge any newer live relations into the snapshot first. This is a
                // no-op for a just-rematerialized traveler (its tracker is empty)
                // but repairs world pawns whose live relations are incomplete.
                gateTravelImplant.RefreshRelationshipsForStargateEntry();

                bool addedRelationship = false;

                foreach (var relationship in gateTravelImplant.relationships.ToList())
                {
                    if (relationship == null)
                    {
                        continue;
                    }

                    Log.Message($"Processing relationship for {pawn.LabelShort}: {relationship.relationship} with {relationship.pawnName}.");

                    int savedPawnId = relationship.pawnID;
                    Name savedPawnName = relationship.pawnName;
                    Gender savedPawnGender = relationship.pawnGender;
                    Pawn pawn2 = FindVerifiedCandidate(
                        alivePawnsById[savedPawnId], relationship);

                    if (pawn2 == null)
                    {
                        pawn2 = FindVerifiedCandidate(
                            Find.WorldPawns.AllPawnsAliveOrDead
                                .Where(p => p != null && p.thingIDNumber == savedPawnId),
                            relationship);
                    }

                    if (pawn2 == null)
                    {
                        pawn2 = FindMappedMissingRecord(
                            missingPawns, savedPawnId, savedPawnName, savedPawnGender)
                            ?? FindExistingMissingRecord(relationship);

                        if (pawn2 == null)
                        {
                            Log.Warning($"Could not find pawn {relationship.pawnName} ({relationship.pawnID}). Generating a 'Missing' record.");
                            pawn2 = GenerateMissingRelationshipRecord(savedPawnId, savedPawnName, savedPawnGender);
                        }

                        missingPawns.Add(new MissingRelationshipMapping(
                            savedPawnId, savedPawnName, savedPawnGender, pawn2));

                        // A generated placeholder receives a fresh ID when the
                        // saved ID is occupied. Persist that remap in the
                        // snapshot so the next rebuild resolves the same pawn.
                        StargatePawnIdentity.PersistResolvedId(relationship, pawn2.thingIDNumber);
                    }
                    else if (pawn2.Name != null && !pawn2.Name.Equals(relationship.pawnName))
                    {
                        // A real pawn may have changed surname since the snapshot
                        // was recorded. Keep the snapshot current after identity
                        // was verified by ID, gender, and first/nick names.
                        relationship.pawnName = pawn2.Name;
                    }

                    PawnRelationDef pawnRelationDef = DefDatabase<PawnRelationDef>.GetNamedSilentFail(relationship.relationship);

                    if (pawnRelationDef == null)
                    {
                        Log.Error($"Could not find PawnRelationDef named '{relationship.relationship}'. Skipping.");
                        continue;
                    }

                    // Child, Stepchild, etc. are implied relations. Vanilla generates
                    // them automatically from the Parent/Spouse side, and refuses to
                    // add them as direct relations.
                    if (pawnRelationDef.implied)
                    {
                        Log.Warning($"Skipping implied relation '{pawnRelationDef.defName}' for {pawn.LabelShort}; it is generated automatically.");
                        continue;
                    }

                    if (StargateRelationshipSnapshot.HasConflictingLiveRelation(
                        pawn, pawn2, pawnRelationDef.defName))
                    {
                        // The counterpart may still have an old snapshot even
                        // after the first pawn's snapshot has been repaired.
                        gateTravelImplant.relationships.Remove(relationship);
                        continue;
                    }

                    // Match BOTH the relation def and the other pawn. One pawn can
                    // legitimately have several relations with the same def, such as
                    // a father and a mother (both stored as "Parent"). Matching on
                    // def alone treated the second parent as stale and deleted the
                    // first one, making a mother appear as a stepmother.
                    DirectPawnRelation existingRelation = pawn.relations.DirectRelations
                        .FirstOrDefault(rel => rel.def == pawnRelationDef && rel.otherPawn == pawn2);

                    if (existingRelation != null)
                    {
                        Log.Message($"Correct relationship between {pawn.LabelShort} and {pawn2.LabelShort} already exists. Skipping.");
                        continue;
                    }

                    // Replace a placeholder for the same pawn, but never remove a
                    // different pawn that happens to share this relation def.
                    DirectPawnRelation stalePlaceholder = pawn.relations.DirectRelations
                        .FirstOrDefault(rel =>
                            rel.def == pawnRelationDef &&
                            rel.otherPawn != null &&
                            rel.otherPawn != pawn2 &&
                            rel.otherPawn.thingIDNumber == pawn2.thingIDNumber);

                    if (stalePlaceholder != null)
                    {
                        Log.Warning($"Replacing stale relationship ({pawnRelationDef.defName}) for {pawn.LabelShort} with real pawn {pawn2.LabelShort}.");
                        pawn.relations.RemoveDirectRelation(stalePlaceholder);
                    }

                    Log.Message($"Adding direct relation {pawnRelationDef.defName} between {pawn.LabelShort} and {pawn2.LabelShort}.");
                    addedRelationship |= StargatePawnRelationRepair.Ensure(pawn, pawn2, pawnRelationDef);
                }

                // Clear thoughts and memories once, after all relations are restored,
                // so mood recalculates against the complete relationship set. World
                // pawns have no active mind to clear.
                if (addedRelationship && pawn.Spawned)
                {
                    pawn.ClearMind(true);
                }
            }
        }

        private static Pawn FindVerifiedCandidate(IEnumerable<Pawn> candidates, StargateRelation relationship)
        {
            // Prefer an exact record when both an old record and a renamed
            // record happen to share the saved numeric ID.
            return candidates.FirstOrDefault(candidate =>
                       candidate != null
                       && relationship.pawnGender != Gender.None
                       && candidate.gender == relationship.pawnGender
                       && candidate.Name != null
                       && candidate.Name.Equals(relationship.pawnName))
                ?? candidates.FirstOrDefault(candidate => SnapshotMatches(candidate, relationship));
        }

        private static bool SnapshotMatches(Pawn candidate, StargateRelation relationship)
        {
            return StargatePawnIdentity.Matches(candidate, relationship);
        }

        private sealed class MissingRelationshipMapping
        {
            internal readonly int SavedId;
            internal readonly Name SavedName;
            internal readonly Gender SavedGender;
            internal readonly Pawn Pawn;

            internal MissingRelationshipMapping(int savedId, Name savedName, Gender savedGender, Pawn pawn)
            {
                SavedId = savedId;
                SavedName = savedName;
                SavedGender = savedGender;
                Pawn = pawn;
            }
        }

        private static Pawn FindMappedMissingRecord(
            IEnumerable<MissingRelationshipMapping> mappings,
            int savedId,
            Name savedName,
            Gender savedGender)
        {
            return mappings.FirstOrDefault(mapping =>
                mapping.SavedId == savedId
                && mapping.SavedGender == savedGender
                && StargatePawnIdentity.NamesMatch(mapping.SavedName, savedName))?.Pawn;
        }

        private static Pawn FindExistingMissingRecord(StargateRelation relationship)
        {
            // Anchor reuse on each snapshot's saved ID. Two multiverse copies can
            // share a name, gender and kind, so a name-only lookup would return
            // the same dead placeholder for both records and collapse distinct
            // relationship targets into a single pawn during rebuild. ID plus the
            // SnapshotMatches identity check mirrors how ClearExistingWorldPawn
            // distinguishes a genuine returning traveler from an unrelated pawn
            // that merely reused a numeric ID.
            return Find.WorldPawns.AllPawnsDead.FirstOrDefault(p =>
                p != null
                && p.thingIDNumber == relationship.pawnID
                && p.Faction == null
                && p.kindDef == PawnKindDefOf.Colonist
                && p.relations?.everSeenByPlayer == true
                && SnapshotMatches(p, relationship));
        }

        private static bool IsThingIdInUse(int thingID)
        {
            if (PawnsFinder.All_AliveOrDead.Any(p => p != null && p.thingIDNumber == thingID)
                || Find.WorldPawns.AllPawnsAliveOrDead.Any(p => p != null && p.thingIDNumber == thingID))
            {
                return true;
            }

            foreach (Map map in Find.Maps)
            {
                if (map?.listerThings?.AllThings?.Any(t => t != null && t.thingIDNumber == thingID) == true)
                {
                    return true;
                }
            }

            return false;
        }

        public static Pawn GenerateMissingRelationshipRecord(int thingID, Name pawnName, Gender pawnGender)
        {
            NameTriple fullName = null;
            Log.Warning("1");
            if (pawnName is NameTriple)
            {
                fullName = (NameTriple) pawnName;
            }

            Log.Warning("2");

            // Create a pawn generation request.
            // Here we use PawnKindDefOf.Colonist as a placeholder.
            // You may wish to use another kind that fits your mod better.
            PawnGenerationRequest request = new PawnGenerationRequest(
                kind: PawnKindDefOf.Colonist,
                faction: null, // No faction: it’s not really “alive” in this game.
                context: PawnGenerationContext.NonPlayer,
                fixedLastName: fullName?.Last,
                fixedGender: pawnGender,
                // This is a synthetic missing record, so never generate
                // unrelated family links while constructing it.
                canGeneratePawnRelations: false,
                forceGenerateNewPawn: true
            );

            Log.Warning("3");
            Pawn missingPawn = PawnGenerator.GeneratePawn(request);
            Log.Warning("4");
            missingPawn.relations.everSeenByPlayer = true;

            // Set the pawn's name to what we want.
            missingPawn.Name = pawnName;

            // Reuse the saved ID only when it is genuinely free. If another pawn
            // or thing owns it, keep the generated ID so the placeholder does not
            // recreate the duplicate-ID collision this pass just repaired.
            if (!IsThingIdInUse(thingID))
            {
                missingPawn.thingIDNumber = thingID;
            }

            // Ensure the pawn is not spawned anywhere.
            if (missingPawn.Spawned)
            {
                Log.Warning("5");
                missingPawn.DeSpawn();
            }
            Log.Warning("6");

            // Now destroy the pawn so that she/he is marked as "Missing" and can never respawn.
            missingPawn.Destroy();
            Log.Warning("7");

            return missingPawn;
        }

        public static GateTravelerImplant AttachGateTravelerImplant(Pawn pawn)
        {
            HediffDef gateTravelerImplant = HediffDef.Named("GateTravelerImplant");

            // Find any existing implant hediff
            Hediff existingImplant = pawn.health.hediffSet.hediffs
                .FirstOrDefault(h => h.def == gateTravelerImplant);

            GateTravelerImplant implant = existingImplant as GateTravelerImplant;
            if (implant == null)
            {
                BodyPartRecord brain = pawn.RaceProps.body.AllParts.Find(bpr => bpr.def.defName == "Brain");

                implant = pawn.health.AddHediff(gateTravelerImplant, brain) as GateTravelerImplant;
            }

            implant?.RecordStargateBufferEntry();
            return implant;
        }

        /// A cross-world buffer can reuse an ID that belongs to a completely
        /// different dead pawn here. Only treat the dead record as the returning
        /// traveler when the identity actually matches; otherwise leave it alone
        /// and let the collision remapper give the newcomer a fresh ID.
        public static bool IsSamePawnRecord(Pawn incoming, Pawn existing)
        {
            if (incoming == null || existing == null || incoming.def != existing.def
                || incoming.gender != existing.gender)
            {
                return false;
            }

            Name incomingName = incoming.Name;
            Name existingName = existing.Name;

            if (incomingName == null || existingName == null)
            {
                return incomingName == null && existingName == null;
            }

            return incomingName.Equals(existingName);
        }

        private static GateTravelerImplant GetGateTravelerImplant(Pawn pawn)
        {
            if (pawn?.health?.hediffSet?.hediffs == null)
            {
                return null;
            }

            return pawn.health.hediffSet.hediffs.OfType<GateTravelerImplant>().FirstOrDefault();
        }

        private static bool BackstoriesMatch(Pawn first, Pawn second)
        {
            if (first?.story == null || second?.story == null)
            {
                return first?.story == second?.story;
            }

#if RIMWORLD12 || RIMWORLD13
            return first.story.childhood == second.story.childhood
                && first.story.adulthood == second.story.adulthood;
#else
            return first.story.Childhood == second.story.Childhood
                && first.story.Adulthood == second.story.Adulthood;
#endif
        }

        /// A dead world-pawn record can also be Destroyed: older builds removed
        /// a ghost by destroying it, which leaves it in WorldPawns.AllPawnsDead
        /// but without the Dead health state. Treat both states as a record of
        /// a pawn that is no longer alive.
        private static bool IsDeadWorldPawnRecord(Pawn pawn)
        {
            return pawn != null && (pawn.Dead || pawn.Destroyed);
        }

        /// A ghost is a dead world-pawn record for a pawn that is currently
        /// alive. Only records that carry the GateTravelerImplant marker are
        /// considered, so a genuinely dead colonist with the same name is kept.
        private static bool IsGhostRecordFor(Pawn live, Pawn dead)
        {
            if (live == null || dead == null || live == dead
                || live.Dead || live.Destroyed || !IsDeadWorldPawnRecord(dead))
            {
                return false;
            }

            if (!IsSamePawnRecord(live, dead))
            {
                return false;
            }

            if (live.Faction != dead.Faction || live.kindDef != dead.kindDef)
            {
                return false;
            }

            if (!BackstoriesMatch(live, dead))
            {
                return false;
            }

            return GetGateTravelerImplant(dead) != null;
        }

        private static Pawn FindUniqueGhostWorldPawn(Pawn pawn)
        {
            Pawn found = null;
            int matchCount = 0;

            foreach (Pawn dead in Find.WorldPawns.AllPawnsDead)
            {
                if (!IsGhostRecordFor(pawn, dead)
                    || Find.WorldPawns.ForcefullyKeptPawns.Contains(dead))
                {
                    continue;
                }

                found = dead;
                matchCount++;

                if (matchCount > 1)
                {
                    return null;
                }
            }

            return found;
        }

        private static void MergeGhostRelationships(Pawn live, Pawn ghost)
        {
            GateTravelerImplant ghostImplant = GetGateTravelerImplant(ghost);
            GateTravelerImplant liveImplant = GetGateTravelerImplant(live);

            if (ghostImplant?.relationships != null && liveImplant != null)
            {
                liveImplant.relationships = StargateRelationshipSnapshot.Merge(
                    liveImplant.relationships,
                    ghostImplant.relationships);
            }

            // Keep blood relations even when the live pawn has no implant (or
            // its snapshot was damaged). Child/Sibling are implied relations and
            // are regenerated from the Parent side, so they are intentionally
            // not copied directly.
            foreach (DirectPawnRelation relation in ghost.relations.DirectRelations.ToList())
            {
                if (relation?.def == null || relation.otherPawn == null)
                {
                    continue;
                }

                if (relation.def.implied || !relation.def.familyByBloodRelation)
                {
                    continue;
                }

                if (relation.otherPawn == live)
                {
                    continue;
                }

                if (live.relations.DirectRelations.Any(existing =>
                    existing.def == relation.def && existing.otherPawn == relation.otherPawn))
                {
                    continue;
                }

                live.relations.AddDirectRelation(relation.def, relation.otherPawn);
            }
        }

        private static void ClearGhostRelations(Pawn ghost)
        {
            if (ghost?.relations?.DirectRelations == null)
            {
                return;
            }

            // Removing the ghost's outgoing relations also drops it from the
            // counterpart's pawnsWithDirectRelationsWithMe set, which the social
            // tab reads. Removing the world-pawn record alone leaves that set
            // populated until the next save/load, so the ghost would keep
            // showing as Missing for the rest of the session.
            foreach (DirectPawnRelation relation in ghost.relations.DirectRelations.ToList())
            {
                if (relation?.def == null || relation.def.implied)
                {
                    continue;
                }

                ghost.relations.RemoveDirectRelation(relation);
            }
        }

        private static void RetargetRelationsToLive(Pawn ghost, Pawn live)
        {
            // A living or dead pawn may still point at the ghost. Repoint those
            // relations at the live counterpart so removing the ghost does not
            // leave dangling Pawn references in any relationship tracker.
            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead)
            {
                if (pawn == null || pawn == ghost || pawn == live || pawn.relations?.DirectRelations == null)
                {
                    continue;
                }

                foreach (DirectPawnRelation relation in pawn.relations.DirectRelations.ToList())
                {
                    if (relation?.otherPawn != ghost || relation.def == null)
                    {
                        continue;
                    }

                    pawn.relations.RemoveDirectRelation(relation);

                    if (!pawn.relations.DirectRelations.Any(existing =>
                        existing.def == relation.def && existing.otherPawn == live))
                    {
                        pawn.relations.AddDirectRelation(relation.def, live);
                    }
                }
            }
        }

        /// Removes dead world-pawn records that duplicate a living pawn. The
        /// ghost's implant snapshot and blood relations are merged into the
        /// live pawn before the record is deleted.
        public static int RemoveGhostWorldPawns()
        {
            List<Pawn> livePawns = GetAllAlivePawns().ToList();
            var ghosts = new List<KeyValuePair<Pawn, Pawn>>();

            foreach (Pawn dead in Find.WorldPawns.AllPawnsDead.ToList())
            {
                if (!IsDeadWorldPawnRecord(dead)
                    || Find.WorldPawns.ForcefullyKeptPawns.Contains(dead))
                {
                    continue;
                }

                Pawn liveMatch = null;
                int matchCount = 0;

                foreach (Pawn live in livePawns)
                {
                    if (!IsGhostRecordFor(live, dead))
                    {
                        continue;
                    }

                    liveMatch = live;
                    matchCount++;
                }

                if (matchCount == 1)
                {
                    ghosts.Add(new KeyValuePair<Pawn, Pawn>(dead, liveMatch));
                }
                else if (matchCount > 1)
                {
                    Log.Warning(
                        $"[Stargate] Ghost cleanup skipped {dead.LabelShortCap} "
                        + $"({dead.thingIDNumber}): {matchCount} living identity matches.");
                }
            }

            foreach (KeyValuePair<Pawn, Pawn> pair in ghosts)
            {
                Pawn ghost = pair.Key;
                Pawn live = pair.Value;

                MergeGhostRelationships(live, ghost);
                RetargetRelationsToLive(ghost, live);
                ClearGhostRelations(ghost);

                Log.Message(
                    $"[Stargate] Removing ghost world pawn {ghost.LabelShortCap} "
                    + $"({ghost.thingIDNumber}); live record is {live.LabelShortCap} "
                    + $"({live.thingIDNumber}).");

                Find.WorldPawns.RemovePawn(ghost);
            }

            return ghosts.Count;
        }

        /// Destroyed pawns that are still in WorldPawns.AllPawnsDead and have no
        /// Dead health state are reported as "Missing" in the social tab,
        /// because vanilla checks Dead first and Destroyed second.
        ///
        /// A destroyed world pawn is not automatically a corpse, though. Stargate
        /// transit despawns and destroys a traveller without ever running death
        /// finalization, so every off-world Gate Traveler sits in this list while
        /// still being alive. Marking those dead made the social tab report every
        /// traveller as dead to their family instead of Missing.
        ///
        /// Only records that carry the GateTravelerImplant marker are therefore
        /// left alone here. The implant is written exactly when a pawn enters the
        /// gate buffer, so it means "this record is a traveller who may come
        /// back", not "this pawn died". Genuine deaths of ordinary colonists are
        /// still repaired as before.
        public static int MarkDestroyedWorldPawnsDead()
        {
            int repaired = 0;

            foreach (Pawn pawn in Find.WorldPawns.AllPawnsDead.ToList())
            {
                if (pawn == null || pawn.Dead || !pawn.Destroyed || pawn.health == null)
                {
                    continue;
                }

                // Generated missing-relation placeholders have no faction and
                // exist solely to be reported as Missing.
                if (pawn.Faction == null)
                {
                    continue;
                }

                // Off-world Gate Travelers must keep reporting as Missing until
                // they either return through the gate or are confirmed dead by
                // the game itself.
                if (IsOffWorldGateTraveler(pawn))
                {
                    continue;
                }

                pawn.health.SetDead();
                repaired++;

                Log.Warning(
                    $"[Stargate] Marked destroyed world pawn {pawn.LabelShortCap} "
                    + $"({pawn.thingIDNumber}) dead so it no longer shows as Missing.");
            }

            return repaired;
        }

        /// A destroyed world pawn that still carries the GateTravelerImplant is a
        /// traveller who left through the gate rather than a colonist who died.
        /// The game keeps the implant on the record precisely so the relationships
        /// can be rebuilt if the pawn returns.
        private static bool IsOffWorldGateTraveler(Pawn pawn)
        {
            return GetGateTravelerImplant(pawn) != null;
        }

        public static bool ClearExistingWorldPawn(Pawn pawn)
        {
            if (pawn == null)
            {
                return false;
            }

            // First handle the common case where the returning traveler still
            // owns the same thingID as the dead record.
            Pawn pawnToRemove = Find.WorldPawns.AllPawnsDead.FirstOrDefault(p =>
                p != null
                && p.thingIDNumber == pawn.thingIDNumber
                && IsSamePawnRecord(pawn, p));

            // A multiverse copy can arrive with a different thingID than the
            // dead record it replaces. Fall back to identity matching so the
            // old ghost is removed instead of surviving beside the live pawn.
            if (pawnToRemove == null)
            {
                pawnToRemove = FindUniqueGhostWorldPawn(pawn);
            }

            if (pawnToRemove == null)
            {
                return false;
            }

            MergeGhostRelationships(pawn, pawnToRemove);
            RetargetRelationsToLive(pawnToRemove, pawn);

            Log.Warning(
                $"[Stargate] Removing dead world pawn record {pawnToRemove.LabelShortCap} "
                + $"({pawnToRemove.thingIDNumber}) for live pawn {pawn.LabelShortCap} "
                + $"({pawn.thingIDNumber}).");
            Messages.Message($"Removed dead world pawn: {pawn.Name?.ToStringFull ?? pawn.LabelShort}", MessageTypeDefOf.NeutralEvent);

            // pawnToRemove.Discard();
            Find.WorldPawns.RemovePawn(pawnToRemove);
            return true;
        }
    }
}
