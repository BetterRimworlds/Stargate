using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Services;
using BetterRimworlds.Stargate.Saving;
using RimWorld;
using Verse;

// Dependency-free executable tests of the production merge and reciprocal guard.
// The small doubles below deliberately do not simulate the rest of RimWorld.
static StargateRelation R(int id, string def) => new() { pawnID = id, relationship = def };
static void Equal(IEnumerable<StargateRelation> actual, params StargateRelation[] expected)
{
    string Key(StargateRelation r) => $"{r.pawnID}:{r.relationship}";
    if (!actual.Select(Key).Order().SequenceEqual(expected.Select(Key).Order()))
        throw new Exception("Unexpected relationship snapshot");
}

var spouse = R(2, "Spouse");
var ex = R(2, "ExSpouse");
Equal(StargateRelationshipSnapshot.Merge(new[] { spouse }, new[] { ex }), ex);
Equal(StargateRelationshipSnapshot.Merge(new[] { spouse, ex }, new[] { ex }), ex);
Equal(StargateRelationshipSnapshot.Merge(new[] { spouse }, Array.Empty<StargateRelation>()), spouse);
Equal(StargateRelationshipSnapshot.Merge(new[] { R(2, "Parent"), R(3, "Parent") },
    new[] { R(2, "Parent") }), R(2, "Parent"), R(3, "Parent"));
Equal(StargateRelationshipSnapshot.Merge(new[] { spouse, R(3, "Spouse"), R(2, "Parent") },
    new[] { ex }), ex, R(3, "Spouse"), R(2, "Parent"));
Equal(StargateRelationshipSnapshot.Merge(new[] { ex }, new[] { spouse }), spouse);
Equal(StargateRelationshipSnapshot.Merge(new[] { R(2, "Lover"), R(2, "Fiance") },
    new[] { R(2, "ExLover") }), R(2, "ExLover"));
Equal(StargateRelationshipSnapshot.Merge(new[] { R(2, "ExSpouse") },
    new[] { R(2, "Lover") }), R(2, "ExSpouse"), R(2, "Lover"));
Equal(StargateRelationshipSnapshot.Merge(new[] { R(2, "CustomRelation") },
    new[] { ex }), R(2, "CustomRelation"), ex);

foreach (bool reverse in new[] { false, true })
{
    var a = new Pawn();
    var b = new Pawn();
    // Only A has resolved live divorce evidence. B is just rematerialized.
    a.relations.DirectRelations.Add(new() { otherPawn = b, def = new() { defName = "ExSpouse" } });
    var snapshots = new Dictionary<Pawn, List<StargateRelation>>
    {
        [a] = new() { R(2, "Spouse") },
        [b] = new() { R(1, "Spouse") }
    };
    foreach (var pawn in reverse ? new[] { b, a } : new[] { a, b })
    {
        var other = pawn == a ? b : a;
        var live = pawn.relations.DirectRelations.Select(r => R(pawn == a ? 2 : 1, r.def.defName));
        snapshots[pawn] = StargateRelationshipSnapshot.Merge(snapshots[pawn], live);
        foreach (var relation in snapshots[pawn].ToList())
        {
            if (StargateRelationshipSnapshot.HasConflictingLiveRelation(pawn, other, relation.relationship))
                snapshots[pawn].Remove(relation);
            else if (!pawn.relations.DirectRelations.Any(r => r.otherPawn == other && r.def.defName == relation.relationship))
            {
                // Vanilla AddDirectRelation propagates reflexive relations.
                pawn.relations.DirectRelations.Add(new() { otherPawn = other, def = new() { defName = relation.relationship } });
                other.relations.DirectRelations.Add(new() { otherPawn = pawn, def = new() { defName = relation.relationship } });
            }
        }
    }
    if (snapshots.Values.SelectMany(r => r).Any(r => r.relationship == "Spouse")
        || new[] { a, b }.Any(p => p.relations.DirectRelations.Any(r => r.def.defName == "Spouse")))
        throw new Exception("Reciprocal snapshot resurrected marriage");
}
Console.WriteLine("Passed 9 merge cases and both reciprocal rebuild orders.");

static NameTriple N(string first, string nick, string last) => new(first, nick, last);
static Pawn P(int id, Gender gender, Name name) => new() { thingIDNumber = id, gender = gender, Name = name };
static Pawn S(Pawn pawn, string childhood, string adulthood)
{
    pawn.story.Childhood = new BackstoryDef { defName = childhood };
    pawn.story.Adulthood = new BackstoryDef { defName = adulthood };
    return pawn;
}
static Pawn B(Pawn pawn, long birthTicks)
{
    pawn.ageTracker.BirthAbsTicks = birthTicks;
    return pawn;
}

// A rename across a transit must not create a second identity. Both observations
// below come from the 2026-08-31 save.
var oldTiberius = B(S(P(733263, Gender.Male, N("Tiberius", "Came", "Came")),
    "Pyromaniac18", "LivestockFarmer8"), -10306251053);
var liveTiberius = B(S(P(3675077, Gender.Male, N("Tiberius", "Tiberius", "Came")),
    "Pyromaniac18", "LivestockFarmer8"), -10306251053);
if (!StargatePawnIdentity.SameRecord(oldTiberius, liveTiberius)
    || !StargatePawnIdentity.SamePerson(oldTiberius, liveTiberius))
    throw new Exception("A nickname change must not split one traveller into two identities");

var oldTsao = B(S(P(634046, Gender.Female, N("Gin", "Tsao", "Tsao Mao")),
    "StoryWriter67", "Logger95"), -62953312);
var liveTsao = B(S(P(3675078, Gender.Female, N("Tsao", "Tsao", "Mao")),
    "StoryWriter67", "Logger95"), -62953312);
if (!StargatePawnIdentity.SameRecord(oldTsao, liveTsao)
    || !StargatePawnIdentity.SamePerson(oldTsao, liveTsao))
    throw new Exception("A given-name and surname change must not split one traveller into two identities");

// Unrelated colonists can share a backstory pair. The save's Fredrik records
// also differ in surname and birth tick, and merging them loses a person.
var freFredrikWorld = B(S(P(12666, Gender.Female, N("Fredrik", "Fredrik", "Aparock")),
    "StoryWriter67", "AnimalFarmer21"), -280331543);
var fredrikMap = B(S(P(3226852, Gender.Female, N("Fredrik", "Fredrik", "Lindberg")),
    "StoryWriter67", "AnimalFarmer21"), -281615405);
if (StargatePawnIdentity.SameRecord(freFredrikWorld, fredrikMap)
    || StargatePawnIdentity.SamePerson(freFredrikWorld, fredrikMap))
    throw new Exception("Same backstory and different birth ticks must stay distinct");

// Same display name is not identity. The save contains same-named Heylen and
// Daniel records whose backstories differ.
var heylenMap = B(S(P(1080830, Gender.Female, N("Heylen", "Sass", "Came")),
    "ColonyChild59", "Colonist97"), 27402674);
var heylenWorld = B(S(P(760900, Gender.Female, N("Heylen", "Sass", "Came")),
    "Child27", null), 28500141);
if (StargatePawnIdentity.SameRecord(heylenMap, heylenWorld)
    || StargatePawnIdentity.SamePerson(heylenMap, heylenWorld))
    throw new Exception("Matching names with different backstories must stay distinct");

// Without story data the resolver keeps the previous ID/name behaviour.
if (StargatePawnIdentity.SamePerson(
        P(1, Gender.Female, N("A", "A", "One")), P(2, Gender.Female, N("A", "A", "One"))))
    throw new Exception("Fingerprint identity must be evidence based, not an unconditional match");

var renamed = new StargateRelation { pawnID = 11, pawnGender = Gender.Female, pawnName = N("Tiffany", "Tiff", "Oldname") };
if (!StargatePawnIdentity.Matches(P(11, Gender.Female, N("Tiffany", "Tiff", "Newname")), renamed))
    throw new Exception("A verified ID with the same first and nick should survive a surname change");
if (StargatePawnIdentity.Matches(P(11, Gender.Male, N("Tiffany", "Tiff", "Newname")), renamed))
    throw new Exception("A gender mismatch must not resolve a reused ID");
if (StargatePawnIdentity.Matches(P(11, Gender.Female, N("Danny", "Dan", "Newname")), renamed))
    throw new Exception("A first or nick mismatch must not resolve a reused ID");
if (StargatePawnIdentity.Matches(P(12, Gender.Female, N("Tiffany", "Tiff", "Newname")), renamed.pawnID, renamed))
    throw new Exception("Name similarity alone must not merge a distinct ID");

var distinctDanny = new StargateRelation { pawnID = 12, pawnGender = Gender.Male, pawnName = N("Danny", "Dan", "Other") };
if (!StargatePawnIdentity.Matches(P(12, Gender.Male, N("Danny", "Dan", "Different")), distinctDanny.pawnID, distinctDanny)
    || StargatePawnIdentity.Matches(P(12, Gender.Male, N("Danny", "Dan", "Other")), renamed.pawnID, renamed))
    throw new Exception("Distinct same-name records must retain their own snapshot identity");
var remapped = new StargateRelation { pawnID = 21, pawnName = N("Missing", "M", "Pawn") };

var returning = P(44, Gender.Female, N("Tiffany", "Tiff", "Married"));
var formerGhost = P(44, Gender.Female, N("Tiffany", "Tiff", "Oldname"));
if (!StargatePawnIdentity.SameRecord(returning, formerGhost)
    || StargatePawnIdentity.SameRecord(
        P(44, Gender.Female, N("Other", "O", "Married")),
        P(44, Gender.Female, N("Tiffany", "Tiff", "Unrelated")))
    || StargatePawnIdentity.SameRecord(
        returning, P(45, Gender.Female, N("Tiffany", "Tiff", "Oldname"))))
    throw new Exception("Same-record identity must tolerate only same-ID surname changes");
if (StargatePawnIdentity.SameRecord(
        returning, P(44, Gender.Male, N("Tiffany", "Tiff", "Oldname"))))
    throw new Exception("A same-ID gender mismatch must not identify the returning record");

var oldSurnameRelation = new StargateRelation { pawnID = 72, pawnGender = Gender.Female,
    pawnName = N("Tiffany", "Tiff", "Oldname") };
var surnameRemap = new StargateLoadIdRemapper.PawnIdRemap(
    72, 1072, N("Tiffany", "Tiff", "Newname"), Gender.Female);
if (StargateLoadIdRemapper.ApplyPawnIdRemapsToRelationships(
        new[] { oldSurnameRelation }, new[] { surnameRemap }) != 1
    || oldSurnameRelation.pawnID != 1072)
    throw new Exception("A remapped relationship should follow a surname-tolerant identity match");

var ambiguousRelation = new StargateRelation { pawnID = 73, pawnGender = Gender.Female,
    pawnName = N("Tiffany", "Tiff", "Snapshot") };
var ambiguousRemaps = new[] {
    new StargateLoadIdRemapper.PawnIdRemap(73, 1073, N("Tiffany", "Tiff", "One"), Gender.Female),
    new StargateLoadIdRemapper.PawnIdRemap(73, 2073, N("Tiffany", "Tiff", "Two"), Gender.Female)
};
if (StargateLoadIdRemapper.ApplyPawnIdRemapsToRelationships(
        new[] { ambiguousRelation }, ambiguousRemaps) != 0
    || ambiguousRelation.pawnID != 73)
    throw new Exception("Ambiguous surname-tolerant remaps must not choose arbitrarily");

var exactRelation = new StargateRelation { pawnID = 74, pawnGender = Gender.Female,
    pawnName = N("Tiffany", "Tiff", "Exact") };
var exactRemaps = new[] {
    new StargateLoadIdRemapper.PawnIdRemap(74, 1074, N("Tiffany", "Tiff", "Other"), Gender.Female),
    new StargateLoadIdRemapper.PawnIdRemap(74, 2074, N("Tiffany", "Tiff", "Exact"), Gender.Female)
};
if (StargateLoadIdRemapper.ApplyPawnIdRemapsToRelationships(
        new[] { exactRelation }, exactRemaps) != 1
    || exactRelation.pawnID != 2074)
    throw new Exception("A unique exact name must win over a surname-tolerant remap candidate");

StargatePawnIdentity.PersistResolvedId(remapped, 901);
StargatePawnIdentity.PersistResolvedId(remapped, 901);
var generatedPlaceholder = P(901, Gender.None, remapped.pawnName);
var unrelatedOriginal = P(21, Gender.None, N("Unrelated", "U", "Pawn"));
var recordsById = new Dictionary<int, Pawn>
{
    [generatedPlaceholder.thingIDNumber] = generatedPlaceholder,
    [unrelatedOriginal.thingIDNumber] = unrelatedOriginal
};
if (remapped.pawnID != 901
    || !recordsById.TryGetValue(remapped.pawnID, out Pawn resolvedPlaceholder)
    || resolvedPlaceholder != generatedPlaceholder
    || resolvedPlaceholder == unrelatedOriginal)
    throw new Exception("A generated placeholder ID must remain stable and resolve the generated pawn");
var relationA = P(31, Gender.Female, N("A", "A", "One"));
var relationB = P(32, Gender.Male, N("B", "B", "Two"));
var symmetricDef = new PawnRelationDef { defName = "Lover", reflexive = true };
relationB.relations.DirectRelations.Add(new DirectPawnRelation
{
    def = symmetricDef,
    otherPawn = relationA,
    startTicks = 777
});
if (!StargatePawnRelationRepair.Ensure(relationA, relationB, symmetricDef)
    || relationA.relations.DirectRelations.Count != 1
    || relationB.relations.DirectRelations.Count != 1
    || relationA.relations.DirectRelations[0].startTicks != 777
    || relationA.relations.BackReferencesCount != 1
    || relationB.relations.BackReferencesCount != 1
    || relationA.relations.CacheRefreshCount != 1
    || relationB.relations.CacheRefreshCount != 1
    || StargatePawnRelationRepair.Ensure(relationA, relationB, symmetricDef)
    || relationA.relations.DirectRelations.Count != 1
    || relationB.relations.DirectRelations.Count != 1
    || relationA.relations.CacheRefreshCount != 1
    || relationB.relations.CacheRefreshCount != 1)
    throw new Exception("Restoring an asymmetric relation must preserve the existing reverse edge and timestamp");
Console.WriteLine("Passed resolver identity cases for renames, mismatches, and duplicate names.");

var owner = P(100, Gender.Female, N("Owner", "Owner", "One"));
var petA = P(101, Gender.Female, N("Pet", "Pet", "A"));
var petB = P(102, Gender.Male, N("Pet", "Pet", "B"));
var unrelated = P(103, Gender.Female, N("Other", "Other", "One"));
var bond = new PawnRelationDef { defName = "Bond", reflexive = true };
petA.relations.DirectRelations.Add(new() { def = bond, otherPawn = owner });
petB.relations.DirectRelations.Add(new() { def = bond, otherPawn = owner });
unrelated.relations.DirectRelations.Add(new() { def = new PawnRelationDef { defName = "Parent" }, otherPawn = owner });
var captured = StargateRelationshipSnapshot.Capture(owner, new[] { owner, petA, petB, unrelated });
if (captured.Count(r => r.relationship == "Bond") != 2
    || captured.Any(r => r.pawnID == owner.thingIDNumber)
    || captured.Any(r => r.relationship == "Parent"))
    throw new Exception("Inbound bonded pets must be captured as their own targets");
foreach (var savedBond in captured)
{
    var pet = new[] { petA, petB }.Single(candidate =>
        StargatePawnIdentity.Matches(candidate, savedBond.pawnID, savedBond));
    if (!StargatePawnRelationRepair.Ensure(owner, pet, bond)
        || StargatePawnRelationRepair.Ensure(owner, pet, bond)
        || pet.relations.DirectRelations.Count != 1)
        throw new Exception("Reunion must restore both pet bonds without duplicating the pet's existing edge");
}
if (owner.relations.DirectRelations.Count != 2)
    throw new Exception("All bonded pets must be restored to the returning owner");
petA.relations.DirectRelations.Add(new() { def = bond, otherPawn = owner });
captured = StargateRelationshipSnapshot.Capture(owner, new[] { petA, petB });
if (captured.Count(r => r.relationship == "Bond") != 2)
    throw new Exception("Duplicate inbound bond edges must be collapsed");
Console.WriteLine("Passed inbound bonded-pet capture cases.");

// Gene IDs must be fresh for both gene lists, distinct imported pawns sharing
// IDs, and corpse inner pawns. A destination ID above its counter models an
// older import; it must remain safe even after future vanilla allocations.
Find.UniqueIDsManager = new();
var resident = new Pawn { genes = new() };
resident.genes.Endogenes.Add(new Gene { loadID = 3010 });
var worldResident = new Pawn { genes = new() };
worldResident.genes.Xenogenes.Add(new Gene { loadID = 3020 });
PawnsFinder.Pawns = new[] { resident };
Find.WorldPawns.Pawns = new[] { worldResident };
var inboundA = new Pawn { genes = new(), health = null };
var inboundB = new Pawn { genes = new() };
var deadInbound = new Pawn { genes = new() };
inboundA.genes.Endogenes.Add(new Gene { loadID = 3030 });
inboundA.genes.Xenogenes.Add(new Gene { loadID = 3031 });
inboundB.genes.Endogenes.Add(new Gene { loadID = 3030 });
deadInbound.genes.Xenogenes.Add(new Gene { loadID = 3031 });
inboundB.health.hediffSet.hediffs.Add(new Hediff { loadID = 88 });
var importedGenes = new[] { inboundA, inboundB, deadInbound }
    .SelectMany(p => p.genes.GenesListForReading).ToList();
inboundB.genes.Endogenes.Add(null);
StargateLoadIdRemapper.RemapImportedThingLoadIds(new Thing[]
{
    inboundA, inboundB, new Corpse { InnerPawn = deadInbound },
    inboundA, null, new Thing(), new Corpse(), new Pawn()
});
if (importedGenes.Select(g => g.loadID).Distinct().Count() != 4
    || importedGenes.Any(g => g.loadID <= 3031)
    || resident.genes.Endogenes[0].loadID != 3010
    || worldResident.genes.Xenogenes[0].loadID != 3020
    || Find.UniqueIDsManager.GetNextGeneID() <= importedGenes.Max(g => g.loadID)
    || inboundB.health.hediffSet.hediffs[0].loadID == 88)
    throw new Exception("Imported genes must get fresh allocator IDs without changing destination genes or omitting hediffs");
var geneIds = importedGenes.Select(g => g.loadID).ToArray();
Find.UniqueIDsManager = null;
StargateLoadIdRemapper.RemapImportedThingLoadIds(new Thing[] { inboundA });
StargateLoadIdRemapper.RemapImportedThingLoadIds(null);
if (!importedGenes.Select(g => g.loadID).SequenceEqual(geneIds))
    throw new Exception("Missing allocator must leave imported gene IDs unchanged");
Find.UniqueIDsManager = new();
PawnsFinder.Pawns = Array.Empty<Pawn>();
Find.WorldPawns.Pawns = Array.Empty<Pawn>();
Console.WriteLine("Passed imported gene loadID cases.");

// Exercise each destination scan independently above the inbound maximum.
foreach (bool inWorld in new[] { false, true })
{
    Find.UniqueIDsManager = new();
    var destination = new Pawn { genes = new() };
    destination.genes.Endogenes.Add(new Gene { loadID = 1000000000 });
    PawnsFinder.Pawns = inWorld ? Array.Empty<Pawn>() : new[] { destination };
    Find.WorldPawns.Pawns = inWorld ? new[] { destination } : Array.Empty<Pawn>();
    var incoming = new Pawn { genes = new() };
    incoming.genes.Xenogenes.Add(new Gene { loadID = 4 });
    StargateLoadIdRemapper.RemapImportedThingLoadIds(new[] { incoming });
    if (incoming.genes.Xenogenes[0].loadID != 1000000001
        || destination.genes.Endogenes[0].loadID != 1000000000
        || Find.UniqueIDsManager.GeneAllocationCount != 1
        || Find.UniqueIDsManager.GetNextGeneID() != 1000000002)
        throw new Exception("Destination IDs above incoming IDs must advance the actual allocator in constant time");
}
PawnsFinder.Pawns = Array.Empty<Pawn>();
Find.WorldPawns.Pawns = Array.Empty<Pawn>();

// High but usable inbound IDs must not require a linear allocator walk.
Find.UniqueIDsManager = new();
var highIncoming = new Pawn { genes = new() };
highIncoming.genes.Endogenes.Add(new Gene { loadID = int.MaxValue - 100 });
StargateLoadIdRemapper.RemapImportedThingLoadIds(new[] { highIncoming });
if (highIncoming.genes.Endogenes[0].loadID != int.MaxValue - 99
    || Find.UniqueIDsManager.GeneAllocationCount != 1
    || Find.UniqueIDsManager.GetNextGeneID() != int.MaxValue - 98)
    throw new Exception("High imported IDs must advance the counter directly without wrapping");

// Mirror the game's wrap boundary in the double, then verify refusal is atomic
// for exhausted inbound IDs, exhausted counters, and insufficient batch space.
var wrapManager = new UniqueIDsManager(int.MaxValue - 1);
if (wrapManager.GetNextGeneID() != int.MaxValue - 1 || wrapManager.NextGeneId != 0)
    throw new Exception("Allocator double must mirror vanilla's reset threshold");
foreach (var exhausted in new[]
{
    (Saved: int.MaxValue, Next: 3000, Count: 1),
    (Saved: int.MaxValue - 1, Next: 3000, Count: 1),
    (Saved: 4, Next: int.MaxValue - 1, Count: 1),
    (Saved: 4, Next: int.MaxValue, Count: 1),
    (Saved: 4, Next: int.MaxValue - 3, Count: 2),
    (Saved: 4, Next: -1, Count: 1)
})
{
    Find.UniqueIDsManager = new(exhausted.Next);
    var incoming = new Pawn { genes = new() };
    for (int i = 0; i < exhausted.Count; i++)
        incoming.genes.Endogenes.Add(new Gene { loadID = exhausted.Saved });
    incoming.health.hediffSet.hediffs.Add(new Hediff { loadID = 88 });
    bool refused = false;
    try { StargateLoadIdRemapper.RemapImportedThingLoadIds(new[] { incoming }); }
    catch (InvalidOperationException error) when (error.Message.Contains("sequence is exhausted")) { refused = true; }
    if (!refused || Find.UniqueIDsManager.GeneAllocationCount != 0
        || Find.UniqueIDsManager.NextGeneId != exhausted.Next
        || incoming.genes.Endogenes.Any(g => g.loadID != exhausted.Saved)
        || incoming.health.hediffSet.hediffs[0].loadID != 88)
        throw new Exception("Exhausted gene ID ranges must fail before mutating IDs or resetting the allocator");
}
Find.UniqueIDsManager = new();
Console.WriteLine("Passed destination-high, large-ID, and allocator exhaustion cases.");

namespace RimWorld
{
    public enum Gender { None, Male, Female }
    public class PawnRelationDef
    {
        public string defName;
        public bool reflexive;
        public PawnRelationWorker Worker;
    }
    public class PawnRelationWorker { }
}
namespace Verse
{
    public interface IExposable { void ExposeData(); }
    public static class Scribe_Values { public static void Look<T>(ref T value, string label) { } }
    public static class Scribe_Deep { public static void Look<T>(ref T value, string label) where T : class { } }
    public static class Log { public static void Warning(string message) { } public static void Message(string message) { } }
    public class Name
    {
        public string Value;
        public Name(string value) { Value = value; }
        public override bool Equals(object obj) => obj is Name other && Value == other.Value;
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
    }
    public class NameTriple : Name
    {
        public string First;
        public string Nick;
        public string Last;
        public NameTriple(string first, string nick, string last) : base($"{first} {nick} {last}")
        { First = first; Nick = nick; Last = last; }
    }
    public class Thing
    {
        public int thingIDNumber;
        public virtual string LabelShortCap => string.Empty;
    }
    public class Pawn : Thing
    {
        public RimWorld.Gender gender;
        public Name Name;
        public object def;
        public Pawn_RelationsTracker relations = new();
        public HealthTracker health = new();
        public Pawn_StoryTracker story = new();
        public AgeTracker ageTracker = new();
        public Pawn_GeneTracker genes;
    }
    public class Gene { public int loadID; }
    public class Pawn_GeneTracker
    {
        public List<Gene> Endogenes = new();
        public List<Gene> Xenogenes = new();
        public List<Gene> GenesListForReading => Endogenes.Concat(Xenogenes).ToList();
    }
    public class AgeTracker { public long BirthAbsTicks; }
    public class Pawn_StoryTracker
    {
        public BackstoryDef Childhood;
        public BackstoryDef Adulthood;
    }
    public class BackstoryDef
    {
        public string defName;
        public override bool Equals(object obj) => obj is BackstoryDef other && other.defName == defName;
        public override int GetHashCode() => defName?.GetHashCode() ?? 0;
    }
    public class Corpse : Thing { public Pawn InnerPawn; }
    public class HediffDef { public string defName; }
    public class Hediff { public int loadID; public HediffDef def; public virtual string GetUniqueLoadID() => $"Hediff_{loadID}"; }
    public class HediffWithComps : Hediff { public List<HediffComp> comps = new(); }
    public class HediffComp { }
    public class HediffComp_VerbGiver : HediffComp { public VerbTracker verbTracker = new(); }
    public class VerbTracker { public List<Verb> AllVerbs = new(); }
    public class Verb { public string loadID; }
    public class HealthTracker { public HediffSet hediffSet = new(); }
    public class HediffSet { public List<Hediff> hediffs = new(); }
    public static class StringExtensions { public static bool NullOrEmpty(this string value) => string.IsNullOrEmpty(value); }
    public class UniqueIDsManager
    {
        private int nextThing = 1000;
        private int nextHediff = 2000;
        private int nextGeneID;
        public UniqueIDsManager(int nextGene = 3000) { nextGeneID = nextGene; }
        public int GeneAllocationCount { get; private set; }
        public int NextGeneId => nextGeneID;
        public int GetNextThingID() => nextThing++;
        public int GetNextHediffID() => nextHediff++;
        public int GetNextGeneID()
        {
            GeneAllocationCount++;
            int result = nextGeneID;
            nextGeneID++;
            if (nextGeneID == int.MaxValue) nextGeneID = 0;
            return result;
        }
    }
    public static class Find { public static UniqueIDsManager UniqueIDsManager = new(); public static WorldPawns WorldPawns = new(); }
    public static class PawnsFinder { public static IEnumerable<Pawn> Pawns = Array.Empty<Pawn>(); public static IEnumerable<Pawn> All_AliveOrDead => Pawns; }
    public class WorldPawns { public IEnumerable<Pawn> Pawns = Array.Empty<Pawn>(); public IEnumerable<Pawn> AllPawnsAliveOrDead => Pawns; }
    public static class Prefs { public static bool DevMode; }
    public class Pawn_RelationsTracker
    {
        public List<DirectPawnRelation> DirectRelations = new();
        private HashSet<Pawn> pawnsWithDirectRelationsWithMe = new();
        private int cacheRefreshCount;

        public int BackReferencesCount => pawnsWithDirectRelationsWithMe.Count;
        public int CacheRefreshCount => cacheRefreshCount;

        public void AddDirectRelation(RimWorld.PawnRelationDef def, Pawn otherPawn) =>
            DirectRelations.Add(new DirectPawnRelation { def = def, otherPawn = otherPawn });

        private void GainedOrLostDirectRelation() => cacheRefreshCount++;
    }
    public class DirectPawnRelation
    {
        public Pawn otherPawn;
        public RimWorld.PawnRelationDef def;
        public int startTicks;
    }
}
namespace RimWorld.Planet { }
