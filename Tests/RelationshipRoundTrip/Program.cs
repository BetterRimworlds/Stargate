using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using Verse;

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
    return rows.Select(row => new StargateRelation(row.ownerId, row.otherId, row.relationship)).ToList();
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
    bool sameFingerprint = true)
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
        sameFingerprint ? -100 : -999);
    GateTravelerImplant newImplant = AddImplant(newTiberius, travelerId ? "travel-1" : null);
    newImplant.relationships = CloneRows(oldImplant.relationships);

    return (gage, oldTiberius, newTiberius, newImplant);
}

// 1. Control: the pre-fix rule skipped Destroyed pawns. The old departure
// record survives, Gage keeps a row to it, and RestoreRelationships adds a
// second row to the live pawn.
{
    var scenario = RoundTrip();

    // Old collision policy was a no-op for destroyed records.
    var lookup = StargateRelationshipService.BuildLookup(new[] { scenario.NewTiberius });
    StargateRelationshipService.RestoreAll(scenario.NewTiberius, lookup);

    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.OldTiberius) == 1,
        "control: old row still points at destroyed departure copy");
    Check(CountRows(scenario.Gage, Definitions.Spouse, scenario.NewTiberius) == 1,
        "control: restore creates a second spouse row to live pawn");
    Check(scenario.Gage.relations.DirectRelations.Count(row => row.def == Definitions.Spouse) == 2,
        "control reproduces duplicate Spouse rows after one round trip");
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

Console.WriteLine("Relationship round-trip regression harness passed.");

namespace BetterRimworlds.Stargate
{
    public class GateTravelerImplant : Hediff_Implant
    {
        public string travelerId;
        public List<StargateRelation> relationships = new List<StargateRelation>();
    }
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

        static Definitions()
        {
            DefDatabase<PawnRelationDef>.Register(Spouse);
            DefDatabase<PawnRelationDef>.Register(Fiance);
            DefDatabase<PawnRelationDef>.Register(Parent);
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

    public class Thing
    {
        public int thingIDNumber;
        public bool Spawned;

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

    public class Hediff
    {
        public HediffDef def;
    }

    public class Hediff_Implant : Hediff
    {
        public Pawn pawn;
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
        private readonly Pawn pawn;
        private readonly HashSet<Pawn> pawnsWithDirectRelationsWithMe = new HashSet<Pawn>();

        public Pawn_RelationsTracker(Pawn pawn)
        {
            this.pawn = pawn;
        }

        public List<DirectPawnRelation> DirectRelations { get; } = new List<DirectPawnRelation>();

        public void AddDirectRelation(RimWorld.PawnRelationDef def, Pawn otherPawn)
        {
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

    public class Pawn : Thing
    {
        public bool Dead;
        public bool Destroyed;
        public bool Discarded;
        public RimWorld.Gender gender;
        public Name Name;
        public RimWorld.ThingDef def;
        public RimWorld.PawnKindDef kindDef;
        public AgeTracker ageTracker = new AgeTracker();
        public StoryTracker story = new StoryTracker();
        public HealthTracker health = new HealthTracker();
        public Pawn_RelationsTracker relations;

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

        public int GetNextThingID()
        {
            return next++;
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
