using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Services;
using BetterRimworlds.Stargate.Saving;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class OffworldLifecycleTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }

    private static Pawn Traveler(int id, string identity)
    {
        var pawn = new Pawn { thingIDNumber = id, def = Definitions.Human };
        pawn.health.hediffSet.hediffs.Add(new GateTravelerImplant { pawn = pawn, travelerId = identity });
        return pawn;
    }

    private static bool Rejected(Action action)
    {
        try { action(); return false; }
        catch (InvalidOperationException) { return true; }
    }

    private static List<Thought_Memory> Memories(Pawn pawn) => pawn.needs.mood.thoughts.memories.Memories;

    public static void Run()
    {
        Find.World = new World();
        DefDatabase<PawnRelationDef>.Register(PawnRelationDefOf.Bond);
        Scribe_Deep.MissingField = true;
        Scribe.mode = LoadSaveMode.LoadingVars;
        StargateOffworldTravelers.Current.ExposeData();
        Scribe_Deep.MissingField = false;
        Scribe.mode = LoadSaveMode.Inactive;
        Check(!StargateOffworldTravelers.All.Any(), "pre-feature save initializes an empty offworld holder");
        Find.WorldPawns.Clear();
        PawnsFinder.Set();
        var human = Traveler(1, "human");
        var animal = Traveler(2, "animal");
        animal.RaceProps = new RaceProperties { Animal = true };
        Check(StargateOffworldTravelers.ShouldRetain(human, Array.Empty<Pawn>()), "unbonded human retained");
        Check(!StargateOffworldTravelers.ShouldRetain(animal, new[] { human }), "unbonded animal retains legacy destruction selection");
        human.relations.DirectRelations.Add(new DirectPawnRelation { def = PawnRelationDefOf.Bond, otherPawn = animal });
        Check(StargateOffworldTravelers.ShouldRetain(animal, new[] { human }), "human-side-only bond retains animal");
        human.relations.DirectRelations.Clear();
        animal.relations.DirectRelations.Add(new DirectPawnRelation { def = PawnRelationDefOf.Bond, otherPawn = human });
        Check(StargateOffworldTravelers.ShouldRetain(animal, Array.Empty<Pawn>()), "animal-side-only bond retains animal");
        StargateOffworldTravelers.Current.Retain(animal);
        object[] suspendedArgs = { animal, false };
        typeof(OffworldTravelerSuspendedPatch).GetMethod("Postfix", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Invoke(null, suspendedArgs);
        Check((bool)suspendedArgs[1], "offworld pawn reports suspended (no aging or health simulation)");
        object[] labelArgs = { animal, null };
        object useVanilla = typeof(OffworldTravelerStatusPatch).GetMethod("Prefix", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Invoke(null, labelArgs);
        Check(!(bool)useVanilla && (string)labelArgs[1] == "Offworld", "Social card reports Offworld");
        var returnedAnimal = Traveler(22, "animal");
        returnedAnimal.RaceProps = new RaceProperties { Animal = true };
        PawnsFinder.Set(human);
        StargateOffworldTravelers.Current.Reconcile(new[] { returnedAnimal });
        StargateRelationshipService.RestoreAll(returnedAnimal, StargateRelationshipService.BuildLookup(new[] { returnedAnimal }));
        Check(!StargateOffworldTravelers.All.Any() && returnedAnimal.relations.DirectRelations.Any(r => r.def == PawnRelationDefOf.Bond && r.otherPawn == human),
            "bonded animal reconciles by persistent identity and retains its bond");

        var memoryTarget = Traveler(40, "memory-target");
        var absentWitness = Traveler(41, "absent-witness");
        StargateOffworldTravelers.Current.Retain(memoryTarget);
        StargateOffworldTravelers.Current.Retain(absentWitness);
        var memoryReturn = Traveler(4000, "memory-target");
        var inboundWitness = Traveler(42, "inbound-witness");
        foreach (Pawn witness in new[] { human, absentWitness, inboundWitness })
            Memories(witness).Add(new Thought_Memory { otherPawn = memoryTarget });
        StargateOffworldTravelers.Current.Reconcile(new[] { memoryReturn, inboundWitness });
        Check(new[] { human, absentWitness, inboundWitness }.All(p => Memories(p).Single().otherPawn == memoryReturn),
            "resident, retained, and inbound memories retarget to a changed-ID arrival before departure removal");
        Check(!StargateOffworldTravelers.Contains(memoryTarget) && memoryTarget.holdingOwner == null,
            "memory retargeting retires superseded departure ownership");
        Find.World = new World();

        var home = Traveler(10, "home");
        home.RaceProps = new RaceProperties { Animal = true };
        var team = Enumerable.Range(0, 30).Select(i => Traveler(100 + i, "team-" + i)).ToArray();
        home.playerSettings.Master = team[0];
        foreach (Pawn pawn in team)
        {
            pawn.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = home });
            home.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = pawn });
            Memories(home).Add(new Thought_Memory { otherPawn = pawn });
        }
        // Cross-traveler references must be retargeted even though none of the
        // inbound team has been spawned/registered in PawnsFinder yet.
        team[0].relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Spouse, otherPawn = team[1] });
        team[1].relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Spouse, otherPawn = team[0] });
        for (int trip = 0; trip < 100; trip++)
        {
            PawnsFinder.Set(home);
            Pawn[] departed = team;
            int published = 0;
            StargateOffworldTravelers.Current.PublishDeparture(departed, () => published++);
            if (published != 1) throw new Exception("Valid repeated departure was not published exactly once");
            foreach (Pawn pawn in departed) StargateOffworldTravelers.Current.Retain(pawn);
            if (StargateOffworldTravelers.All.Count() != 30 || Find.WorldPawns.AllPawnsAliveOrDead.Count != 0)
                throw new Exception("Departure accumulated world-pawn records");
            if (departed.Any(p => p.Destroyed || p.holdingOwner != StargateOffworldTravelers.Current.GetDirectlyHeldThings()))
                throw new Exception("Departure did not retain live owned pawns");

            // Scribe test double exercises deep-holder field and reconstructed
            // ownership; actual game XML/cross-reference loading needs integration testing.
            Scribe.mode = LoadSaveMode.Saving;
            StargateOffworldTravelers.Current.ExposeData();
            Find.World = new World();
            Scribe.mode = LoadSaveMode.LoadingVars;
            StargateOffworldTravelers.Current.ExposeData();
            Scribe.mode = LoadSaveMode.Inactive;
            if (StargateOffworldTravelers.All.Count() != 30 || departed.Any(p => !StargateOffworldTravelers.Contains(p)))
                throw new Exception("Holder save/load lost canonical departures");

            // Deliberately different numeric IDs on every return.
            team = Enumerable.Range(0, 30).Select(i => Traveler(1000 + trip * 30 + i, "team-" + i)).ToArray();
            for (int i = 0; i < team.Length; i++)
                Memories(team[i]).Add(new Thought_Memory { otherPawn = departed[(i + 1) % team.Length] });
            StargateOffworldTravelers.Current.Reconcile(team);
            PawnThingIdClashPolicy.ResolveInboundClashes(team);
            var lookup = StargateRelationshipService.BuildLookup(team);
            foreach (Pawn pawn in team) StargateRelationshipService.RestoreAll(pawn, lookup);
            if (StargateOffworldTravelers.All.Any() || Find.WorldPawns.AllPawnsAliveOrDead.Count != 0)
                throw new Exception("Return accumulated offworld ghosts");
            if (home.relations.DirectRelations.Count != 30 || home.relations.DirectRelations.Any(r => !team.Contains(r.otherPawn)))
                throw new Exception("Home reference not retargeted exactly once");
            if (home.playerSettings.Master != team[0]) throw new Exception("Animal master reference was not retargeted");
            if (Memories(home).Count != 30 || Memories(home).Any(m => !team.Contains(m.otherPawn))
                || team.Where((p, i) => Memories(p).Single().otherPawn != team[(i + 1) % team.Length]).Any())
                throw new Exception("Memory still refers to a superseded departure");
            if (team.Any(p => p.relations.DirectRelations.Count(r => r.def == Definitions.Parent && r.otherPawn == home) != 1))
                throw new Exception("Traveler-owned relation lost");
            if (team[0].relations.DirectRelations.Any(r => departed.Contains(r.otherPawn)))
                throw new Exception("Inbound team retained a reference to superseded departure");
            if (team[0].relations.DirectRelations.Count(r => r.def == Definitions.Spouse && r.otherPawn == team[1]) != 1)
                throw new Exception("Inbound team relation lost across numeric ID changes");
            if (departed.Any(p => p.holdingOwner != null)) throw new Exception("Retired departure still owned");
        }
        Check(true, "30 travelers x 100 round trips: canonical ownership, simulated holder reload, changed IDs, and relationship retargeting without ghosts");

        var retained = Traveler(8000, "retained");
        StargateOffworldTravelers.Current.Retain(retained);
        var unrelated = Traveler(8000, "unrelated");
        StargateOffworldTravelers.Current.Reconcile(new[] { unrelated });
        Check(StargateOffworldTravelers.Contains(retained), "numeric ID alone cannot retire offworld record");
        var copies = new[] { Traveler(9000, "retained"), Traveler(9001, "retained") };
        Check(Rejected(() => StargateOffworldTravelers.Current.Reconcile(copies))
            && StargateOffworldTravelers.Contains(retained) && copies.All(p => p.holdingOwner == null),
            "duplicate-GUID import rejected without holder mutation or clone merging");
        var validOriginal = Traveler(9050, "valid-before-ambiguous");
        var validArrival = Traveler(9051, "valid-before-ambiguous");
        StargateOffworldTravelers.Current.Retain(validOriginal);
        Memories(retained).Add(new Thought_Memory { otherPawn = validOriginal });
        Check(Rejected(() => StargateOffworldTravelers.Current.Reconcile(new[] { validArrival }.Concat(copies).ToArray()))
            && StargateOffworldTravelers.Contains(validOriginal) && Memories(retained).Single().otherPawn == validOriginal,
            "whole inbound batch is validated before any ownership or memory retargeting");
        StargateOffworldTravelers.Current.Reconcile(new[] { validArrival });

        var residentCopy = Traveler(9100, "resident-copy");
        PawnsFinder.Set(residentCopy);
        Check(Rejected(() => StargateOffworldTravelers.Current.Reconcile(new[] { Traveler(9200, "resident-copy") })),
            "incoming GUID collision with a living resident is rejected even with a different numeric ID");
        PawnsFinder.Set();
        var xml = new System.Xml.XmlDocument();
        xml.LoadXml("<Stargate><things>" + string.Concat(copies.Select(p =>
            "<li><healthTracker><hediffSet><hediffs><li><travelerId>retained</travelerId></li></hediffs></hediffSet></healthTracker></li>"))
            + "</things></Stargate>");
        int loads = 0;
        Check(Rejected(() => { StargateOffworldTravelers.ValidateInboundDocument(xml); loads++; }) && loads == 0,
            "XML duplicate-GUID preflight rejects before deserialization/acceptance side effects");

        const string carriedPawn = "<li><healthTracker><hediffSet><hediffs><li><travelerId>retained</travelerId>"
            + "</li></hediffs></hediffSet></healthTracker></li>";
        string carrier = "<li><carryTracker><innerContainer><innerList>" + carriedPawn
            + "</innerList></innerContainer></carryTracker></li>";
        xml.LoadXml("<Stargate><things>" + carrier + "</things></Stargate>");
        Check(!Rejected(() => StargateOffworldTravelers.ValidateInboundDocument(xml)),
            "XML preflight accepts an offworld traveler returning in a carrier's arms");
        xml.LoadXml("<Stargate><things>" + carrier + carriedPawn + "</things></Stargate>");
        Check(Rejected(() => StargateOffworldTravelers.ValidateInboundDocument(xml)),
            "XML preflight rejects a traveler included both as carried and standalone cargo");

        int saves = 0;
        Pawn invalid = Traveler(9300, "retained");
        Check(Rejected(() => StargateOffworldTravelers.Current.PublishDeparture(new[] { invalid }, () => saves++))
            && saves == 0 && StargateOffworldTravelers.All.Single() == retained && invalid.holdingOwner == null,
            "outbound collision with existing record does not call save or mutate holder");
        Find.World = new World();
        var first = Traveler(9400, "duplicate-outbound");
        var second = Traveler(9401, "duplicate-outbound");
        Check(Rejected(() => StargateOffworldTravelers.Current.PublishDeparture(new[] { first, second }, () => saves++))
            && saves == 0 && !StargateOffworldTravelers.All.Any() && first.holdingOwner == null && second.holdingOwner == null,
            "duplicate outbound batch rejected before save and before either pawn is retained");
        var noIdentity = new Pawn();
        Check(Rejected(() => StargateOffworldTravelers.Current.PublishDeparture(new[] { first, noIdentity }, () => saves++))
            && saves == 0 && !StargateOffworldTravelers.All.Any(),
            "missing outbound identity rejects the entire batch before publication");
        PawnsFinder.Set(second);
        Check(Rejected(() => StargateOffworldTravelers.Current.PublishDeparture(new[] { first }, () => saves++))
            && saves == 0 && !StargateOffworldTravelers.All.Any(),
            "outbound GUID shared by another living resident cannot be published");
        PawnsFinder.Set();
        StargateOffworldTravelers.Current.PublishDeparture(new[] { first }, () => saves++);
        StargateOffworldTravelers.Current.Retain(first);
        Check(Rejected(() => StargateOffworldTravelers.Current.PublishDeparture(new[] { first }, () => saves++))
            && saves == 1 && StargateOffworldTravelers.All.Single() == first,
            "repeated transmission of already-retained pawn cannot publish a second copy");
        Find.World = new World();
        RomanceAuthority();
        DeadRetainedBatchRejection();
    }

    private static void DeadRetainedBatchRejection()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        Pawn valid = Traveler(12000, "valid-before-dead");
        Pawn deceased = Traveler(12001, "deceased-retained");
        Pawn witness = Traveler(12002, "death-witness");
        PawnsFinder.Set(witness);
        StargateOffworldTravelers.Current.Retain(valid);
        StargateOffworldTravelers.Current.Retain(deceased);
        deceased.Dead = true;
        witness.playerSettings.Master = valid;
        Memories(witness).Add(new Thought_Memory { otherPawn = valid });
        Memories(witness).Add(new Thought_Memory { otherPawn = deceased });
        witness.relations.AddDirectRelation(Definitions.Spouse, valid);
        witness.relations.AddDirectRelation(Definitions.Parent, deceased);
        Pawn validArrival = Traveler(13000, "valid-before-dead");
        Pawn livingSnapshot = Traveler(13001, "deceased-retained");
        validArrival.relations.DirectRelations.Add(new DirectPawnRelation {
            def = Definitions.ExSpouse, otherPawn = witness });
        var owner = StargateOffworldTravelers.Current.GetDirectlyHeldThings();
        bool Unchanged() => StargateOffworldTravelers.All.Count() == 2
            && StargateOffworldTravelers.Contains(valid) && StargateOffworldTravelers.Contains(deceased)
            && valid.holdingOwner == owner && deceased.holdingOwner == owner && deceased.Dead
            && witness.playerSettings.Master == valid
            && Memories(witness)[0].otherPawn == valid && Memories(witness)[1].otherPawn == deceased
            && witness.relations.DirectRelations.Count == 2
            && witness.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == valid)
            && witness.relations.DirectRelations.Any(row => row.def == Definitions.Parent && row.otherPawn == deceased)
            && valid.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == witness)
            && validArrival.relations.DirectRelations.Single().def == Definitions.ExSpouse
            && validArrival.holdingOwner == null && livingSnapshot.holdingOwner == null;
        Check(Rejected(() => StargateOffworldTravelers.Current.Reconcile(new[] { validArrival, livingSnapshot }))
            && Unchanged(),
            "dead retained identity rejects whole batch before romance, memories, masters, direct references or ownership mutate");
        var document = new System.Xml.XmlDocument();
        document.LoadXml("<Stargate><things><li><healthTracker><hediffSet><hediffs>"
            + "<li><travelerId>valid-before-dead</travelerId></li>"
            + "<li><travelerId>deceased-retained</travelerId></li>"
            + "</hediffs></hediffSet></healthTracker></li></things></Stargate>");
        Check(Rejected(() => StargateOffworldTravelers.ValidateInboundDocument(document)) && Unchanged(),
            "XML preflight rejects dead retained identity without mutating the batch or deceased record");
        Find.World = new World();
        PawnsFinder.Set();
    }

    private static void RomanceAuthority()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        Pawn resident = Traveler(9900, "resident-romance");
        Pawn residentPartner = Traveler(9901, "resident-partner");
        resident.relations.AddDirectRelation(Definitions.Spouse, residentPartner);
        PawnsFinder.Set(resident, residentPartner);
        Pawn unrelatedImport = Traveler(9900, "unrelated-import");
        unrelatedImport.relations.DirectRelations.Add(new DirectPawnRelation {
            def = Definitions.ExSpouse, otherPawn = residentPartner });
        StargateOffworldTravelers.Current.Reconcile(new[] { unrelatedImport });
        Check(resident.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == residentPartner),
            "untracked import cannot override unrelated resident romance through colliding numeric IDs");
        // Exercise both direct incoming divorce and snapshot-only pending
        // divorce (the other endpoint may not have loaded during transport).
        foreach (bool directDivorce in new[] { true, false })
        {
            Find.World = new World();
            Find.WorldPawns.Clear();
            Pawn retained = Traveler(10000, "away-divorce");
            Pawn oldPartner = Traveler(10001, "old-partner");
            Pawn newPartner = Traveler(10002, "new-partner");
            Pawn additionalPartner = Traveler(10003, "additional-partner");
            Pawn historical = Traveler(10004, "historical-partner");
            retained.relations.AddDirectRelation(Definitions.Spouse, oldPartner);
            // An unchanged second marriage is valid in polygamous scenarios.
            retained.relations.AddDirectRelation(Definitions.Spouse, additionalPartner);
            PawnsFinder.Set(oldPartner, newPartner, additionalPartner, historical);
            StargateOffworldTravelers.Current.Retain(retained);
            Pawn returned = Traveler(11000, "away-divorce");
            var implant = StargateTravelIdentity.GetImplant(returned);
            if (directDivorce)
                returned.relations.DirectRelations.Add(new DirectPawnRelation {
                    def = Definitions.ExSpouse, otherPawn = oldPartner, startTicks = 200 });
            implant.relationships.Add(new StargateRelation(11000, 10001, "ExSpouse") { startTicks = 200 });
            implant.relationships.Add(new StargateRelation(10001, 11000, "ExSpouse") { startTicks = 201 });
            implant.relationships.Add(new StargateRelation(11000, 10001, "Spouse") { resolved = true });
            implant.relationships.Add(new StargateRelation(11000, 10004, "Spouse") { resolved = true });
            returned.relations.DirectRelations.Add(new DirectPawnRelation {
                def = Definitions.Spouse, otherPawn = newPartner, startTicks = 300 });
            implant.relationships.Add(new StargateRelation(11000, 10002, "Spouse") { startTicks = 300 });
            StargateOffworldTravelers.Current.Reconcile(new[] { returned });
            var lookup = StargateRelationshipService.BuildLookup(new[] { returned });
            StargateRelationshipService.RestoreAll(returned, lookup);
            Check(!returned.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == oldPartner)
                && !oldPartner.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == returned)
                && returned.relations.DirectRelations.Any(row => row.def == Definitions.ExSpouse && row.otherPawn == oldPartner)
                && oldPartner.relations.DirectRelations.Any(row => row.def == Definitions.ExSpouse && row.otherPawn == returned),
                "incoming divorce overrides retained marriage in both directions (direct=" + directDivorce + ")");
            Check(returned.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == newPartner)
                && returned.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == additionalPartner),
                "away-period remarriage and unrelated legitimate polygamy survive reconciliation");
            Check(!returned.relations.DirectRelations.Any(row => row.otherPawn == historical),
                "resolved historical romance snapshot is not active relationship evidence");
            Check(!implant.relationships.Any(row => row.relationship == "Spouse"
                    && ((row.ownerId == 11000 && row.otherId == 10001) || (row.ownerId == 10001 && row.otherId == 11000))),
                "obsolete retained spouse snapshot cannot return on later restoration");
            StargateRelationshipService.RestoreAll(returned, lookup);
            Check(!returned.relations.DirectRelations.Any(row => row.def == Definitions.Spouse && row.otherPawn == oldPartner),
                "repeat restore cannot resurrect ended marriage");
        }
        Find.World = new World();
        Find.WorldPawns.Clear();
        PawnsFinder.Set();
    }
}
