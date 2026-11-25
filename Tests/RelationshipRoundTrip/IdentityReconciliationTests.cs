using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class IdentityReconciliationTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }

    private static Pawn Pawn(int id, string identity)
    {
        var pawn = new Pawn { thingIDNumber = id, def = Definitions.Human };
        pawn.health.hediffSet.hediffs.Add(new GateTravelerImplant { pawn = pawn, travelerId = identity });
        return pawn;
    }

    private static List<StargateRelation> Rows(Pawn pawn) => StargateTravelIdentity.GetImplant(pawn).relationships;
    private static void Reset()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        PawnsFinder.Set();
    }

    public static void Run()
    {
        ChangedIdentitySnapshots();
        CollisionIsolation();
        LegacyOwnedParent();
        LegacyDeadCollisionSnapshots();
        foreach (bool pending in new[] { false, true })
            foreach (bool divorce in new[] { false, true }) RomanceAuthority(pending, divorce);
        Reset();
    }

    private static void ChangedIdentitySnapshots()
    {
        Reset();
        var departed = Pawn(21000, "snapshot-return");
        var resident = Pawn(21001, "snapshot-resident");
        var away = Pawn(21002, "snapshot-away");
        PawnsFinder.Set(resident);
        StargateOffworldTravelers.Current.Retain(departed);
        StargateOffworldTravelers.Current.Retain(away);
        foreach (var witness in new[] { resident, away })
        {
            Rows(witness).Add(new StargateRelation(witness.thingIDNumber, 21000, "Parent") { resolved = true, startTicks = 42 });
            Rows(witness).Add(new StargateRelation(21000, witness.thingIDNumber, "Parent") { startTicks = 43 });
        }
        var arrival = Pawn(22000, "snapshot-return");
        StargateOffworldTravelers.Current.Reconcile(new[] { arrival });
        foreach (var witness in new[] { resident, away })
        {
            Check(Rows(witness).Count == 2 && Rows(witness)[0].otherId == 22000
                && Rows(witness)[0].resolved && Rows(witness)[0].startTicks == 42
                && Rows(witness)[1].ownerId == 22000 && Rows(witness)[1].startTicks == 43,
                "changed identity remaps both snapshot endpoints and preserves metadata on " + witness.thingIDNumber);
            StargateRelationshipService.RestoreAll(witness, StargateRelationshipService.BuildLookup(new[] { arrival }));
            Check(witness.relations.DirectRelations.Single().otherPawn == arrival
                && arrival.relations.DirectRelations.Any(row => row.otherPawn == witness && row.def == Definitions.Parent),
                "resident/remaining-holder snapshots restore both directed family rows");
        }
        Check(StargateOffworldTravelers.Contains(away) && !StargateOffworldTravelers.Contains(departed),
            "snapshot repair retains only the still-away identity");
    }

    private static void CollisionIsolation()
    {
        Reset();
        var resident = Pawn(23000, "collision-resident");
        var witness = Pawn(23001, "collision-witness");
        var away = Pawn(23002, "collision-away");
        PawnsFinder.Set(resident, witness);
        StargateOffworldTravelers.Current.Retain(away);
        foreach (var owner in new[] { witness, away })
            Rows(owner).Add(new StargateRelation(owner.thingIDNumber, resident.thingIDNumber, "Parent"));
        var arrival = Pawn(23000, "different-arrival");
        Rows(arrival).Add(new StargateRelation(23000, 23001, "Parent"));
        StargateOffworldTravelers.Current.Reconcile(new[] { arrival });
        var remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { arrival });
        PawnThingIdClashPolicy.ApplyRemapsToImplants(new[] { arrival }, remaps);
        Check(arrival.thingIDNumber != resident.thingIDNumber && Rows(arrival).Single().ownerId == arrival.thingIDNumber
            && Rows(witness).Single().otherId == 23000 && Rows(away).Single().otherId == 23000,
            "genuine collision remaps inbound snapshots only, preserving resident and offworld endpoints");

        // A proven return does not prove that every numeric reference to a
        // shared old ID belongs to it. Preserve ambiguous resident snapshots.
        Reset();
        var departed = Pawn(23100, "shared-old-id-return");
        StargateOffworldTravelers.Current.Retain(departed);
        resident = Pawn(23100, "shared-old-id-resident");
        witness = Pawn(23101, "shared-old-id-witness");
        PawnsFinder.Set(resident, witness);
        Rows(witness).Add(new StargateRelation(23101, 23100, "Parent"));
        witness.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = departed });
        arrival = Pawn(23200, "shared-old-id-return");
        StargateOffworldTravelers.Current.Reconcile(new[] { arrival });
        Check(Rows(witness).Single().otherId == resident.thingIDNumber
            && witness.relations.DirectRelations.Single().otherPawn == arrival,
            "proven pointer replacement does not globally reinterpret a genuine other pawn's shared numeric ID");
    }

    private static void LegacyOwnedParent()
    {
        Reset();
        var old = Pawn(24000, "legacy-parent");
        var current = Pawn(24001, "legacy-parent");
        var parent = Pawn(24002, "parent");
        old.Destroyed = true;
        old.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = parent, startTicks = 123 });
        old.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = current });
        old.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = old });
        Find.WorldPawns.Add(old);
        PawnsFinder.Set(current, parent);
        Check(StargateRelationshipService.MigrateLegacySplitRecords() == 1
            && current.relations.DirectRelations.Count == 1
            && current.relations.DirectRelations.Single().otherPawn == parent
            && current.relations.DirectRelations.Single().startTicks == 123
            && old.relations.DirectRelations.Count == 0 && !Find.WorldPawns.Contains(old),
            "proven legacy migration retains old-owned Parent with its tick and excludes self rows");
        Check(StargateRelationshipService.MigrateLegacySplitRecords() == 0
            && current.relations.DirectRelations.Count == 1, "legacy Parent migration is idempotent");
    }

    private static void LegacyDeadCollisionSnapshots()
    {
        Reset();
        var deceased = Pawn(24500, "actual-deceased");
        var witness = Pawn(24502, "dead-collision-witness");
        StargateOffworldTravelers.Current.Retain(deceased);
        StargateOffworldTravelers.Current.Retain(witness);
        deceased.Dead = deceased.Destroyed = true;
        var old = Pawn(24500, "legacy-dead-collision");
        var current = Pawn(24501, "legacy-dead-collision");
        var parent = Pawn(24503, "dead-collision-parent");
        old.Destroyed = true;
        old.relations.DirectRelations.Add(new DirectPawnRelation {
            def = Definitions.Parent, otherPawn = parent, startTicks = 71 });
        parent.relations.DirectRelations.Add(new DirectPawnRelation {
            def = Definitions.Parent, otherPawn = old });
        Rows(witness).Add(new StargateRelation(24502, 24500, "Parent") { resolved = true, startTicks = 81 });
        Rows(witness).Add(new StargateRelation(24500, 24502, "Parent") { startTicks = 82 });
        Find.WorldPawns.Add(old);
        PawnsFinder.Set(current, parent);

        Check(StargateRelationshipService.MigrateLegacySplitRecords() == 1
            && !Find.WorldPawns.Contains(old) && old.relations.DirectRelations.Count == 0
            && current.relations.DirectRelations.Single().otherPawn == parent
            && current.relations.DirectRelations.Single().startTicks == 71
            && parent.relations.DirectRelations.Single().otherPawn == current,
            "dead numeric collision still permits proven legacy pointer and old-owned Parent migration");
        Check(Rows(witness).Count == 2 && Rows(witness)[0].otherId == 24500
            && Rows(witness)[0].resolved && Rows(witness)[0].startTicks == 81
            && Rows(witness)[1].ownerId == 24500 && Rows(witness)[1].startTicks == 82
            && StargateOffworldTravelers.Contains(deceased) && deceased.Dead && deceased.Destroyed,
            "genuine dead destroyed same-ID holder preserves both historical snapshot endpoints and metadata");
        StargateRelationshipService.RestoreAll(witness, StargateRelationshipService.BuildLookup());
        Check(witness.relations.DirectRelations.Single().otherPawn == deceased
            && deceased.relations.DirectRelations.Single().otherPawn == witness
            && !current.relations.DirectRelations.Any(row => row.otherPawn == witness)
            && StargateRelationshipService.MigrateLegacySplitRecords() == 0,
            "preserved holder snapshots restore to the deceased pawn, never its numeric collision's live replacement");
    }

    private static void RomanceAuthority(bool pending, bool divorce)
    {
        Reset();
        var old = Pawn(25000, "romance-copy");
        var current = Pawn(25001, "romance-copy");
        var partner = Pawn(25002, "romance-partner");
        var parent = Pawn(25003, "romance-parent");
        var incoming = divorce ? Definitions.ExSpouse : Definitions.Spouse;
        var obsolete = divorce ? Definitions.Spouse : Definitions.ExSpouse;
        old.Destroyed = true;
        old.relations.AddDirectRelation(obsolete, partner);
        old.relations.DirectRelations.Add(new DirectPawnRelation { def = Definitions.Parent, otherPawn = parent });
        if (pending)
        {
            Rows(current).Add(new StargateRelation(25001, 25002, incoming.defName));
            Rows(current).Add(new StargateRelation(25002, 25001, incoming.defName));
        }
        else current.relations.AddDirectRelation(incoming, partner);
        Find.WorldPawns.Add(old);
        PawnsFinder.Set(current, partner, parent);
        StargateRelationshipService.MigrateLegacySplitRecords();
        StargateRelationshipService.RestoreAll(current, StargateRelationshipService.BuildLookup());
        Check(current.relations.DirectRelations.Any(row => row.def == incoming && row.otherPawn == partner)
            && partner.relations.DirectRelations.Any(row => row.def == incoming && row.otherPawn == current)
            && !current.relations.DirectRelations.Any(row => row.def == obsolete)
            && !partner.relations.DirectRelations.Any(row => row.def == obsolete)
            && current.relations.DirectRelations.Any(row => row.def == Definitions.Parent && row.otherPawn == parent),
            "incoming romance supersedes old-owned and reverse state while retaining Parent: pending=" + pending + ", divorce=" + divorce);
    }

}
