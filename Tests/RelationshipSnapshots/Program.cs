using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Services;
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

namespace BetterRimworlds.Stargate
{
    public class StargateRelation
    {
        public int pawnID;
        public string relationship;
        public Name pawnName;
        public Gender pawnGender;
    }
}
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
    public static class Log { public static void Warning(string message) { } }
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
    public class Pawn
    {
        public int thingIDNumber;
        public RimWorld.Gender gender;
        public Name Name;
        public Pawn_RelationsTracker relations = new();
    }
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
