using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    internal static class StargatePawnRelationRepair
    {
        private static readonly FieldInfo BackReferencesField =
            typeof(Pawn_RelationsTracker).GetField(
                "pawnsWithDirectRelationsWithMe",
                BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo GainedOrLostMethod =
            typeof(Pawn_RelationsTracker).GetMethod(
                "GainedOrLostDirectRelation",
                BindingFlags.Instance | BindingFlags.NonPublic);

        /// Restores only the missing half when vanilla already has the
        /// counterpart's reflexive relation. Calling AddDirectRelation here
        /// would append a second reverse relation.
        internal static bool Ensure(Pawn pawn, Pawn otherPawn, PawnRelationDef def)
        {
            if (pawn?.relations == null || otherPawn?.relations == null || def == null)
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
                Log.Warning("[Stargate] Could not refresh a relation tracker after restoring an asymmetric relation: " + exception);
            }
        }

    }
}
