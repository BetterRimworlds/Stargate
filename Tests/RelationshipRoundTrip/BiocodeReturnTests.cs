using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class BiocodeReturnTests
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

    private static ThingWithComps Mask(Pawn owner, int id, Pawn bonded = null)
    {
        var mask = new ThingWithComps
        {
            thingIDNumber = id,
            def = new ThingDef { defName = "Apparel_GasMaskAR" },
            comps = new List<ThingComp>()
        };
        mask.comps.Add(new CompBiocodable { biocoded = true, codedPawn = owner });
        if (bonded != null)
        {
            mask.comps.Add(new CompBladelinkWeapon { biocoded = true, codedPawn = owner, oldBondedPawn = bonded });
        }

        return mask;
    }

    public static void Run()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        PawnsFinder.Set();
        Find.Maps.Clear();
        var map = new Map();
        Find.Maps.Add(map);

        var departed = Traveler(4548561, "mask-owner");
        var resident = Traveler(77, "resident");
        var ghost = Traveler(4548561, "mask-owner");
        StargateOffworldTravelers.Current.Retain(departed);

        var ground = Mask(departed, 900);
        var worn = Mask(departed, 901);
        var stored = Mask(departed, 902);
        var carried = Mask(departed, 903);
        var container = Mask(departed, 904, departed);
        var ghostCoded = Mask(ghost, 905);
        var residentMask = Mask(resident, 906);
        // Same def and ThingID as ground. RimWorld 1.6 would collapse these in a
        // HashSet<Thing>; both instances still need their own codedPawn updated.
        var sameId = Mask(departed, 900);

        map.listerThings.AllThings.Add(ground);
        map.listerThings.AllThings.Add(sameId);
        resident.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { worn } };
        resident.inventory = new Pawn_InventoryTracker
        {
            innerContainer = new ThingOwner<Thing>(null)
        };
        ((ThingOwner<Thing>)resident.inventory.innerContainer).TryAdd(stored);
        resident.carryTracker = new Pawn_CarryTracker { CarriedThing = carried };
        var rack = new ThingWithComps
        {
            thingIDNumber = 50,
            def = new ThingDef { defName = "Shelf" },
            comps = new List<ThingComp>()
        };
        var holder = new HolderComp();
        holder.inner.TryAdd(container);
        rack.comps.Add(holder);
        map.listerThings.AllThings.Add(rack);
        map.listerThings.AllThings.Add(ghostCoded);
        map.listerThings.AllThings.Add(residentMask);
        PawnsFinder.Set(resident);

        var returned = Traveler(4548561, "mask-owner");
        StargateOffworldTravelers.Current.Reconcile(new[] { returned });

        Check(ground.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "ground biocoded apparel retargets to the returning instance");
        Check(sameId.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "a same-ID duplicate apparel is retargeted too");
        Check(worn.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "apparel worn by a colonist who stayed is retargeted");
        Check(stored.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "inventory gear is retargeted");
        Check(carried.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "carried gear is retargeted");
        Check(container.comps.OfType<CompBiocodable>().All(comp => comp.codedPawn == returned),
            "gear inside a comp container is retargeted");
        Check(container.comps.OfType<CompBladelinkWeapon>().Single().oldBondedPawn == returned,
            "persona weapon oldBondedPawn retargets with the biocode");
        Check(ghostCoded.comps.OfType<CompBiocodable>().Single().codedPawn == returned,
            "a different stale instance with the same traveler id is retargeted");
        Check(residentMask.comps.OfType<CompBiocodable>().Single().codedPawn == resident,
            "another colonist's biocoded gear is left alone");

        Find.World = new World();
        Find.WorldPawns.Clear();
        PawnsFinder.Set();
        Find.Maps.Clear();
        map = new Map();
        Find.Maps.Add(map);
        var destroyed = Traveler(4548561, "mask-owner");
        destroyed.Destroyed = true;
        destroyed.Spawned = false;
        Find.WorldPawns.Add(destroyed);
        var leftBehind = Mask(destroyed, 910);
        map.listerThings.AllThings.Add(leftBehind);
        var fromWorldPawn = Traveler(4548561, "mask-owner");
        PawnThingIdClashPolicy.ResolveInboundClashes(new[] { fromWorldPawn });
        Check(leftBehind.comps.OfType<CompBiocodable>().Single().codedPawn == fromWorldPawn,
            "destroyed world-pawn departure copy retargets biocoded gear");
        Check(fromWorldPawn.thingIDNumber == 4548561,
            "arrival keeps its ThingID after the stale departure copy is removed");
    }
}

namespace Verse
{
    public class ThingComp
    {
        public Thing parent;
    }

    public class ThingWithComps : Thing
    {
        public List<ThingComp> comps;
        public List<ThingComp> AllComps => comps;
    }

    public class Pawn_ApparelTracker
    {
        public List<Thing> WornApparel;
    }

    public class Pawn_EquipmentTracker
    {
        public List<Thing> AllEquipmentListForReading;
    }

    public class Pawn_InventoryTracker : IThingHolder
    {
        public ThingOwner innerContainer;
        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => innerContainer;
        public void GetChildHolders(List<IThingHolder> holders) { }
    }

    public class Pawn_CarryTracker
    {
        public Thing CarriedThing;
    }

    public class HolderComp : ThingComp, IThingHolder
    {
        public readonly ThingOwner<Thing> inner = new ThingOwner<Thing>(null);
        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => inner;
        public void GetChildHolders(List<IThingHolder> holders) { }
    }
}

namespace RimWorld
{
    public class CompBiocodable : Verse.ThingComp
    {
        public bool biocoded;
        public Verse.Pawn codedPawn;
    }

    public class CompBladelinkWeapon : CompBiocodable
    {
        public Verse.Pawn oldBondedPawn;
    }
}
