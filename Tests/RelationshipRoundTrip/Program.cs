using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using Verse;

if (args.Contains("--identity-reconciliation"))
{
    IdentityReconciliationTests.Run();
    return;
}

if (args.Contains("--biocode-return"))
{
    BiocodeReturnTests.Run();
    return;
}

if (args.Contains("--non-pawn-remap"))
{
    NonPawnThingIdRemapTests.Run();
    return;
}

IdentityReconciliationTests.Run();

static void Check(bool ok, string message)
{
    if (!ok)
    {
        throw new Exception("FAIL: " + message);
    }

    Console.WriteLine("PASS: " + message);
}

static Pawn MakePawn(
    int id,
    string first,
    string nick,
    string last,
    long birth = -100,
    string childhood = "Childhood",
    string adulthood = "Adulthood")
{
    var pawn = new Pawn
    {
        thingIDNumber = id,
        gender = Gender.Male,
        def = Definitions.Human,
        kindDef = Definitions.Colonist,
        Name = new NameTriple(first, nick, last)
    };
    pawn.ageTracker.BirthAbsTicks = birth;
    pawn.story.Childhood = childhood;
    pawn.story.Adulthood = adulthood;
    return pawn;
}

static GateTravelerImplant AddImplant(Pawn pawn, string travelerId)
{
    var implant = new GateTravelerImplant { pawn = pawn, travelerId = travelerId };
    pawn.health.hediffSet.hediffs.Add(implant);
    return implant;
}

static List<StargateRelation> Snapshot(Pawn pawn, params Pawn[] world)
{
    return StargateRelationshipService.Capture(pawn, world);
}

static List<StargateRelation> CloneRows(IEnumerable<StargateRelation> rows)
{
    return rows.Select(row => row.Clone()).ToList();
}

static void ResetWorld(params Pawn[] alive)
{
    Find.WorldPawns.Clear();
    PawnsFinder.Set(alive);
}

static int CountRows(Pawn owner, PawnRelationDef def, Pawn other)
{
    return owner.relations.DirectRelations.Count(row => row.def == def && row.otherPawn == other);
}

static (Pawn Gage, Pawn OldTiberius, Pawn NewTiberius, GateTravelerImplant NewImplant) RoundTrip(
    bool travelerId = true,
    bool sameFingerprint = true,
    long? arrivalBirth = null)
{
    Pawn gage = MakePawn(72945, "Gage", "Gage", "Aparock");
    Pawn oldTiberius = MakePawn(733263, "Tiberius", "Came", "Came");
    GateTravelerImplant oldImplant = AddImplant(oldTiberius, travelerId ? "travel-1" : null);

    oldTiberius.relations.AddDirectRelation(Definitions.Spouse, gage);
    oldImplant.relationships = Snapshot(oldTiberius, oldTiberius, gage);

    // TransmitContents: the serialized copy is already in Stargate.xml; the
    // in-world object is destroyed and becomes a destroyed world-pawn record.
    oldTiberius.Spawned = false;
    oldTiberius.Destroyed = true;
    ResetWorld(gage);
    Find.WorldPawns.Add(oldTiberius);

    Pawn newTiberius = MakePawn(
        733263,
        "Tiberius",
        sameFingerprint ? "Came" : "Renamed",
        "Came",
        arrivalBirth ?? (sameFingerprint ? -100 : -999));
    GateTravelerImplant newImplant = AddImplant(newTiberius, travelerId ? "travel-1" : null);
    newImplant.relationships = CloneRows(oldImplant.relationships);

    return (gage, oldTiberius, newTiberius, newImplant);
}

// 1. Restore also repairs a proven stale endpoint when the caller missed
// arrival reconciliation, rather than adding an equivalent object row.
{
    var scenario = RoundTrip();

    foreach (StargateRelation row in scenario.NewImplant.relationships) row.resolved = true;
    // Simulate rows resolved against departure copies during load finalization.
    var lookup = StargateRelationshipService.BuildLookup(new[] { scenario.NewTiberius });
    StargateRelationshipService.RestoreAll(scenario.NewTiberius, lookup);

    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.OldTiberius) == 0,
        "restore fallback repoints proven destroyed departure endpoint");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "restore fallback uses the live spouse object");
    Check(scenario.Gage.relations.DirectRelations.Count(row => row.def == Definitions.Spouse) == 1,
        "restore fallback does not duplicate equivalent spouse objects");
}

// 2. Fixed path: the arrival recognises its own destroyed departure copy,
// retargets references, removes the ghost, and restores without duplicates.
{
    var scenario = RoundTrip();
    var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { scenario.NewTiberius });

    Check(remaps.Count == 0, "same traveller is not remapped");
    Check(!Find.WorldPawns.Contains(scenario.OldTiberius), "destroyed departure copy removed");
    Check(scenario.NewTiberius.thingIDNumber == 733263, "arrival keeps its ThingID");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "Gage's spouse row is retargeted to the live pawn");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.OldTiberius) == 0,
        "Gage has no row to the destroyed copy");

    var lookup = StargateRelationshipService.BuildLookup(new[] { scenario.NewTiberius });
    int restored = StargateRelationshipService.RestoreAll(scenario.NewTiberius, lookup);

    Check(restored == 0, "restore adds nothing after retargeting");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "exactly one spouse row survives on Gage");
    Check(CountRows(scenario.NewTiberius, Definitions.Spouse, scenario.Gage) == 1,
        "exactly one spouse row survives on the traveller");
}

// 3. Legacy record without travellerId still recognises the local departure
// copy by the complete birth/backstory fingerprint.
{
    var scenario = RoundTrip(travelerId: false);
    PawnThingIdClashPolicy.ResolveInboundClashes(new[] { scenario.NewTiberius });

    Check(!Find.WorldPawns.Contains(scenario.OldTiberius), "legacy destroyed copy removed");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "legacy spouse row retargeted");
}

// 3b. Legacy departure copies can have timeline-corrected birth ticks after a
// prior round trip. Same ThingID, race/kind/gender, backstory and implant still
// identify the local copy; BirthAbsTicks must not block the match.
{
    var scenario = RoundTrip(
        travelerId: false,
        arrivalBirth: -100 + 116_543_763);
    var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { scenario.NewTiberius });

    Check(remaps.Count == 0, "timeline-drifted legacy copy is not remapped");
    Check(!Find.WorldPawns.Contains(scenario.OldTiberius),
        "timeline-drifted legacy destroyed copy removed");
    Check(scenario.NewTiberius.thingIDNumber == 733263,
        "timeline-drifted legacy arrival keeps its ThingID");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "timeline-drifted legacy spouse row retargeted");
}

// 4. A genuinely different living pawn with the same numeric ID must not be
// deleted. The arrival gets a fresh ID instead.
{
    Pawn gage = MakePawn(72945, "Gage", "Gage", "Aparock");
    Pawn existing = MakePawn(733263, "Unrelated", "Other", "Person", -5000);
    ResetWorld(gage, existing);

    Pawn arrival = MakePawn(733263, "Tiberius", "Came", "Came");
    AddImplant(arrival, "travel-2");
    var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { arrival });

    Check(remaps.Count == 1, "living collision is remapped");
    Check(arrival.thingIDNumber != 733263, "arrival receives a fresh ID");
    Check(PawnsFinder.All_AliveOrDead.Contains(existing), "living pawn is preserved");
    Check(arrival.Name.ToStringFull.StartsWith("[dupe]"), "arrival is marked as a duplicate");
}

// 5. Two destroyed records claiming the same traveller are ambiguous. Do not
// delete either; remap the arrival and leave the evidence for review.
{
    Pawn gage = MakePawn(72945, "Gage", "Gage", "Aparock");
    Pawn first = MakePawn(733263, "Tiberius", "Came", "Came");
    Pawn second = MakePawn(733263, "Tiberius", "Came", "Came");
    AddImplant(first, "travel-ambiguous");
    AddImplant(second, "travel-ambiguous");
    first.Destroyed = true;
    second.Destroyed = true;
    ResetWorld(gage);
    Find.WorldPawns.Add(first);
    Find.WorldPawns.Add(second);

    Pawn arrival = MakePawn(733263, "Tiberius", "Came", "Came");
    AddImplant(arrival, "travel-ambiguous");
    var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { arrival });

    Check(remaps.Count == 1, "ambiguous stale copies force a fresh arrival ID");
    Check(Find.WorldPawns.Contains(first) && Find.WorldPawns.Contains(second),
        "ambiguous destroyed records are retained");
}

// 6. Exact duplicate direct rows are normalised without touching distinct
// Parent targets.
{
    Pawn parent = MakePawn(1, "Parent", "P", "One");
    Pawn otherParent = MakePawn(2, "Other", "O", "Two");
    Pawn child = MakePawn(3, "Child", "C", "Three");
    ResetWorld(parent, otherParent, child);

    child.relations.AddDirectRelation(Definitions.Parent, parent);
    child.relations.DirectRelations.Add(new DirectPawnRelation
    {
        def = Definitions.Parent,
        otherPawn = parent,
        startTicks = 50
    });
    child.relations.AddDirectRelation(Definitions.Parent, otherParent);

    StargateRelationshipService.RepairAllDirectRelations();

    Check(CountRows(child, Definitions.Parent, parent) == 1, "duplicate Parent row removed");
    Check(CountRows(child, Definitions.Parent, otherParent) == 1, "distinct Parent row preserved");
}

// 7. Legacy split migration: destroyed 733263 + live 3675077 with the same
// complete fingerprint are merged into the live pawn.
{
    Pawn gage = MakePawn(72945, "Gage", "Gage", "Aparock");
    Pawn oldTiberius = MakePawn(733263, "Tiberius", "Came", "Came");
    Pawn liveTiberius = MakePawn(3675077, "Tiberius", "Tiberius", "Came");
    AddImplant(oldTiberius, null);
    AddImplant(liveTiberius, null);

    oldTiberius.relations.AddDirectRelation(Definitions.Spouse, gage);
    oldTiberius.Spawned = false;
    oldTiberius.Destroyed = true;
    ResetWorld(gage, liveTiberius);
    Find.WorldPawns.Add(oldTiberius);

    int migrated = StargateRelationshipService.MigrateLegacySplitRecords();

    Check(migrated == 1, "one legacy split record migrated");
    Check(!Find.WorldPawns.Contains(oldTiberius), "legacy destroyed record removed");
    Check(CountRows(gage, Definitions.Spouse, liveTiberius) == 1, "spouse row moved to live ID");
    Check(CountRows(gage, Definitions.Spouse, oldTiberius) == 0, "no spouse row remains on old ID");
}

// Dead archive: exact identity, existing destroyed-dead destination wins,
// missing dead is registered once, living archive entries are never fabricated dead.
{
    Pawn traveler = MakePawn(800, "Child", "Child", "Family");
    Pawn dead = MakePawn(801, "Antonina", "Same", "Family");
    dead.Dead = true;
    dead.Destroyed = true;
    Pawn namesake = MakePawn(802, "Antonina", "Same", "Family");
    namesake.Dead = true;
    var implant = AddImplant(traveler, "archive-test");
    implant.deadPawns.Add(new StargateDeadPawn { thingId = dead.ThingID, fullName = dead.Name.ToStringFull });
    implant.relationships.Add(new StargateRelation(800, 801, "Parent") { startTicks = 765432 });
    ResetWorld(traveler, namesake);
    Find.WorldPawns.Add(dead);
    Check(StargateDeadPawnArchive.Collect(new Thing[] { traveler }).Single() == dead,
        "archive collects exact ID despite same names and destroyed-dead state");
    Pawn archivedCopy = MakePawn(801, "Renamed", "Archive", "Family");
    archivedCopy.Dead = true;
    StargateDeadPawnArchive.Register(new[] { archivedCopy });
    Check(!Find.WorldPawns.Contains(archivedCopy), "existing destination dead object wins");
    StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup());
    Check(CountRows(traveler, Definitions.Parent, dead) == 1,
        "Antonina regression: destroyed-dead endpoint restores by ID");
    Check(traveler.relations.DirectRelations.Single().startTicks == 765432, "snapshot startTicks restored");
    Check(StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup()) == 0,
        "dead restoration is idempotent");
    ResetWorld(traveler);
    StargateDeadPawnArchive.Register(new[] { archivedCopy, archivedCopy, namesake, MakePawn(803, "Living", "Living", "Missing") });
    Check(Find.WorldPawns.AllPawnsAliveOrDead.Count == 2 && Find.WorldPawns.Contains(archivedCopy),
        "absent dead registered once; living archive entry rejected");
    Check(!archivedCopy.Spawned, "archived dead not spawned as traveler");
    traveler.relations.DirectRelations.Clear();
    implant.relationships[0].resolved = false;
    StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup());
    Check(CountRows(traveler, Definitions.Parent, archivedCopy) == 1,
        "missing destination dead endpoint restores using registered archive");

    // Dead archive also collects dead relatives referenced solely by carried travelers.
    Pawn carrier = MakePawn(804, "Carrier", "Carrier", "Team");
    AddImplant(carrier, "carrier-archive-test");
    Pawn carried = MakePawn(805, "Carried", "Carried", "Family");
    Pawn carriedDeadRelative = MakePawn(806, "Grandparent", "Grandparent", "Family");
    carriedDeadRelative.Dead = true;
    var carriedImplant = AddImplant(carried, "carried-archive-test");
    carriedImplant.deadPawns.Add(new StargateDeadPawn
    {
        thingId = carriedDeadRelative.ThingID,
        fullName = carriedDeadRelative.Name.ToStringFull
    });
    carriedImplant.relationships.Add(new StargateRelation(805, 806, "Parent") { startTicks = 654321 });
    carrier.carryTracker = new Pawn_CarryTracker { CarriedThing = carried };
    ResetWorld(carrier, carried);
    Find.WorldPawns.Add(carriedDeadRelative);
    Check(StargateDeadPawnArchive.Collect(new Thing[] { carrier }).Single() == carriedDeadRelative,
        "archive collects dead relatives referenced solely by carried travelers");
}
// Missing living endpoints survive repeated departures; once resolved, a
// relationship deliberately removed during play is not revived from memory.
{
    Pawn traveler = MakePawn(810, "Traveler", "Traveler", "Family");
    Pawn absent = MakePawn(811, "Living", "Living", "Elsewhere");
    var implant = AddImplant(traveler, "pending-test");
    traveler.relations.AddDirectRelation(Definitions.Parent, absent);
    traveler.relations.DirectRelations[0].startTicks = 456789;
    implant.relationships = Snapshot(traveler, traveler, absent);
    Check(implant.relationships.Single().Clone().startTicks == 456789, "capture and clone preserve startTicks");
    traveler.relations.DirectRelations.Clear();
    ResetWorld(traveler);
    for (int i = 0; i < 3; i++)
    {
        Check(StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup()) == 0,
            "missing living endpoint stays unresolved");
        implant.relationships = StargateRelationshipService.CaptureDeparture(traveler, new[] { traveler }, implant.relationships);
        Check(implant.relationships.Count == 1 && implant.relationships[0].startTicks == 456789,
            "unresolved snapshot survives repeated departure");
    }
    Check(Find.WorldPawns.AllPawnsAliveOrDead.Count == 0, "missing living pawn not manufactured");
    StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup(new[] { absent }));
    traveler.relations.DirectRelations.Clear();
    implant.relationships = StargateRelationshipService.CaptureDeparture(traveler, new[] { traveler, absent }, implant.relationships);
    Check(implant.relationships.Count == 0, "resolved then removed relationship is not resurrected");
}
// Rehydrating multiple historical spouses must never call vanilla social-event
// insertion (whose romance workers can convert Spouse into ExSpouse).
{
    Pawn traveler = MakePawn(820, "Traveler", "Traveler", "Family");
    Pawn first = MakePawn(821, "Same", "Same", "Name");
    Pawn second = MakePawn(822, "Same", "Same", "Name");
    var implant = AddImplant(traveler, "romance-test");
    implant.relationships = new List<StargateRelation> {
        new(820, 821, "Spouse") { startTicks = 12 },
        new(820, 822, "Spouse") { startTicks = 34 },
        new(821, 820, "Spouse") { startTicks = 56 },
        new(820, 821, "ExSpouse") { startTicks = 7 }
    };
    ResetWorld(traveler, first, second);
    traveler.relations.DirectRelations.Add(new DirectPawnRelation
        { def = Definitions.Spouse, otherPawn = first, startTicks = 999 });
    Pawn_RelationsTracker.AddCalls = 0;
    StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup());
    Check(Pawn_RelationsTracker.AddCalls == 0, "restore never invokes romance lifecycle insertion");
    Check(traveler.relations.DirectRelations.First(row => row.otherPawn == first && row.def == Definitions.Spouse).startTicks == 12,
        "snapshot corrects a timestamp changed during load before restoration");
    Check(CountRows(traveler, Definitions.Spouse, first) == 1 && CountRows(traveler, Definitions.Spouse, second) == 1,
        "multiple spouse IDs preserved despite identical names");
    Check(CountRows(traveler, Definitions.ExSpouse, first) == 0 && traveler.relations.DirectRelations.Count == 2,
        "obsolete ExSpouse snapshot cannot conflict with current Spouse");
    Check(first.relations.DirectRelations.Single().startTicks == 56, "directed reciprocal timestamp preserved independently");
    Check(StargateRelationshipService.RestoreAll(traveler, StargateRelationshipService.BuildLookup()) == 0,
        "romance restoration idempotent");
    Check(new StargateRelation().startTicks == -1, "legacy snapshot has unknown timestamp sentinel");
}

// Legacy arrival must include unspawned co-travelers when retiring ghosts.
{
    Pawn ghost = MakePawn(1884832, "Brianna", "Briana", "Came");
    AddImplant(ghost, "briana");
    ghost.Destroyed = true;
    Pawn arrival = MakePawn(1884832, "Brianna", "Briana", "Came");
    var implant = AddImplant(arrival, "briana");
    Pawn lucy = MakePawn(1889145, "Lucy", "Lucy", "Came");
    Pawn belle = MakePawn(1884842, "Belle", "Belle", "Came");
    Pawn mother = MakePawn(643845, "Synadenos", "Synadenos", "Came");
    mother.Dead = true;
    Pawn father = MakePawn(4548562, "Tiberius", "Tiberius", "Came");
    lucy.relations.AddDirectRelation(Definitions.Parent, ghost);
    lucy.relations.AddDirectRelation(Definitions.Parent, arrival);
    lucy.needs.mood.thoughts.memories.Memories.Add(new Thought_Memory { otherPawn = ghost });
    lucy.playerSettings.Master = ghost;
    arrival.relations.AddDirectRelation(Definitions.Parent, ghost); // self-kinship artifact
    arrival.relations.AddDirectRelation(Definitions.Parent, mother);
    belle.relations.AddDirectRelation(Definitions.Parent, father);
    implant.relationships.Add(new StargateRelation(1884832, 4548562, "Parent") { resolved = true });
    ResetWorld(mother, father);
    Find.WorldPawns.Add(ghost);
    PawnThingIdClashPolicy.ResolveInboundClashes(new[] { arrival, lucy, belle });
    StargateRelationshipService.RestoreAll(arrival,
        StargateRelationshipService.BuildLookup(new[] { arrival, lucy, belle }));
    Check(CountRows(lucy, Definitions.Parent, arrival) == 1
        && CountRows(lucy, Definitions.Parent, ghost) == 0,
        "unspawned inbound daughter uses one canonical parent object");
    Check(lucy.needs.mood.thoughts.memories.Memories.Single().otherPawn == arrival
        && lucy.playerSettings.Master == arrival,
        "legacy inbound memories and masters canonicalize before ghost removal");
    Check(CountRows(arrival, Definitions.Parent, arrival) == 0,
        "retired own copy cannot produce self-kinship");
    Check(CountRows(arrival, Definitions.Parent, mother) == 1 && mother.Dead,
        "actual deceased mother is preserved");
    Check(CountRows(arrival, Definitions.Parent, father) == 1
        && belle.relations.DirectRelations.Any(row => row.otherPawn == father),
        "resolved snapshot restores shared canonical parent for implied siblings");
    Check(ghost.relations.DirectRelations.Count == 0 && !Find.WorldPawns.Contains(ghost),
        "retired copy cannot repopulate reverse references");
}

// Changed IDs and time-travel fingerprints are safe with persistent identity;
// names/backstories without that evidence must remain unresolved.
{
    Pawn live = MakePawn(910, "Brianna", "Briana", "Came", 39587060);
    AddImplant(live, "proven-briana");
    Pawn child = MakePawn(911, "Lucy", "Lucy", "Came");
    Pawn first = MakePawn(1178027, "Brianna", "Briana", "Came", 43656187);
    Pawn second = MakePawn(1543643, "Brianna", "Briana", "Came", 43072164);
    Pawn unproven = MakePawn(1632659, "Brianna", "Briana", "Came", 42351804);
    AddImplant(first, "proven-briana");
    AddImplant(second, "proven-briana");
    AddImplant(unproven, null);
    first.Destroyed = second.Destroyed = unproven.Destroyed = true;
    child.relations.AddDirectRelation(Definitions.Parent, first);
    child.relations.AddDirectRelation(Definitions.Parent, second);
    ResetWorld(live, child);
    Find.WorldPawns.Add(first); Find.WorldPawns.Add(second); Find.WorldPawns.Add(unproven);
    Check(StargateRelationshipService.MigrateLegacySplitRecords() == 2,
        "multiple changed-ID travel copies migrate only with proven identity");
    Check(CountRows(child, Definitions.Parent, live) == 1,
        "accumulated travel copies collapse to one family endpoint");
    Check(Find.WorldPawns.Contains(unproven),
        "drifted identity-less historical namesake remains unresolved");
}

// A real death is never a departure, even when an older living import has
// exactly the same traveler identity and birth fingerprint.
foreach (bool destroyed in new[] { false, true })
{
    Pawn dead = MakePawn(970, "Dead", "Dead", "Traveler");
    AddImplant(dead, "deceased-traveler");
    dead.Dead = true; dead.Destroyed = destroyed;
    Pawn child = MakePawn(971, "Child", "Child", "Family");
    child.relations.AddDirectRelation(Definitions.Parent, dead);
    Pawn incoming = MakePawn(970, "Dead", "Dead", "Traveler");
    AddImplant(incoming, "deceased-traveler");
    ResetWorld(child);
    Find.WorldPawns.Add(dead);
    var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { incoming });
    Check(remaps.Count == 1 && incoming.thingIDNumber != dead.thingIDNumber,
        "living snapshot colliding with real deceased pawn receives a separate ID");
    Check(Find.WorldPawns.Contains(dead) && dead.Dead
        && CountRows(child, Definitions.Parent, dead) == 1
        && CountRows(child, Definitions.Parent, incoming) == 0,
        "genuine deceased object and family references survive arrival without resurrection");
    PawnsFinder.Set(child, incoming);
    Check(StargateRelationshipService.MigrateLegacySplitRecords() == 0 && Find.WorldPawns.Contains(dead),
        "legacy migration never consumes medically dead traveler records");
}

// Duplicate groups share one index space. Removing an early group's rows
// must not shift later groups or remove unrelated relationships.
{
    Pawn owner = MakePawn(980, "Owner", "Owner", "Family");
    Pawn spouse = MakePawn(981, "Spouse", "Spouse", "Family");
    Pawn parent = MakePawn(982, "Parent", "Parent", "Family");
    Pawn unrelated = MakePawn(983, "Other", "Other", "Family");
    owner.relations.DirectRelations.AddRange(new[] {
        new DirectPawnRelation { def = Definitions.Spouse, otherPawn = spouse, startTicks = 10 },
        new DirectPawnRelation { def = Definitions.Parent, otherPawn = parent, startTicks = 20 },
        new DirectPawnRelation { def = Definitions.Spouse, otherPawn = spouse, startTicks = 30 },
        new DirectPawnRelation { def = Definitions.Parent, otherPawn = unrelated, startTicks = 40 },
        new DirectPawnRelation { def = Definitions.Parent, otherPawn = parent, startTicks = 50 },
        new DirectPawnRelation { def = Definitions.Spouse, otherPawn = spouse, startTicks = 60 }
    });
    spouse.relations.DirectRelations.AddRange(new[] {
        new DirectPawnRelation { def = Definitions.Spouse, otherPawn = owner },
        new DirectPawnRelation { def = Definitions.Spouse, otherPawn = owner }
    });
    ResetWorld(owner, spouse, parent, unrelated);
    StargateRelationshipService.RepairAllDirectRelations();
    Check(owner.relations.DirectRelations.Count == 3
        && CountRows(owner, Definitions.Spouse, spouse) == 1
        && CountRows(owner, Definitions.Parent, parent) == 1
        && CountRows(owner, Definitions.Parent, unrelated) == 1
        && owner.relations.DirectRelations.Single(row => row.otherPawn == unrelated).startTicks == 40,
        "interspersed duplicate groups deduplicate without shifting unrelated rows");
    Check(CountRows(spouse, Definitions.Spouse, owner) == 1,
        "duplicate cleanup preserves one reciprocal spouse half");
    StargateRelationshipService.RepairAllDirectRelations();
    Check(owner.relations.DirectRelations.Count == 3 && spouse.relations.DirectRelations.Count == 1,
        "multi-group duplicate cleanup is idempotent");
}

OffworldLifecycleTests.Run();
BiocodeReturnTests.Run();
NonPawnThingIdRemapTests.Run();
Console.WriteLine("Relationship round-trip regression harness passed.");

namespace BetterRimworlds.Stargate
{
    public class GateTravelerImplant : Hediff_Implant
    {
        public string travelerId;
        public List<StargateRelation> relationships = new List<StargateRelation>();
        public List<StargateDeadPawn> deadPawns = new List<StargateDeadPawn>();
    }
}

namespace RimWorld.Planet
{
    public enum PawnDiscardDecideMode { KeepForever }
}

namespace RimWorld
{
    public enum Gender
    {
        None,
        Male,
        Female
    }

    public class Def
    {
        public string defName;
    }

    public class ThingDef : Def
    {
        public bool HasThingIDNumber = true;
    }

    public class PawnKindDef : Def
    {
    }

    public class BackstoryDef : Def
    {
    }

    public class PawnRelationDef : Def
    {
        public bool implied;
        public bool reflexive;
    }

    public static class Definitions
    {
        public static readonly ThingDef Human = new ThingDef { defName = "Human" };
        public static readonly PawnKindDef Colonist = new PawnKindDef { defName = "Colonist" };
        public static readonly PawnRelationDef Spouse = new PawnRelationDef
        {
            defName = "Spouse",
            reflexive = true
        };
        public static readonly PawnRelationDef Fiance = new PawnRelationDef
        {
            defName = "Fiance",
            reflexive = true
        };
        public static readonly PawnRelationDef Parent = new PawnRelationDef
        {
            defName = "Parent"
        };
        public static readonly PawnRelationDef ExSpouse = new PawnRelationDef { defName = "ExSpouse", reflexive = true };

        static Definitions()
        {
            DefDatabase<PawnRelationDef>.Register(Spouse);
            DefDatabase<PawnRelationDef>.Register(Fiance);
            DefDatabase<PawnRelationDef>.Register(Parent);
            DefDatabase<PawnRelationDef>.Register(ExSpouse);
        }
    }

    public static class DefDatabase<T> where T : Def
    {
        private static readonly Dictionary<string, T> Defs = new Dictionary<string, T>();

        public static void Register(T def)
        {
            if (def?.defName != null)
            {
                Defs[def.defName] = def;
            }
        }

        public static T GetNamedSilentFail(string defName)
        {
            return defName != null && Defs.TryGetValue(defName, out T def) ? def : null;
        }
    }

    public static class PawnsFinder
    {
        private static Pawn[] all = Array.Empty<Pawn>();

        public static IEnumerable<Pawn> All_AliveOrDead => all;

        public static void Set(params Pawn[] pawns)
        {
            all = pawns ?? Array.Empty<Pawn>();
        }
    }
}

namespace Verse
{
    public interface IExposable
    {
        void ExposeData();
    }

    public enum LoadSaveMode
    {
        Inactive,
        Saving,
        LoadingVars
    }

    public static class Scribe
    {
        public static LoadSaveMode mode;
    }

    public static class Scribe_Values
    {
        public static void Look(ref bool value, string key, bool defaultValue = false) { }
        public static void Look(ref int value, string key, int defaultValue = 0)
        {
        }

        public static void Look(ref string value, string key, string defaultValue = null)
        {
        }
    }

    public class Name
    {
        public virtual string ToStringFull => string.Empty;
        public virtual string ToStringShort => string.Empty;
    }

    public class NameTriple : Name
    {
        public string First;
        public string Nick;
        public string Last;

        public NameTriple(string first, string nick, string last)
        {
            First = first;
            Nick = nick;
            Last = last;
        }

        public override string ToStringFull => $"{First} '{Nick}' {Last}";
        public override string ToStringShort => Nick;
    }

    public class NameSingle : Name
    {
        public string Name;

        public override string ToStringFull => Name;
        public override string ToStringShort => Name;
    }

    public class Thing : ILoadReferenceable
    {
        public int thingIDNumber;
        public bool Spawned;
        public ThingOwner holdingOwner;
        public RimWorld.ThingDef def;
        public void DeSpawn() => Spawned = false;

        public string ThingID =>
            def != null && !def.HasThingIDNumber
                ? def.defName
                : (def?.defName ?? GetType().Name) + thingIDNumber;

        public virtual string GetUniqueLoadID()
        {
            return "Thing_" + ThingID;
        }

        public string ToStringSafe()
        {
            return GetType().Name + thingIDNumber;
        }
    }

    public class AgeTracker
    {
        public long BirthAbsTicks;
    }

    public class StoryTracker
    {
        public object Childhood;
        public object Adulthood;
    }

    public class HediffDef : RimWorld.Def
    {
    }

    public class Hediff : ILoadReferenceable
    {
        public HediffDef def;
        public int loadID;
        public Pawn pawn;

        public virtual string GetUniqueLoadID()
        {
            return "Hediff_" + loadID;
        }
    }

    public class Hediff_Implant : Hediff
    {
    }

    public class HediffSet
    {
        public List<Hediff> hediffs = new List<Hediff>();
    }

    public class HealthTracker
    {
        public HediffSet hediffSet = new HediffSet();
    }

    public class DirectPawnRelation
    {
        public RimWorld.PawnRelationDef def;
        public Pawn otherPawn;
        public int startTicks;
    }

    public class Pawn_RelationsTracker
    {
        public static int AddCalls;
        private readonly Pawn pawn;
        private readonly HashSet<Pawn> pawnsWithDirectRelationsWithMe = new HashSet<Pawn>();

        public Pawn_RelationsTracker(Pawn pawn)
        {
            this.pawn = pawn;
        }

        public List<DirectPawnRelation> DirectRelations { get; } = new List<DirectPawnRelation>();

        public void AddDirectRelation(RimWorld.PawnRelationDef def, Pawn otherPawn)
        {
            AddCalls++;
            if (def == null || otherPawn == null || otherPawn == pawn)
            {
                return;
            }

            if (DirectRelations.Any(row => row.def == def && row.otherPawn == otherPawn))
            {
                return;
            }

            int startTicks = 100;
            DirectRelations.Add(new DirectPawnRelation
            {
                def = def,
                otherPawn = otherPawn,
                startTicks = startTicks
            });
            otherPawn.relations.pawnsWithDirectRelationsWithMe.Add(pawn);

            if (def.reflexive)
            {
                otherPawn.relations.DirectRelations.Add(new DirectPawnRelation
                {
                    def = def,
                    otherPawn = pawn,
                    startTicks = startTicks
                });
                pawnsWithDirectRelationsWithMe.Add(otherPawn);
            }

            GainedOrLostDirectRelation();
            otherPawn.relations.GainedOrLostDirectRelation();
        }

        private void GainedOrLostDirectRelation()
        {
        }
    }

    public class Pawn : Thing, IVerbOwner
    {
        public new string ThingID => (def?.defName ?? "Human") + thingIDNumber;
        public bool Dead;
        public bool Destroyed;
        public bool Discarded;
        public RimWorld.Gender gender;
        public Name Name;
        public RimWorld.PawnKindDef kindDef;
        public AgeTracker ageTracker = new AgeTracker();
        public StoryTracker story = new StoryTracker();
        public HealthTracker health = new HealthTracker();
        public Pawn_RelationsTracker relations;
        public RaceProperties RaceProps = new RaceProperties { Humanlike = true };
        public Pawn_PlayerSettings playerSettings = new Pawn_PlayerSettings();
        public NeedsTracker needs = new NeedsTracker();
        public Pawn_ApparelTracker apparel;
        public Pawn_EquipmentTracker equipment;
        public Pawn_InventoryTracker inventory;
        public Pawn_CarryTracker carryTracker;
        public RimWorld.Pawn_GeneTracker genes;
        public VerbTracker verbTracker;

        public VerbTracker VerbTracker => verbTracker;

        public string UniqueVerbOwnerID() => GetUniqueLoadID();

        public Pawn()
        {
            relations = new Pawn_RelationsTracker(this);
        }

        public string LabelShortCap => Name?.ToStringShort ?? ("Pawn" + thingIDNumber);
    }

    public class WorldPawns
    {
        private readonly List<Pawn> pawns = new List<Pawn>();

        public List<Pawn> AllPawnsAliveOrDead => pawns;

        public List<Pawn> AllPawnsDead => pawns;

        public void Add(Pawn pawn)
        {
            if (pawn != null && !pawns.Contains(pawn))
            {
                pawns.Add(pawn);
            }
        }
        public void PassToWorld(Pawn pawn, RimWorld.Planet.PawnDiscardDecideMode mode) => Add(pawn);

        public bool Contains(Pawn pawn)
        {
            return pawn != null && pawns.Contains(pawn);
        }

        public void RemovePawn(Pawn pawn)
        {
            pawns.Remove(pawn);
        }

        public void Clear()
        {
            pawns.Clear();
        }
    }

    public class UniqueIDsManager
    {
        private int next = 100000;
        private int nextHediffID = 200000;
        private int nextGeneID = 300000;

        public void SetNextThingId(int value)
        {
            next = value;
        }

        public void SetNextHediffId(int value)
        {
            nextHediffID = value;
        }

        public int GetNextThingID()
        {
            return next++;
        }

        public int GetNextHediffID()
        {
            return nextHediffID++;
        }

        public int GetNextGeneID()
        {
            return nextGeneID++;
        }
    }

    public class ListerThings
    {
        public List<Thing> AllThings = new List<Thing>();
    }

    public class Map
    {
        public ListerThings listerThings = new ListerThings();
    }

    public static class Find
    {
        public static RimWorld.Planet.World World = new RimWorld.Planet.World();
        public static WorldPawns WorldPawns = new WorldPawns();
        public static UniqueIDsManager UniqueIDsManager = new UniqueIDsManager();
        public static List<Map> Maps = new List<Map>();
    }

    public static class Log
    {
        public static void Warning(string message)
        {
        }

        public static void Error(string message)
        {
        }

        public static void Message(string message)
        {
        }
    }
}
