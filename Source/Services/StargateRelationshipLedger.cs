using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using System.Text;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Record-keeping export of every relationship currently held by the
    /// player's colonists. It is written to Stargate/relationships.json and is
    /// never read back by gameplay logic.
    ///
    /// Only humanlike colonists are included (no animals, no prisoners/slaves,
    /// no non-player pawns).
    public static class StargateRelationshipLedger
    {
        [Serializable]
        public class LedgerRelation
        {
            public int otherId;
            public string otherName;
            public string def;
            public int startTicks;
        }

        [Serializable]
        public class LedgerPawn
        {
            public int id;
            public string name;
            public string faction;
            public List<LedgerRelation> relations = new List<LedgerRelation>();
        }

        [Serializable]
        public class LedgerFile
        {
            public int schema = 1;
            public int savedAtTick;
            public List<LedgerPawn> pawns = new List<LedgerPawn>();
        }

        private static bool dirty = true;

        internal static string FilePath =>
            Path.Combine(GenFilePaths.SaveDataFolderPath, "Stargate", "relationships.json");

        internal static void MarkDirty()
        {
            dirty = true;
        }

        internal static void FlushIfDirty()
        {
            if (!dirty || Current.ProgramState != ProgramState.Playing)
            {
                return;
            }

            dirty = false;

            try
            {
                Write();
            }
            catch (Exception exception)
            {
                dirty = true;
                Log.Warning("[Stargate] Could not write relationship ledger: " + exception);
            }
        }

        internal static void FlushNow()
        {
            dirty = false;
            try
            {
                if (Current.ProgramState == ProgramState.Playing)
                {
                    Write();
                }
            }
            catch (Exception exception)
            {
                Log.Warning("[Stargate] Could not write relationship ledger: " + exception);
            }
        }

        internal static LedgerFile Build()
        {
            var file = new LedgerFile
            {
                savedAtTick = Find.TickManager?.TicksGame ?? 0
            };

            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead
                .Concat(StargateOffworldTravelers.All)
                .Where(IsTracked)
                .GroupBy(pawn => pawn.thingIDNumber)
                .Select(group => group.First())
                .OrderBy(pawn => pawn.thingIDNumber))
            {
                var row = new LedgerPawn
                {
                    id = pawn.thingIDNumber,
                    name = pawn.Name?.ToStringFull ?? pawn.LabelShortCap,
                    faction = pawn.Faction?.GetUniqueLoadID() ?? "null"
                };

                if (pawn.relations?.DirectRelations != null)
                {
                    foreach (DirectPawnRelation relation in pawn.relations.DirectRelations
                        .Where(rel => rel?.def != null && rel.otherPawn != null)
                        .OrderBy(rel => rel.otherPawn.thingIDNumber)
                        .ThenBy(rel => rel.def.defName))
                    {
                        row.relations.Add(new LedgerRelation
                        {
                            otherId = relation.otherPawn.thingIDNumber,
                            otherName = relation.otherPawn.Name?.ToStringFull
                                ?? relation.otherPawn.LabelShortCap,
                            def = relation.def.defName,
                            startTicks = relation.startTicks
                        });
                    }
                }

                file.pawns.Add(row);
            }

            return file;
        }

        private static bool IsTracked(Pawn pawn)
        {
            try
            {
                return pawn != null
                    && !pawn.Destroyed
                    && pawn.RaceProps?.Humanlike == true
                    && pawn.IsColonist;
            }
            catch
            {
                return false;
            }
        }

        private static string ToJson(LedgerFile file)
        {
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"schema\": ").Append(file.schema).Append(",\n");
            builder.Append("  \"savedAtTick\": ").Append(file.savedAtTick).Append(",\n");
            builder.Append("  \"pawns\": [");

            for (int i = 0; i < file.pawns.Count; i++)
            {
                LedgerPawn pawn = file.pawns[i];
                builder.Append(i == 0 ? "\n" : ",\n");
                builder.Append("    {\"id\": ").Append(pawn.id)
                    .Append(", \"name\": ").Append(Quote(pawn.name))
                    .Append(", \"faction\": ").Append(Quote(pawn.faction))
                    .Append(", \"relations\": [");

                for (int j = 0; j < pawn.relations.Count; j++)
                {
                    LedgerRelation relation = pawn.relations[j];
                    builder.Append(j == 0 ? "\n" : ",\n");
                    builder.Append("      {\"otherId\": ").Append(relation.otherId)
                        .Append(", \"otherName\": ").Append(Quote(relation.otherName))
                        .Append(", \"def\": ").Append(Quote(relation.def))
                        .Append(", \"startTicks\": ").Append(relation.startTicks)
                        .Append("}");
                }

                builder.Append(pawn.relations.Count > 0 ? "\n    ]}" : "]}");
            }

            builder.Append(file.pawns.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
            return builder.ToString();
        }

        private static string Quote(string value)
        {
            if (value == null)
            {
                return "null";
            }

            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');

            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            builder.Append(c);
                        }
                        break;
                }
            }

            builder.Append('"');
            return builder.ToString();
        }

        private static void Write()
        {
            LedgerFile file = Build();
            string path = FilePath;
            string directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temp = path + ".tmp";
            File.WriteAllText(temp, ToJson(file));

            if (File.Exists(path))
            {
                File.Replace(temp, path, null);
            }
            else
            {
                File.Move(temp, path);
            }
        }
    }

    /// Flushes the ledger once per frame after any relationship mutation.
    public class StargateRelationshipLedgerComponent : GameComponent
    {
        public StargateRelationshipLedgerComponent(Game game)
        {
        }

        public override void ExposeData()
        {
            base.ExposeData();

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                StargateRelationshipLedger.FlushNow();
            }
            else if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                StargateRelationshipLedger.MarkDirty();
            }
        }

        public override void LoadedGame()
        {
            base.LoadedGame();
            StargateRelationshipLedger.MarkDirty();
        }

        public override void GameComponentUpdate()
        {
            StargateRelationshipLedger.FlushIfDirty();
        }
    }

    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.AddDirectRelation))]
    public static class StargateLedgerAddRelationPatch
    {
        public static void Postfix()
        {
            StargateRelationshipLedger.MarkDirty();
        }
    }

    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.TryRemoveDirectRelation))]
    public static class StargateLedgerRemoveRelationPatch
    {
        public static void Postfix()
        {
            StargateRelationshipLedger.MarkDirty();
        }
    }

    [HarmonyPatch(typeof(Pawn_RelationsTracker), nameof(Pawn_RelationsTracker.ExposeData))]
    public static class StargateLedgerLoadPatch
    {
        public static void Postfix()
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                StargateRelationshipLedger.MarkDirty();
            }
        }
    }
}
