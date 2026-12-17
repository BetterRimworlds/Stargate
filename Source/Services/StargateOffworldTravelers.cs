using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    // This holder is deliberately NOT a world-pawn pool. It never ticks its
    // contents, and vanilla cannot select them for raids, quests or caravans.
    public sealed class StargateOffworldTravelers : WorldComponent, IThingHolder
    {
        private ThingOwner<Pawn> travelers;
        private Dictionary<string, string> pendingBiocodes = new Dictionary<string, string>(StringComparer.Ordinal);

        public StargateOffworldTravelers(World world) : base(world)
        {
            travelers = new ThingOwner<Pawn>(this, false, LookMode.Deep);
        }

        internal static StargateOffworldTravelers Current => Find.World?.GetComponent<StargateOffworldTravelers>();
        internal static IEnumerable<Pawn> All => Current?.travelers ?? Enumerable.Empty<Pawn>();
        internal Dictionary<string, string> PendingBiocodes => pendingBiocodes;
        internal static bool Contains(Pawn pawn) => pawn != null && Current?.travelers.Contains(pawn) == true;

        internal static bool ShouldRetain(Pawn pawn, IEnumerable<Pawn> knownPawns)
        {
            if (pawn == null || pawn.Dead || pawn.Destroyed) return false;
            if (pawn.RaceProps?.Humanlike == true) return true;
            if (pawn.RaceProps?.Animal != true) return false;
            return pawn.relations?.DirectRelations.Any(r => r.def == PawnRelationDefOf.Bond) == true
                || (knownPawns ?? Enumerable.Empty<Pawn>()).Any(other =>
                    other?.relations?.DirectRelations.Any(r => r.def == PawnRelationDefOf.Bond
                        && ReferenceEquals(r.otherPawn, pawn)) == true);
        }

        internal void Retain(Pawn pawn)
        {
            ValidateOutboundBatch(new[] { pawn });
            if (pawn.Spawned) pawn.DeSpawn();
            pawn.holdingOwner?.Remove(pawn);
            if (Find.WorldPawns.Contains(pawn)) Find.WorldPawns.RemovePawn(pawn);
            if (!travelers.TryAdd(pawn)) throw new InvalidOperationException("Could not retain offworld traveler.");
        }

        // Validation must precede publication: otherwise a failed departure could
        // leave a consumable external copy of pawns that never left this world.
        internal void PublishDeparture(IReadOnlyList<Pawn> retained, Action publish)
        {
            ValidateOutboundBatch(retained);
            publish();
        }

        private void ValidateOutboundBatch(IReadOnlyList<Pawn> retained)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Pawn pawn in retained)
            {
                string id = StargateTravelIdentity.GetTravelerId(pawn);
                if (pawn == null || pawn.Dead || pawn.Destroyed || string.IsNullOrEmpty(id))
                    throw new InvalidOperationException("Offworld departure requires a living pawn with a persistent traveler identity.");
                if (!ids.Add(id) || travelers.InnerListForReading.Any(p => StargateTravelIdentity.GetTravelerId(p) == id))
                    throw new InvalidOperationException("Duplicate offworld traveler identity; departure rejected before publication: " + id);
                if (PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                    .Any(p => p != null && !ReferenceEquals(p, pawn) && !p.Dead && !p.Destroyed
                        && StargateTravelIdentity.GetTravelerId(p) == id))
                    throw new InvalidOperationException("Traveler identity is also owned by another living pawn; departure rejected: " + id);
            }
        }

        // Reject ambiguous GUIDs rather than silently merging/forking clones.
        // Read-only XML preflight runs before SaveThings.load can register archive
        // pawns or consume destination load-ID sequences.
        internal static void ValidateInboundFile(string path)
        {
            var document = new XmlDocument { XmlResolver = null };
            document.Load(path);
            ValidateInboundDocument(document);
        }

        internal static void ValidateInboundDocument(XmlDocument document)
        {
            ValidateInboundIdentities(document.SelectNodes("/*/things/li")
                .Cast<XmlNode>().SelectMany(ReadTravelerIds));
        }

        private static IEnumerable<string> ReadTravelerIds(XmlNode thing)
        {
            foreach (XmlNode identity in thing.SelectNodes("healthTracker/hediffSet/hediffs/li/travelerId"))
            {
                yield return identity.InnerText;
            }

            foreach (XmlNode carried in thing.SelectNodes("carryTracker/innerContainer/innerList/li"))
            {
                foreach (string identity in ReadTravelerIds(carried))
                {
                    yield return identity;
                }
            }
        }

        private static void ValidateInboundIdentities(IEnumerable<string> identities)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var occupied = new HashSet<string>(PawnsFinder.All_AliveOrDead
                .Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Where(p => p != null && !p.Destroyed && !p.Dead && !Contains(p))
                .Select(StargateTravelIdentity.GetTravelerId).Where(id => !string.IsNullOrEmpty(id)), StringComparer.Ordinal);
            foreach (var group in All.Select(StargateTravelIdentity.GetTravelerId)
                .Where(id => !string.IsNullOrEmpty(id)).GroupBy(id => id, StringComparer.Ordinal))
                if (group.Count() > 1) occupied.Add(group.Key);
            // A dead retained pawn is a real historical death, not a suspended
            // departure that an older living snapshot may replace. This shared
            // preflight protects both XML loading and in-memory reconciliation,
            // and must run for the whole batch before any reference mutation.
            foreach (Pawn retained in All.Where(pawn => pawn.Dead))
            {
                string identity = StargateTravelIdentity.GetTravelerId(retained);
                if (!string.IsNullOrEmpty(identity)) occupied.Add(identity);
            }
            foreach (string id in identities.Where(id => !string.IsNullOrEmpty(id)))
                if (!ids.Add(id) || occupied.Contains(id))
                    throw new InvalidOperationException("Ambiguous incoming traveler identity; import rejected: " + id);
        }

        // Reconcile only explicitly tracked departures, never arbitrary historical
        // ghosts. Numeric ThingIDs can change in another world; the GUID cannot.
        internal void Reconcile(IReadOnlyList<Pawn> inbound)
        {
            var arrivals = inbound.Where(p => p != null && !p.Destroyed).ToList();
            ValidateInboundIdentities(arrivals.Select(StargateTravelIdentity.GetTravelerId));
            var idRemaps = new Dictionary<int, int>();
            foreach (Pawn retained in travelers.InnerListForReading)
            {
                string identity = StargateTravelIdentity.GetTravelerId(retained);
                var matches = arrivals.Where(p => !string.IsNullOrEmpty(identity)
                    && StargateTravelIdentity.GetTravelerId(p) == identity).ToList();
                if (matches.Count == 1) idRemaps[retained.thingIDNumber] = matches[0].thingIDNumber;
            }
            ReconcileIncomingRomance(arrivals, idRemaps);
            // These are proven departure identities, not the unrelated numeric
            // collisions handled by ResolveInboundClashes. Repair snapshots on
            // residents and travelers still away as well as on the inbound batch.
            var known = PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Concat(All).Concat(arrivals).Where(p => p != null).Distinct().ToList();
            var snapshotRemaps = idRemaps.Where(pair => !known.Any(p =>
                p.thingIDNumber == pair.Key && (!p.Destroyed || p.Dead) && !p.Discarded
                && !All.Any(retained => ReferenceEquals(retained, p)
                    && arrivals.Any(arrival => StargateTravelIdentity.GetTravelerId(arrival)
                        == StargateTravelIdentity.GetTravelerId(retained)))))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (Pawn pawn in known)
            {
                var snapshots = StargateTravelIdentity.GetImplant(pawn)?.relationships;
                if (snapshots == null) continue;
                foreach (StargateRelation row in snapshots.Where(row => row != null))
                {
                    if (snapshotRemaps.TryGetValue(row.ownerId, out int owner)) row.ownerId = owner;
                    if (snapshotRemaps.TryGetValue(row.otherId, out int other)) row.otherId = other;
                }
                StargateRelationshipService.Deduplicate(snapshots);
            }
            foreach (Pawn arrival in arrivals)
            {
                string id = StargateTravelIdentity.GetTravelerId(arrival);
                if (string.IsNullOrEmpty(id)) continue;
                Pawn retained = travelers.InnerListForReading.SingleOrDefault(p => StargateTravelIdentity.GetTravelerId(p) == id);
                if (retained == null || ReferenceEquals(retained, arrival)) continue;

                var rows = StargateRelationshipService.Capture(retained,
                    StargateRelationshipService.BuildLookup().Values);
                foreach (StargateRelation row in rows)
                {
                    if (idRemaps.TryGetValue(row.ownerId, out int owner)) row.ownerId = owner;
                    if (idRemaps.TryGetValue(row.otherId, out int other)) row.otherId = other;
                }
                StargateRelationshipService.MergeInto(StargateTravelIdentity.GetImplant(arrival).relationships, rows);
                // Do not Destroy/Kill/Discard: these are departure copies, not deaths.
                // Clear their owned rows before rebuilding reverse relation indexes.
                retained.relations?.DirectRelations.Clear();
                foreach (Pawn pawn in PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                    .Concat(All).Concat(arrivals).Where(p => p != null).Distinct())
                {
                    if (pawn.playerSettings?.Master == retained) pawn.playerSettings.Master = arrival;
                    var memories = pawn.needs?.mood?.thoughts?.memories?.Memories;
                    if (memories != null)
                        foreach (Thought_Memory memory in memories)
                            if (ReferenceEquals(memory.otherPawn, retained)) memory.otherPawn = arrival;
                }
                StargateRelationshipService.ReplaceCounterpart(retained, arrival, arrivals);
                StargateBiocodeService.RetargetBiocodedItems(retained, arrival, arrivals);
                travelers.Remove(retained);
            }
        }

        // The returning pawn experienced the away period; the retained copy
        // did not. Explicit incoming pair states override destination snapshots,
        // but say nothing about other partners (including legitimate polygamy).
        private static void ReconcileIncomingRomance(List<Pawn> arrivals, Dictionary<int, int> remaps)
        {
            if (remaps.Count == 0) return;
            var returning = All.Where(pawn => remaps.ContainsKey(pawn.thingIDNumber)).ToList();
            var returningIds = new HashSet<int>(remaps.Values);
            bool Incoming(Pawn pawn) => arrivals.Any(arrival => ReferenceEquals(arrival, pawn));
            bool Retained(Pawn pawn) => returning.Any(retained => ReferenceEquals(retained, pawn));
            int Canonical(int id) => remaps.TryGetValue(id, out int mapped) ? mapped : id;
            string Pair(int owner, int other)
            {
                owner = Canonical(owner);
                other = Canonical(other);
                return Math.Min(owner, other) + ":" + Math.Max(owner, other);
            }
            var direct = new Dictionary<string, HashSet<string>>();
            var snapshots = new Dictionary<string, HashSet<string>>();
            void Add(Dictionary<string, HashSet<string>> target, int owner, int other, string state)
            {
                if (!StargateRelationshipService.IsRomance(state)) return;
                if (!returningIds.Contains(Canonical(owner)) && !returningIds.Contains(Canonical(other))) return;
                string key = Pair(owner, other);
                if (!target.TryGetValue(key, out HashSet<string> states))
                    target[key] = states = new HashSet<string>();
                states.Add(state);
            }
            foreach (Pawn arrival in arrivals)
            {
                foreach (DirectPawnRelation row in arrival.relations?.DirectRelations
                    ?? new List<DirectPawnRelation>())
                    if (row?.otherPawn != null)
                        Add(direct, arrival.thingIDNumber, row.otherPawn.thingIDNumber, row.def?.defName);
                foreach (StargateRelation row in StargateTravelIdentity.GetImplant(arrival)?.relationships
                    ?? new List<StargateRelation>())
                    if (row != null && !row.resolved)
                        Add(snapshots, row.ownerId >= 0 ? row.ownerId : arrival.thingIDNumber,
                            row.otherId, row.relationship);
            }
            foreach (var pair in snapshots)
                if (!direct.ContainsKey(pair.Key)) direct.Add(pair.Key, pair.Value);

            foreach (Pawn pawn in PawnsFinder.All_AliveOrDead.Concat(Find.WorldPawns.AllPawnsAliveOrDead)
                .Concat(All).Concat(arrivals).Where(pawn => pawn != null).Distinct())
            {
                pawn.relations?.DirectRelations.RemoveAll(row => row?.otherPawn != null
                    && (Incoming(pawn) || Retained(pawn) || Retained(row.otherPawn))
                    && StargateRelationshipService.IsRomance(row.def?.defName)
                    && direct.TryGetValue(Pair(pawn.thingIDNumber, row.otherPawn.thingIDNumber), out HashSet<string> states)
                    && !states.Contains(row.def.defName));
                StargateTravelIdentity.GetImplant(pawn)?.relationships?.RemoveAll(row => row != null
                    && (Incoming(pawn) || remaps.ContainsKey(row.ownerId >= 0 ? row.ownerId : pawn.thingIDNumber)
                        || remaps.ContainsKey(row.otherId))
                    && StargateRelationshipService.IsRomance(row.relationship)
                    && direct.TryGetValue(Pair(row.ownerId >= 0 ? row.ownerId : pawn.thingIDNumber, row.otherId),
                        out HashSet<string> states) && !states.Contains(row.relationship));
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Deep.Look(ref travelers, "stargateOffworldTravelers", this);
            // Saves made before this component have no deep-holder node.
            if (travelers == null) travelers = new ThingOwner<Pawn>(this, false, LookMode.Deep);
            Scribe_Collections.Look(ref pendingBiocodes, "pendingBiocodes", LookMode.Value, LookMode.Value);
            if (pendingBiocodes == null) pendingBiocodes = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => travelers;
        public void GetChildHolders(List<IThingHolder> outChildren) =>
            ThingOwnerUtility.AppendThingHoldersFromThings(outChildren, travelers);
    }
}
