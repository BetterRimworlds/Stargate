// ==== Source/StargateBuffer.cs ====

using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate
{
    public class StargateBuffer : ThingOwner<Thing>, IList<Thing>
    {
        public const int BaseMaxStacks = 5000;
        public const float FreeMassAllowanceKg = 1_000f;

        protected String StargateBufferFilePath;
        protected int numberOfPawns = 0;

        private float storedMass = 0.0f;

        Thing IList<Thing>.this[int index]
        {
            get => this.GetAt(index);
            set => throw new InvalidOperationException("ThingOwner doesn't allow setting individual elements.");
        }

        private IntVec3 Position;

        public StargateBuffer(IThingHolder owner, bool oneStackOnly, LookMode contentsLookMode = LookMode.Deep) :
            base(owner, oneStackOnly, contentsLookMode)
        {
            this.maxStacks = BaseMaxStacks;
            this.contentsLookMode = LookMode.Deep;
            this.EnableEventHorizonStasis();
        }

        public StargateBuffer(IThingHolder owner): base(owner)
        {
            this.maxStacks = BaseMaxStacks;
            this.contentsLookMode = LookMode.Deep;
            this.EnableEventHorizonStasis();
        }

        public void Init()
        {
            // Re-assert stasis after load: older saves may have scribed
            // dontTickContents as false (the 1.6 default).
            this.EnableEventHorizonStasis();

            this.Position = ((Building_Stargate)this.owner).Position;
            this.RecalculateStoredMass();
            Log.Warning("Total stored mass: " + this.storedMass + " kg");
        }

        /// Event-horizon matter stream: no subjective time passes for anything
        /// held in the buffer. In 1.6+, ThingOwner can refuse to tick contents.
        private void EnableEventHorizonStasis()
        {
#if RIMWORLD16 || RIMWORLD17
            this.dontTickContents = true;
#endif
        }

        public float findThingMass(Thing thing)
        {
            return thing.GetStatValue(StatDefOf.Mass) * thing.stackCount;
        }

        public static float CalculateRequiredPowerWatts(float massKg)
        {
            return massKg > FreeMassAllowanceKg ? massKg - FreeMassAllowanceKg : 0f;
        }

        public void RecalculateStoredMass()
        {
            float totalMass = 0.0f;
            int pawnCount = 0;

            foreach (var thing in this.InnerListForReading)
            {
                if (thing == null)
                {
                    continue;
                }

                totalMass += this.findThingMass(thing);
                if (thing is Pawn)
                {
                    ++pawnCount;
                }
            }

            this.storedMass = totalMass;
            this.maxStacks = BaseMaxStacks + pawnCount;
            this.SetRequiredStargatePower();
        }

        public void SetStargateFilePath(String stargateBufferFilePath)
        {
            this.StargateBufferFilePath = stargateBufferFilePath;
        }

        public bool SetRequiredStargatePower()
        {
            if (!(this.owner is Building_Stargate stargate))
            {
                return true;
            }

            float requiredWatts = CalculateRequiredPowerWatts(this.storedMass);
            return stargate.UpdateRequiredPower(requiredWatts);
        }

        public void EjectLeastMassive()
        {
            this.InnerListForReading.Sort((x, y) =>
                this.findThingMass(y).CompareTo(this.findThingMass(x)));
            var mostMassive = this.InnerListForReading.Pop();
            this.storedMass = Math.Max(0f, this.storedMass - this.findThingMass(mostMassive));
            if (mostMassive is Pawn && this.maxStacks > BaseMaxStacks)
            {
                --this.maxStacks;
            }

            Messages.Message("Due to lack of power, the Stargate lost " + mostMassive.Label + " x" + mostMassive.stackCount, MessageTypeDefOf.NegativeEvent);
            this.SetRequiredStargatePower();
        }

        public void EjectMostMassive()
        {
            // this.InnerListForReading.Sort((x, y) => x.OrderDate.CompareTo(y.OrderDate));
            // var list = new List<>()
            this.InnerListForReading.Sort((x, y) => this.findThingMass(x).CompareTo(this.findThingMass(y)));
            var mostMassive = this.InnerListForReading.Pop();
            this.RecalculateStoredMass();

            GenPlace.TryPlaceThing(mostMassive, this.Position + new IntVec3(0, 0, -2), Find.CurrentMap, ThingPlaceMode.Near);
            //stargate.StargateRecall()
            // this.TryDrop(mostMassive, this.Position + new IntVec3(0, 0, -2), Find.CurrentMap, ThingPlaceMode.Near);
            // this.TryDrop(mostMassive, this.Position + new IntVec3(0, 0, -2), this.currentMap, ThingPlaceMode.Near, out Thing unused);
            /*
              Thing thing,
              IntVec3 dropLoc,
              Map map,
              ThingPlaceMode mode,
             */
        }

        public override bool TryAdd(Thing item, bool canMergeWithExistingStacks = true)
        {
            float itemMass = this.findThingMass(item);
            bool isPawn = item is Pawn;

            // Increase the maxStacks size for every Pawn, as they don't affect the dispersion area.
            if (isPawn)
            {
                ++this.maxStacks;
            }
            else if (this.InnerListForReading.Count >= this.maxStacks)
            {
                return false;
            }

            // Clear its existing Holder (the actual Stargate).
            item.holdingOwner = null;
            if (!base.TryAdd(item, canMergeWithExistingStacks))
            {
                if (isPawn)
                {
                    --this.maxStacks;
                }

                return false;
            }

            this.storedMass += itemMass;
            Log.Message("Item Mass: " + itemMass + " kg");
            Log.Message("Total Storaged Mass: " + this.storedMass + " kg");
            this.SetRequiredStargatePower();

            foreach (Pawn pawnInBuffer in PawnsInTransit(new[] { item }))
            {
                GateTravelerImplant implant = StargatePawnService.AttachGateTravelerImplant(pawnInBuffer);

                // Snapshot BOTH sides of every relationship before the pawn is
                // serialized into the buffer.
                implant?.CaptureRelationships();
            }

            if (item.Spawned)
            {
                item.DeSpawn();
            }

            return true;
        }

        public void TransmitContents()
        {
            List<Pawn> outboundPawns = PawnsInTransit(this.InnerListForReading).ToList();
            var knownPawns = StargateRelationshipService.BuildLookup().Values
                .Concat(outboundPawns).ToList();
            List<Pawn> retained = outboundPawns
                .Where(pawn => StargateOffworldTravelers.ShouldRetain(pawn, knownPawns)).ToList();
            foreach (Pawn pawn in retained.Where(pawn => string.IsNullOrEmpty(StargateTravelIdentity.GetTravelerId(pawn))))
            {
                StargatePawnService.AttachGateTravelerImplant(pawn)?.CaptureRelationships();
            }

            StargateOffworldTravelers.Current.PublishDeparture(retained, () =>
            {
                // Validate the complete retention batch before publishing any copy.
                this.LogSerializedResearch(outboundPawns);
                SaveThings.save(this.InnerListForReading, this.StargateBufferFilePath);
            });

            // The transfer file still holds carried pawns inside their carriers.
            // Detach them only on the origin side, so each can return independently.
            for (int i = retained.Count - 1; i >= 0; --i)
            {
                StargateOffworldTravelers.Current.Retain(retained[i]);
            }

            for (int a = this.InnerListForReading.Count - 1; a >= 0; --a)
            {
                var thing = this.InnerListForReading[a];

                if (thing.Destroyed == false)
                {
                    thing.Destroy();
                }
                else
                {
                    thing.Discard();
                }
            }

            // this.Clear();

            // Inform the Colonist Bar that 1 or more Colonists may be missing.
            Find.ColonistBar.MarkColonistsDirty();

            // Tell the MapDrawer that here is something that's changed.
            #if RIMWORLD15 || RIMWORLD16 || RIMWORLD17
            Find.CurrentMap.mapDrawer.MapMeshDirty(Position, MapMeshFlagDefOf.Things, true, false);
            #else
            Find.CurrentMap.mapDrawer.MapMeshDirty(Position, MapMeshFlag.Things, true, false);
            #endif

            this.maxStacks = BaseMaxStacks;
            this.storedMass = 0;
            this.SetRequiredStargatePower();
        }

        public int getMaxStacks()
        {
            return this.maxStacks;
        }

        public float GetStoredMass()
        {
            return this.storedMass;
        }

        public void Empty()
        {
            this.maxStacks = BaseMaxStacks;
            this.storedMass = 0;
            this.Clear();
            this.SetRequiredStargatePower();
        }

        internal static IEnumerable<Pawn> PawnsInTransit(IEnumerable<Thing> things)
        {
            foreach (Pawn root in things.OfType<Pawn>())
            {
                for (Pawn pawn = root; pawn != null; pawn = pawn.carryTracker?.CarriedThing as Pawn)
                {
                    yield return pawn;
                }
            }
        }

        private void LogSerializedResearch(IEnumerable<Pawn> pawns)
        {
            foreach (Pawn pawn in pawns)
            {
                if (pawn.RaceProps?.Humanlike != true)
                {
                    continue;
                }

                GateTravelerImplant implant = pawn.health?.hediffSet?.hediffs
                    .OfType<GateTravelerImplant>()
                    .FirstOrDefault();

                if (implant == null)
                {
                    continue;
                }

                Log.Message(
                    $"[Stargate] Serializing research for {pawn.LabelShortCap}: " +
                    $"{implant.Research?.Count ?? 0} project(s), " +
                    $"{implant.GetTotalResearchMemoryPoints():0.#} points."
                );
            }
        }

        public bool isOffworldTeleportEvent()
        {
            return System.IO.File.Exists(this.StargateBufferFilePath);
        }

        public Tuple<int, List<Thing>> receiveIncomingStream()
        {
            var inboundBuffer = new List<Thing>();
            int originalTimelineTicks;

            // Load off-world teams only if there isn't a local teleportation taking place.
            // bool offworldEvent = this.stargateBuffer.Count == 0;
            // bool offworldEvent = inboundBuffer.Any();
            bool offworldEvent = this.isOffworldTeleportEvent();
            Log.Warning("Is offworldEvent? " + offworldEvent);
            Log.Warning("Inbound Buffer Count? " + inboundBuffer.Count);

            if (!offworldEvent)
            {
                Messages.Message("No incoming wormhole detected.", MessageTypeDefOf.RejectInput);

                return null;
            }

            StargateOffworldTravelers.ValidateInboundFile(this.StargateBufferFilePath);
            var loadResponse = SaveThings.load(
                ref inboundBuffer,
                this.StargateBufferFilePath,
                out Dictionary<string, string> capturedBiocodes
            );
            originalTimelineTicks = loadResponse.Item1;

            List<Pawn> inboundPawns = PawnsInTransit(inboundBuffer).ToList();

            StargateOffworldTravelers.Current?.Reconcile(inboundPawns);

            // ThingID is the identity. A live duplicate in this save gets a
            // "[dupe]" name and a fresh ThingID; a dead stale record is removed
            // so the traveler keeps its own ThingID.
            Dictionary<int, int> idRemaps = PawnThingIdClashPolicy.ResolveInboundClashes(inboundPawns);
            PawnThingIdClashPolicy.ApplyRemapsToImplants(inboundPawns, idRemaps);
            StargateBiocodeService.RebindReturningOwners(inboundPawns, inboundBuffer);

            // Restore both sides of every stored relationship by ThingID.
            Dictionary<int, Pawn> lookup = StargateRelationshipService.BuildLookup(inboundPawns);
            var batchPendingBiocodes = new Dictionary<string, string>(StringComparer.Ordinal);
            StargateBiocodeService.RestoreInboundBiocodes(
                inboundBuffer,
                capturedBiocodes,
                lookup,
                batchPendingBiocodes
            );

            // Assign fresh destination-world ThingIDs (and remap owned verb loadIDs)
            // to every imported non-pawn Thing before spawning. Runs after
            // RestoreInboundBiocodes so captured XML biocodes match pre-remapping IDs,
            // while re-keying any pending biocodes from this batch to the fresh IDs.
            StargateLoadIdRemapper.RemapImportedNonPawnThingIds(
                inboundBuffer,
                pendingBiocodesToRekey: batchPendingBiocodes
            );

            if (batchPendingBiocodes.Count > 0 && StargateOffworldTravelers.Current?.PendingBiocodes != null)
            {
                foreach (KeyValuePair<string, string> entry in batchPendingBiocodes)
                {
                    StargateOffworldTravelers.Current.PendingBiocodes[entry.Key] = entry.Value;
                }
            }

            StargateBiocodeService.ResolvePendingBiocodes(
                lookup,
                StargateOffworldTravelers.Current?.PendingBiocodes,
                inboundBuffer
            );
            foreach (Pawn pawn in inboundPawns)
            {
                GateTravelerImplant implant = pawn.health?.hediffSet?.hediffs
                    .OfType<GateTravelerImplant>()
                    .FirstOrDefault();

                if (implant == null)
                {
                    continue;
                }

                implant.MergeLiveRelationships();
                int restored = implant.RestoreRelationships(lookup);

                if (restored > 0)
                {
                    Log.Message(
                        $"[Stargate] Restored {restored} relationship row(s) for "
                        + $"{pawn.LabelShortCap} ({pawn.thingIDNumber}) by ThingID."
                    );
                }
            }

            StargateRelationshipService.RepairAllDirectRelations();
            StargateRelationshipLedger.MarkDirty();

            // Log.Warning("Number of items in the wormhole: " + inboundBuffer.Count);

            return new Tuple<int, List<Thing>>(originalTimelineTicks, inboundBuffer);
        }
    }
}
