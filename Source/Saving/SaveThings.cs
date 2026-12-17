using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using BetterRimworlds.Stargate.Services;
using Verse;

namespace BetterRimworlds.Stargate.Saving
{
    class SaveThings
    {
        public static void save(List<Thing> thingsToSave, string fileLocation)
        {
            Log.Message("Saving to: " + fileLocation);
            Scribe.saver.InitSaving(fileLocation, "Stargate");

            //Log.Message("Starting Save");
            //Save Pawn

            var sortedThingsToSave = new List<Thing>();

            foreach (var item in thingsToSave)
            {
                if (item is Pawn pawn)
                {
                    //pawn.Discard();
                    sortedThingsToSave.Insert(0, pawn);
                }
                else
                {
                    sortedThingsToSave.Add(item);
                }
            }

            int currentTimelineTicks = Current.Game.tickManager.TicksAbs;
            Scribe_Values.Look<int>(ref currentTimelineTicks, "originalTimelineTicks");
            // Log.Error(relationshipsList.ToString());
            Scribe_Collections.Look<Thing>(ref sortedThingsToSave, "things", LookMode.Deep, (object)null);
            var deadPawns = StargateDeadPawnArchive.Collect(thingsToSave);
            if (Scribe.EnterNode("relationships"))
            {
                Scribe_Collections.Look(ref deadPawns, "deadPawns", LookMode.Deep);
                Scribe.ExitNode();
            }

            //Scribe.ExitNode();

            //Scribe.ExitNode();

            /*
            for (int i = 0; i < thingsToSave.Count; i++)
            {
                Scribe_Deep.LookDeep<Thing>(ref thingsToSave[i], thingsToSave[i].ThingID);
            }*/

            Scribe.saver.FinalizeSaving();
            Scribe.mode = LoadSaveMode.Inactive;
            //Log.Message("End Save");

            // Edit the XML to tweak things that the Rimworld devs won't let us change via C#.
            XmlDocument doc = new XmlDocument();
            doc.Load(fileLocation);
            XmlNode root = doc.DocumentElement;
            if (root == null)
            {
                Log.Error("Root node is null in SaveThings.save");
                return;
            }

            XmlNodeList xpResetTimestampNodes = root.SelectNodes("//lastXpSinceMidnightResetTimestamp");
            if (xpResetTimestampNodes != null)
            {
                foreach (XmlNode xpResetTimestampNode in xpResetTimestampNodes)
                {
                    xpResetTimestampNode.InnerText = "-1";
                }
            }

            doc.Save(fileLocation);
        }

        /**
         * @return int The absolute ticks from when the team was first dematerialized.
         */
        public static Tuple<int> load(ref List<Thing> thingsToLoad, string fileLocation)
        {
            return load(ref thingsToLoad, fileLocation, out _);
        }

        /**
         * @return int The absolute ticks from when the team was first dematerialized.
         */
        public static Tuple<int> load(
            ref List<Thing> thingsToLoad,
            string fileLocation,
            out Dictionary<string, string> capturedBiocodes)
        {
            int originalTimelineTicks = 0;
            var deadPawns = new List<Pawn>();
            capturedBiocodes = new Dictionary<string, string>(StringComparer.Ordinal);
            // Mid-colony deep load runs while ProgramState is Playing. On RimWorld 1.4+
            // (Biotech life stages, still present in 1.6), PostLoadInit clears the age
            // cache and RecalculateLifeStageIndex then fires Notify_LifeStageStarted with
            // a null previous stage. LifeStageWorker_HumanlikeAdult only skips its live
            // transition logic when state is not Playing; under Playing it can NRE or
            // rewrite body type/backstory as if the pawn just aged up. MapInitializing
            // matches normal map load and is safe on 1.2 as well (enum has always existed;
            // 1.2 has no humanlike life-stage workers, so this is a no-op there).
            ProgramState previousProgramState = Current.ProgramState;
            try
            {
                Current.ProgramState = ProgramState.MapInitializing;

                Log.Message("ScribeINIT, loading from:" + fileLocation);
                Scribe.loader.InitLoading(fileLocation);
                // Capture biocoded item -> codedPawn loadIDs before FinalizeLoading()
                // resolves (and nulls) references to owner pawns outside this batch.
                capturedBiocodes = StargateBiocodeService.CaptureXmlBiocodes(Scribe.loader.curXmlParent);
                // Do not even instantiate an archived copy when its exact ThingID
                // already exists here (including dead/destroyed world records).
                // Mutate only the loader's in-memory XML, never the buffer file.
                var existingIds = StargateDeadPawnArchive.ExistingIdentities();
                var archiveNode = Scribe.loader.curXmlParent.SelectSingleNode("relationships/deadPawns");
                if (archiveNode != null)
                    foreach (XmlNode node in archiveNode.ChildNodes.Cast<XmlNode>().ToList())
                        if (node is XmlElement && !existingIds.Add(node.SelectSingleNode("id")?.InnerText))
                            archiveNode.RemoveChild(node);

                Log.Message("DeepProfiler.Start()");
                DeepProfiler.Start("Load non-compressed things");

                Scribe_Values.Look<int>(ref originalTimelineTicks, "originalTimelineTicks");

                Log.Message("Scribe_Collections.LookList");
                Scribe_Collections.Look<Thing>(ref thingsToLoad, "things", LookMode.Deep);
                if (Scribe.EnterNode("relationships"))
                {
                    Scribe_Collections.Look(ref deadPawns, "deadPawns", LookMode.Deep);
                    Scribe.ExitNode();
                }

                DeepProfiler.End();

                // CRITICAL: use the loader's own crossRefs + post-load initer.
                // Creating empty CrossRefHandler/PostLoadIniter instances (the old path)
                // skipped GateTravelerImplant research rebuild and other PostLoadInit work,
                // so carried research never reappeared after wormhole arrival.
                Log.Message("FinalizeLoading (cross-refs + post-load inits)");
                Scribe.loader.FinalizeLoading();
            }
            finally
            {
                Current.ProgramState = previousProgramState;
            }

            // Origin-world hediff/gene loadIDs and archived dead-pawn item ThingIDs
            // must not enter the destination world's UniqueIDsManager space. Inbound
            // non-pawn ThingIDs are renumbered in StargateBuffer.receiveIncomingStream()
            // after inbound biocodes are restored against their pre-remapping XML IDs.
            StargateLoadIdRemapper.RemapImportedThingLoadIds(thingsToLoad);
            List<Thing> deadPawnThings = deadPawns?.Cast<Thing>().ToList();
            StargateLoadIdRemapper.RemapImportedThingLoadIds(deadPawnThings);
            StargateLoadIdRemapper.RemapImportedNonPawnThingIds(
                deadPawnThings,
                extraOccupiedRoots: thingsToLoad
            );
            StargateDeadPawnArchive.Register(deadPawns);

            return new Tuple<int>(originalTimelineTicks);
        }
    }
}
