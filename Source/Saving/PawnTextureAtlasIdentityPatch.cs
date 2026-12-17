#if !RIMWORLD12
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Verse;

namespace BetterRimworlds.Stargate.Saving
{
    /// PawnTextureAtlas keys its frame assignments by Pawn, and Pawn's default
    /// hash comes from thingIDNumber. Stargate gives inbound pawns a new ID
    /// when it collides with a pawn already in this world. Changing the ID
    /// moves the pawn to a different hash bucket while the dictionary entry
    /// stays in the old one, so vanilla GC throws:
    ///
    ///   KeyNotFoundException: The given key 'Danny' was not present in the dictionary.
    ///   at Verse.PawnTextureAtlas.GC()
    ///
    /// Rebuild the assignments with reference identity before each GC. That is
    /// also correct when two distinct pawns share an ID, because the atlas is
    /// about a specific pawn object, not its numeric ID.
    [HarmonyPatch(typeof(PawnTextureAtlas), nameof(PawnTextureAtlas.GC))]
    public static class StargatePawnTextureAtlasIdentityPatch
    {
        private static readonly FieldInfo FrameAssignmentsField =
            AccessTools.Field(typeof(PawnTextureAtlas), "frameAssignments");

        // GC runs every update, so repair each atlas only once. Reference
        // identity stays correct when a pawn's numeric ID changes later.
        private static readonly ConditionalWeakTable<PawnTextureAtlas, object> RepairedAtlases =
            new ConditionalWeakTable<PawnTextureAtlas, object>();

        public static void Prefix(PawnTextureAtlas __instance)
        {
            if (RepairedAtlases.TryGetValue(__instance, out _))
            {
                return;
            }

            if (!(FrameAssignmentsField?.GetValue(__instance)
                is Dictionary<Pawn, PawnTextureAtlasFrameSet> assignments))
            {
                return;
            }

            var rebuilt = new Dictionary<Pawn, PawnTextureAtlasFrameSet>(
                assignments.Count, PawnReferenceComparer.Instance);

            foreach (KeyValuePair<Pawn, PawnTextureAtlasFrameSet> pair in assignments)
            {
                rebuilt[pair.Key] = pair.Value;
            }

            FrameAssignmentsField.SetValue(__instance, rebuilt);
            RepairedAtlases.Add(__instance, new object());
        }

        private sealed class PawnReferenceComparer : IEqualityComparer<Pawn>
        {
            public static readonly PawnReferenceComparer Instance = new PawnReferenceComparer();

            public bool Equals(Pawn x, Pawn y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(Pawn obj)
            {
                return RuntimeHelpers.GetHashCode(obj);
            }
        }
    }
}
#endif
