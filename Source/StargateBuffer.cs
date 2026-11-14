// ==== Source/StargateBuffer.cs ====

using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate
{
    public class StargateBuffer : ThingOwner<Thing>, IList<Thing>
    {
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
            this.maxStacks = 5000;
            this.contentsLookMode = LookMode.Deep;
            this.EnableEventHorizonStasis();
        }

        public StargateBuffer(IThingHolder owner): base(owner)
        {
            this.maxStacks = 5000;
            this.contentsLookMode = LookMode.Deep;
            this.EnableEventHorizonStasis();
        }

        public void Init()
        {
            // Re-assert stasis after load: older saves may have scribed
            // dontTickContents as false (the 1.6 default).
            this.EnableEventHorizonStasis();

            this.calculateStoredMass();
            Log.Warning("Total stored mass: " + this.storedMass + " kg");
            this.Position = ((Building_Stargate)this.owner).Position;
        }

        /// Event-horizon matter stream: no subjective time passes for anything
        /// held in the buffer. In 1.6+, ThingOwner can refuse to tick contents.
        private void EnableEventHorizonStasis()
        {
#if RIMWORLD16
            this.dontTickContents = true;
#endif
        }

        public float findThingMass(Thing thing)
        {
            return thing.GetStatValue(StatDefOf.Mass) * thing.stackCount;
        }

        private void calculateStoredMass()
        {
            foreach (var thing in this.InnerListForReading)
            {
                float mass = this.findThingMass(thing);

                // Log.Message("Thing (" + thing.def.defName + ") = " + mass + " kg");
                this.storedMass += mass;
            }
        }

        public void SetStargateFilePath(String stargateBufferFilePath)
        {
            this.StargateBufferFilePath = stargateBufferFilePath;
        }

        public bool SetRequiredStargatePower()
        {
            var stargate = (Building_Stargate)this.owner;

            float requiredWatts = this.storedMass - 1_000f;
            if (requiredWatts > 0)
            {
                return stargate.UpdateRequiredPower(requiredWatts);
            }

            return true;
        }

        public void EjectLeastMassive()
        {
            this.InnerListForReading.Sort((x, y) =>
                this.findThingMass(y).CompareTo(this.findThingMass(x)));
            var mostMassive = this.InnerListForReading.Pop();
            this.storedMass -= this.findThingMass(mostMassive);

            Messages.Message("Due to lack of power, the Stargate lost " + mostMassive.Label + " x" + mostMassive.stackCount, MessageTypeDefOf.NegativeEvent);
            this.SetRequiredStargatePower();
        }

        public void EjectMostMassive()
        {
            // this.InnerListForReading.Sort((x, y) => x.OrderDate.CompareTo(y.OrderDate));
            // var list = new List<>()
            this.InnerListForReading.Sort((x, y) => this.findThingMass(x).CompareTo(this.findThingMass(y)));
            var mostMassive = this.InnerListForReading.Pop();
            var stargate = (Building_Stargate)this.owner;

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
            this.storedMass += this.findThingMass(item);
            Log.Message("Item Mass: " + this.findThingMass(item) + " kg");
            Log.Message("Total Storaged Mass: " + this.storedMass + " kg");
            this.SetRequiredStargatePower();

            // Increase the maxStacks size for every Pawn, as they don't affect the dispersion area.
            if (item is Pawn)
            {
                ++this.maxStacks;
            }
            else
            {
                if (this.InnerListForReading.Count >= this.maxStacks)
                {
                    return false;
                }
            }

            // Clear its existing Holder (the actual Stargate).
            item.holdingOwner = null;
            if (!base.TryAdd(item, canMergeWithExistingStacks))
            {
                return false;
            }

            if (item is Pawn pawnInBuffer)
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
            // Flush runtime implant research into its scribed representation immediately
            // before buffer XML write.
            this.PreparePawnsForStargateSerialization();

            SaveThings.save(this.InnerListForReading, this.StargateBufferFilePath);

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
            #if RIMWORLD15 || RIMWORLD16
            Find.CurrentMap.mapDrawer.MapMeshDirty(Position, MapMeshFlagDefOf.Things, true, false);
            #else
            Find.CurrentMap.mapDrawer.MapMeshDirty(Position, MapMeshFlag.Things, true, false);
            #endif

            this.maxStacks = 5000;
            this.storedMass = 0;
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
            this.storedMass = 0;
            this.Clear();
        }

        private void PreparePawnsForStargateSerialization()
        {
            foreach (Thing thing in this.InnerListForReading)
            {
                if (thing is not Pawn pawn)
                {
                    continue;
                }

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

            var loadResponse = SaveThings.load(ref inboundBuffer, this.StargateBufferFilePath);
            originalTimelineTicks = loadResponse.Item1;

            List<Pawn> inboundPawns = inboundBuffer.OfType<Pawn>().ToList();

            // ThingID is the identity. A live duplicate in this save gets a
            // "[dupe]" name and a fresh ThingID; a dead stale record is removed
            // so the traveler keeps its own ThingID.
            Dictionary<int, int> idRemaps = PawnThingIdClashPolicy.ResolveInboundClashes(inboundPawns);
            PawnThingIdClashPolicy.ApplyRemapsToImplants(inboundPawns, idRemaps);

            // Restore both sides of every stored relationship by ThingID.
            Dictionary<int, Pawn> lookup = StargateRelationshipService.BuildLookup(inboundPawns);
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
