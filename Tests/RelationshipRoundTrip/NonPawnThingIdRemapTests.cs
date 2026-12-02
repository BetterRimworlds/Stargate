using System.Xml;
using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Saving;
using BetterRimworlds.Stargate.Services;
using RimWorld;
using RimWorld.Planet;
using Verse;

internal static class NonPawnThingIdRemapTests
{
    private static void Check(bool ok, string message)
    {
        if (!ok)
        {
            throw new Exception("FAIL: " + message);
        }

        Console.WriteLine("PASS: " + message);
    }

    public static void Run()
    {
        RenumberAllImportedNonPawnHierarchyPreservingPawns();
        BiocodedEquipmentPreservedAcrossRecallAfterRenumbering();
        PawnClashPolicyMovesHeldNonPawnItemsAndRemapsDupePawnVerbs();
        StargateHediffLoadIdPatchesDefensiveOnOrphanedAndDuplicateHediffs();
    }

    private static Pawn MakeTraveler(int id, string identity, string firstName = "Traveler")
    {
        var pawn = new Pawn
        {
            thingIDNumber = id,
            def = Definitions.Human,
            Name = new NameTriple(firstName, firstName, "Test")
        };
        pawn.health.hediffSet.hediffs.Add(new GateTravelerImplant
        {
            def = new HediffDef { defName = "GateTravelerImplant" },
            pawn = pawn,
            travelerId = identity
        });
        return pawn;
    }

    private static ThingWithComps MakeWeapon(int id, string defName = "Gun_AssaultRifle", Pawn biocodedOwner = null)
    {
        var weapon = new ThingWithComps
        {
            thingIDNumber = id,
            def = new ThingDef { defName = defName },
            comps = new List<ThingComp>()
        };
        var eq = new CompEquippable { parent = weapon };
        eq.verbTracker.verbs = new List<Verb>
        {
            new Verb { loadID = eq.UniqueVerbOwnerID() + "_0" },
            new Verb { loadID = eq.UniqueVerbOwnerID() + "_barrel_MeleeAttack" }
        };
        weapon.comps.Add(eq);

        if (biocodedOwner != null)
        {
            weapon.comps.Add(new CompBiocodable { parent = weapon, biocoded = true, codedPawn = biocodedOwner });
        }

        return weapon;
    }

    private static ThingWithComps MakeVerbApparel(int id, string defName = "Apparel_SmokepopBelt")
    {
        var apparel = new ThingWithComps
        {
            thingIDNumber = id,
            def = new ThingDef { defName = defName },
            comps = new List<ThingComp>()
        };
        var verbOwner = new CompApparelVerbOwner { parent = apparel };
        verbOwner.verbTracker.verbs = new List<Verb>
        {
            new Verb { loadID = verbOwner.UniqueVerbOwnerID() + "_0" }
        };
        apparel.comps.Add(verbOwner);
        return apparel;
    }

    private static ThingWithComps MakeItem(int id, string defName = "Steel")
    {
        return new ThingWithComps
        {
            thingIDNumber = id,
            def = new ThingDef { defName = defName },
            comps = new List<ThingComp>()
        };
    }

    private static void RegisterWorldIntoSimulatedSaveLoad(
        LoadedObjectDirectory directory,
        IEnumerable<Thing> roots)
    {
        foreach (Thing thing in StargateLoadIdRemapper.EnumerateThingTree(roots))
        {
            if (thing == null || thing.def == null || !thing.def.HasThingIDNumber)
            {
                continue;
            }

            directory.RegisterLoaded(thing);

            if (thing is IVerbOwner thingVerbOwner && thingVerbOwner.VerbTracker?.verbs != null)
            {
                foreach (Verb verb in thingVerbOwner.VerbTracker.verbs)
                {
                    directory.RegisterLoaded(verb);
                }
            }

            if (thing is ThingWithComps withComps && withComps.AllComps != null)
            {
                foreach (ThingComp comp in withComps.AllComps)
                {
                    if (comp is IVerbOwner compVerbOwner && compVerbOwner.VerbTracker?.verbs != null)
                    {
                        foreach (Verb verb in compVerbOwner.VerbTracker.verbs)
                        {
                            directory.RegisterLoaded(verb);
                        }
                    }
                }
            }
        }
    }

    private static void RenumberAllImportedNonPawnHierarchyPreservingPawns()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        Find.Maps.Clear();
        var map = new Map();
        Find.Maps.Add(map);

        // Existing destination world objects whose IDs overlap both the origin
        // batch and the beginning of UniqueIDsManager's sequence.
        var existingWeapon = MakeWeapon(500);
        var existingBelt = MakeVerbApparel(501);
        var existingResident = MakeTraveler(600, "resident", "Resident");
        existingResident.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { existingBelt } };
        var existingGroundBlock = MakeItem(100000, "Plasteel");
        map.listerThings.AllThings.Add(existingWeapon);
        map.listerThings.AllThings.Add(existingGroundBlock);
        PawnsFinder.Set(existingResident);

        // Next ThingIDs start at 100000:
        //   100000 is held by existingGroundBlock
        //   100001 will be held by arrivingPawn
        //   100002 will be held by corpseInnerPawn
        //   100003 will be held by archivedDeadPawn
        Find.UniqueIDsManager.SetNextThingId(100000);

        // Arriving pawn wearing apparel, wielding a weapon, holding inventory
        // (with a nested container), and carrying an item.
        var arrivingPawn = MakeTraveler(100001, "arriving-1", "Jack");
        var wornParka = MakeItem(502, "Apparel_Parka");
        var wornBelt = MakeVerbApparel(501); // collides with existingBelt (501) AND verb loadID!
        var equippedRifle = MakeWeapon(500, "Gun_AssaultRifle"); // collides with existingWeapon (500) AND verb loadID!
        var invMeal = MakeItem(503, "MealSurvivalPack");
        var invBag = new ContainerThing { thingIDNumber = 504, def = new ThingDef { defName = "Backpack" } };
        var invBagInner = MakeItem(505, "MedicineIndustrial");
        invBag.inner.TryAdd(invBagInner);
        var carriedComponent = MakeItem(506, "ComponentSpacer");

        arrivingPawn.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { wornParka, wornBelt } };
        arrivingPawn.equipment = new Pawn_EquipmentTracker { AllEquipmentListForReading = new List<Thing> { equippedRifle } };
        arrivingPawn.inventory = new Pawn_InventoryTracker { innerContainer = new ThingOwner<Thing>(null) };
        ((ThingOwner<Thing>)arrivingPawn.inventory.innerContainer).TryAdd(invMeal);
        ((ThingOwner<Thing>)arrivingPawn.inventory.innerContainer).TryAdd(invBag);
        arrivingPawn.carryTracker = new Pawn_CarryTracker { CarriedThing = carriedComponent };

        // Top-level cargo: plain item, nested container with child IThingHolder,
        // comp container, orphaned def==null item, and non-ID mote.
        var topCargo = MakeItem(507, "Gold");
        var crate = new ContainerThing { thingIDNumber = 508, def = new ThingDef { defName = "Crate" } };
        var crateChildHolder = new SubHolder();
        var childHolderItem = MakeItem(509, "Uranium");
        crateChildHolder.inner.TryAdd(childHolderItem);
        crate.childHolders.Add(crateChildHolder);

        var shelf = MakeItem(510, "Shelf");
        var shelfComp = new HolderComp();
        var shelfInner = MakeWeapon(511, "Gun_SniperRifle");
        shelfComp.inner.TryAdd(shelfInner);
        shelf.comps.Add(shelfComp);

        var orphanedModThing = new ThingWithComps { thingIDNumber = 512, def = null };
        var mote = new Thing { thingIDNumber = -1, def = new ThingDef { defName = "Mote_Spark", HasThingIDNumber = false } };

        // Arriving corpse containing an InnerPawn with worn gear.
        var corpseInnerPawn = MakeTraveler(100002, "dead-corpse", "Daniel");
        corpseInnerPawn.Dead = true;
        var corpseShirt = MakeItem(513, "Apparel_BasicShirt");
        corpseInnerPawn.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { corpseShirt } };
        var corpse = new Corpse(corpseInnerPawn)
        {
            thingIDNumber = 514,
            def = new ThingDef { defName = "Corpse_Human" }
        };

        // Archived dead pawn from relationships/deadPawns wearing gear.
        var archivedDeadPawn = MakeTraveler(100003, "archived-dead", "Martouf");
        archivedDeadPawn.Dead = true;
        var archivedArmor = MakeItem(515, "Apparel_FlakVest");
        archivedDeadPawn.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { archivedArmor } };

        var inboundBatch = new List<Thing>
        {
            arrivingPawn,
            topCargo,
            crate,
            shelf,
            orphanedModThing,
            mote,
            corpse
        };

        // First renumber archived dead pawns' gear (as SaveThings.load does),
        // keeping inboundBatch in extraOccupiedRoots.
        int deadRemapped = StargateLoadIdRemapper.RemapImportedNonPawnThingIds(
            new Thing[] { archivedDeadPawn },
            extraOccupiedRoots: inboundBatch
        );
        Check(deadRemapped == 1, "archived dead pawn's worn non-pawn gear is renumbered");
        Check(archivedDeadPawn.thingIDNumber == 100003, "archived dead pawn keeps its own ThingID");
        Check(archivedArmor.thingIDNumber != 515 && archivedArmor.thingIDNumber >= 100004,
            "archived dead pawn gear gets a fresh ID past occupied and arriving pawn IDs");
        StargateDeadPawnArchive.Register(new[] { archivedDeadPawn });

        // Now renumber the inbound recall batch.
        int inboundRemapped = StargateLoadIdRemapper.RemapImportedNonPawnThingIds(inboundBatch);
        Check(inboundRemapped == 14, "all 14 valid imported non-pawn Things (cargo, apparel, equipment, inventory, carried, nested holders, corpse, corpse gear) are renumbered");

        // Pawns must keep their ThingIDs untouched.
        Check(arrivingPawn.thingIDNumber == 100001, "arriving pawn keeps its ThingID");
        Check(corpseInnerPawn.thingIDNumber == 100002, "corpse InnerPawn keeps its ThingID");

        // Orphaned / non-ID Things must be skipped cleanly without mutation or exceptions.
        Check(orphanedModThing.thingIDNumber == 512, "orphaned def==null Thing is skipped safely");
        Check(mote.thingIDNumber == -1, "HasThingIDNumber==false Thing (Mote) is skipped safely");

        // Every imported non-pawn item must have moved off its origin ID.
        var allRenumbered = new Thing[]
        {
            wornParka, wornBelt, equippedRifle, invMeal, invBag, invBagInner,
            carriedComponent, topCargo, crate, childHolderItem, shelf, shelfInner,
            corpse, corpseShirt, archivedArmor
        };
        Check(allRenumbered.All(t => t.thingIDNumber >= 100004),
            "every renumbered non-pawn item avoided existing map IDs and arriving/dead pawn IDs");
        Check(allRenumbered.Select(t => t.thingIDNumber).Distinct().Count() == allRenumbered.Length,
            "every renumbered non-pawn item received a distinct ThingID");

        // Owned verb loadIDs must track the new ThingIDs.
        var rifleEq = equippedRifle.comps.OfType<CompEquippable>().Single();
        Check(rifleEq.verbTracker.verbs[0].loadID == rifleEq.UniqueVerbOwnerID() + "_0"
            && rifleEq.verbTracker.verbs[1].loadID == rifleEq.UniqueVerbOwnerID() + "_barrel_MeleeAttack",
            "CompEquippable verb loadIDs are rewritten to match the weapon's new ThingID");

        var beltVerbComp = wornBelt.comps.OfType<CompApparelVerbOwner>().Single();
        Check(beltVerbComp.verbTracker.verbs[0].loadID == beltVerbComp.UniqueVerbOwnerID() + "_0",
            "CompApparelVerbOwner verb loadIDs are rewritten to match the apparel's new ThingID");

        var shelfGunEq = shelfInner.comps.OfType<CompEquippable>().Single();
        Check(shelfGunEq.verbTracker.verbs[0].loadID == shelfGunEq.UniqueVerbOwnerID() + "_0",
            "nested container weapon verb loadIDs are rewritten to match its new ThingID");

        // Simulate saving and reloading the destination colony into RimWorld 1.4+'s
        // LoadedObjectDirectory (both loadID and numeric ThingID indexes).
        var directory = new LoadedObjectDirectory();
        var allWorldRoots = new List<Thing>
        {
            existingWeapon,
            existingGroundBlock,
            existingResident,
            archivedDeadPawn
        };
        allWorldRoots.AddRange(inboundBatch);
        RegisterWorldIntoSimulatedSaveLoad(directory, allWorldRoots);
        Check(directory.DuplicateCount == 0,
            "subsequent save/reload registers all destination and imported Things and Verbs with zero collisions");
    }

    private static void BiocodedEquipmentPreservedAcrossRecallAfterRenumbering()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        Find.Maps.Clear();
        var map = new Map();
        Find.Maps.Add(map);
        Find.UniqueIDsManager.SetNextThingId(110000);

        // Resident already on destination map (owner of separate-batch mask).
        var residentOwner = MakeTraveler(2001, "owner-resident", "Sam");
        PawnsFinder.Set(residentOwner);

        // Pre-existing destination pending biocode that happens to share an
        // origin-world ThingID string with an incoming item in this batch.
        var existingPendingRifle = MakeWeapon(940, "Gun_ChargeRifle");
        existingPendingRifle.comps.Add(new CompBiocodable { parent = existingPendingRifle, biocoded = true, codedPawn = null });
        map.listerThings.AllThings.Add(existingPendingRifle);
        StargateOffworldTravelers.Current.PendingBiocodes[existingPendingRifle.GetUniqueLoadID()] = "Thing_Human9999";

        // Arriving batch:
        // 1. Arriving owner pawn wielding a biocoded rifle (resolved by Scribe in same batch).
        var arrivingOwner = MakeTraveler(2002, "owner-arriving", "Tealc");
        var equippedBiocoded = MakeWeapon(941, "Gun_AssaultRifle", arrivingOwner);
        arrivingOwner.equipment = new Pawn_EquipmentTracker
        {
            AllEquipmentListForReading = new List<Thing> { equippedBiocoded }
        };

        // 2. Biocoded mask arriving separately whose owner (residentOwner) is already here.
        var separateMask = MakeItem(942, "Apparel_GasMaskAR");
        var separateMaskComp = new CompBiocodable { parent = separateMask, biocoded = true, codedPawn = null };
        separateMask.comps.Add(separateMaskComp);

        // 3. Biocoded rifle arriving BEFORE its owner (futureOwner 2003), with the
        //    same origin ID (940) as existingPendingRifle!
        var earlyRifle = MakeWeapon(940, "Gun_ChargeRifle");
        var earlyRifleComp = new CompBiocodable { parent = earlyRifle, biocoded = true, codedPawn = null };
        earlyRifle.comps.Add(earlyRifleComp);

        var xml = new XmlDocument();
        xml.LoadXml(
            "<things>"
            + "<li><id>Apparel_GasMaskAR942</id><biocoded>True</biocoded><codedPawn>Thing_Human2001</codedPawn></li>"
            + "<li><id>Gun_ChargeRifle940</id><biocoded>True</biocoded><codedPawn>Thing_Human2003</codedPawn></li>"
            + "</things>"
        );
        Dictionary<string, string> capturedBiocodes = StargateBiocodeService.CaptureXmlBiocodes(xml.DocumentElement);

        var inboundBuffer = new List<Thing> { arrivingOwner, separateMask, earlyRifle };
        var inboundPawns = inboundBuffer.OfType<Pawn>().ToList();

        // Mirror StargateBuffer.receiveIncomingStream() order exactly.
        PawnThingIdClashPolicy.ResolveInboundClashes(inboundPawns);
        StargateBiocodeService.RebindReturningOwners(inboundPawns, inboundBuffer);
        Dictionary<int, Pawn> lookup = StargateRelationshipService.BuildLookup(inboundPawns);

        var batchPending = new Dictionary<string, string>(StringComparer.Ordinal);
        StargateBiocodeService.RestoreInboundBiocodes(inboundBuffer, capturedBiocodes, lookup, batchPending);
        StargateLoadIdRemapper.RemapImportedNonPawnThingIds(inboundBuffer, pendingBiocodesToRekey: batchPending);

        foreach (KeyValuePair<string, string> entry in batchPending)
        {
            StargateOffworldTravelers.Current.PendingBiocodes[entry.Key] = entry.Value;
        }

        StargateBiocodeService.ResolvePendingBiocodes(
            lookup,
            StargateOffworldTravelers.Current.PendingBiocodes,
            inboundBuffer
        );

        // Verify ownership preservation and renumbering.
        Check(equippedBiocoded.thingIDNumber != 941
            && ReferenceEquals(equippedBiocoded.comps.OfType<CompBiocodable>().Single().codedPawn, arrivingOwner),
            "equipped biocoded weapon stays bound to arriving owner after renumbering");
        Check(separateMask.thingIDNumber != 942
            && ReferenceEquals(separateMaskComp.codedPawn, residentOwner),
            "separate-batch biocoded apparel binds to resident owner and keeps binding after renumbering");
        Check(earlyRifle.thingIDNumber != 940
            && earlyRifleComp.codedPawn == null
            && StargateOffworldTravelers.Current.PendingBiocodes.TryGetValue(earlyRifle.GetUniqueLoadID(), out string queuedOwner)
            && queuedOwner == "Thing_Human2003",
            "gear-first biocoded rifle re-keys its pending biocode to its new destination ThingID");
        Check(StargateOffworldTravelers.Current.PendingBiocodes.TryGetValue(existingPendingRifle.GetUniqueLoadID(), out string existingQueuedOwner)
            && existingQueuedOwner == "Thing_Human9999",
            "pre-existing destination pending biocode under the colliding origin ID is not overwritten");

        // Place earlyRifle on map and bring its owner in Batch 2.
        map.listerThings.AllThings.Add(earlyRifle);
        var futureOwner = MakeTraveler(2003, "owner-later", "Cameron");
        Dictionary<int, Pawn> batch2Lookup = StargateRelationshipService.BuildLookup(new[] { futureOwner });
        int resolved = StargateBiocodeService.ResolvePendingBiocodes(
            batch2Lookup,
            StargateOffworldTravelers.Current.PendingBiocodes
        );
        Check(resolved == 1
            && ReferenceEquals(earlyRifleComp.codedPawn, futureOwner)
            && !StargateOffworldTravelers.Current.PendingBiocodes.ContainsKey(earlyRifle.GetUniqueLoadID()),
            "later owner arrival resolves the re-keyed pending biocode on the renumbered rifle");
    }

    private static void PawnClashPolicyMovesHeldNonPawnItemsAndRemapsDupePawnVerbs()
    {
        Find.World = new World();
        Find.WorldPawns.Clear();
        Find.Maps.Clear();
        var map = new Map();
        Find.Maps.Add(map);
        Find.UniqueIDsManager.SetNextThingId(120000);

        // Existing resident wears a verb-owning apparel item holding numeric ID 679
        // and also has a pending biocode under that item's load ID.
        var resident = MakeTraveler(700, "resident-clash", "Daniel");
        var wornVest = MakeVerbApparel(679, "Apparel_FlakVest");
        resident.apparel = new Pawn_ApparelTracker { WornApparel = new List<Thing> { wornVest } };
        string oldVestUniqueId = wornVest.GetUniqueLoadID();
        StargateOffworldTravelers.Current.PendingBiocodes[oldVestUniqueId] = "Thing_Human8888";

        // Existing map item occupies 120000 (the first ID UniqueIDsManager will hand out).
        var mapBlock = MakeItem(120000, "BlocksGranite");
        map.listerThings.AllThings.Add(mapBlock);
        PawnsFinder.Set(resident);

        // Arriving pawn A has numeric ID 679 (collides with resident's wornVest, not a pawn).
        var arrivingA = MakeTraveler(679, "arriving-a", "Carter");
        // Arriving pawn B has numeric ID 700 (collides with living resident -> becomes [dupe]).
        var arrivingB = MakeTraveler(700, "arriving-b", "CloneDaniel");
        arrivingB.verbTracker = new VerbTracker
        {
            verbs = new List<Verb>
            {
                new Verb { loadID = arrivingB.UniqueVerbOwnerID() + "_0" }
            }
        };

        Dictionary<int, int> remaps = PawnThingIdClashPolicy.ResolveInboundClashes(new[] { arrivingA, arrivingB });

        Check(arrivingA.thingIDNumber == 679,
            "arriving pawn keeps its ThingID when only a held non-pawn item held that numeric ID");
        Check(wornVest.thingIDNumber != 679 && wornVest.thingIDNumber != 120000,
            "colliding worn non-pawn item is moved to a fresh non-colliding ThingID");
        var vestVerbComp = wornVest.comps.OfType<CompApparelVerbOwner>().Single();
        Check(vestVerbComp.verbTracker.verbs[0].loadID == vestVerbComp.UniqueVerbOwnerID() + "_0",
            "moved worn non-pawn item has its owned verb loadID rewritten");
        Check(!StargateOffworldTravelers.Current.PendingBiocodes.ContainsKey(oldVestUniqueId)
            && StargateOffworldTravelers.Current.PendingBiocodes.TryGetValue(wornVest.GetUniqueLoadID(), out string movedOwner)
            && movedOwner == "Thing_Human8888",
            "moved worn non-pawn item migrates its pending biocode key");

        Check(remaps.TryGetValue(700, out int dupeNewId)
            && arrivingB.thingIDNumber == dupeNewId
            && dupeNewId != 120000
            && dupeNewId != wornVest.thingIDNumber,
            "duplicate arriving pawn gets a fresh ID avoiding both existing pawns and non-pawn map items");
        Check(arrivingB.verbTracker.verbs[0].loadID == arrivingB.UniqueVerbOwnerID() + "_0",
            "duplicate arriving pawn remaps its own pawn verb loadIDs");

        var directory = new LoadedObjectDirectory();
        RegisterWorldIntoSimulatedSaveLoad(directory, new Thing[] { resident, mapBlock, arrivingA, arrivingB });
        Check(directory.DuplicateCount == 0,
            "clash-resolved world registers with zero ThingID or Verb loadID collisions");
    }

    private static void StargateHediffLoadIdPatchesDefensiveOnOrphanedAndDuplicateHediffs()
    {
        Find.UniqueIDsManager.SetNextHediffId(250000);
        var loaded = new Dictionary<string, ILoadReferenceable>();

        // 1. Orphaned hediff from a removed mod (def == null) must be ignored safely.
        var orphaned = new ThrowingWhenDefNullHediff { loadID = 42, def = null };
        loaded["Hediff_42"] = new Hediff { loadID = 42, def = new HediffDef { defName = "Existing" } };
        StargateHediffLoadIdPatches.Prefix(orphaned, loaded);
        Check(orphaned.loadID == 42,
            "StargateHediffLoadIdPatches skips def==null orphaned hediffs without throwing or mutating loadID");

        // 2. Broken modded hediff whose GetUniqueLoadID throws must be caught safely.
        var broken = new AlwaysThrowingHediff { loadID = 43, def = new HediffDef { defName = "BrokenModHediff" } };
        StargateHediffLoadIdPatches.Prefix(broken, loaded);
        Check(broken.loadID == 43,
            "StargateHediffLoadIdPatches catches unexpected exceptions so FinalizeLoading cannot abort");

        // 3. Valid duplicate hediff with owned verbs remaps past already-occupied hediff IDs.
        loaded["Hediff_250000"] = new Hediff { loadID = 250000, def = new HediffDef { defName = "OccupiedNext" } };
        var dupeHediff = new HediffWithComps
        {
            loadID = 42,
            def = new HediffDef { defName = "ArchotechArm" },
            pawn = MakeTraveler(3000, "hediff-owner", "Janet")
        };
        var verbGiver = new HediffComp_VerbGiver
        {
            verbTracker = new VerbTracker
            {
                verbs = new List<Verb>
                {
                    new Verb { loadID = "Hediff_42_0_0_Smash" },
                    new Verb { loadID = "Hediff_420_0_0_Other" } // different ID prefix, must NOT be touched!
                }
            }
        };
        var uninitializedVerbGiver = new HediffComp_VerbGiver
        {
            verbTracker = new VerbTracker { verbs = null }
        };
        dupeHediff.comps.Add(verbGiver);
        dupeHediff.comps.Add(uninitializedVerbGiver);

        StargateHediffLoadIdPatches.Prefix(dupeHediff, loaded);
        Check(dupeHediff.loadID == 250001,
            "duplicate hediff skips already-registered hediff ID 250000 and remaps to 250001");
        Check(verbGiver.verbTracker.verbs[0].loadID == "Hediff_250001_0_0_Smash",
            "duplicate hediff rewrites its owned verb loadID prefix");
        Check(verbGiver.verbTracker.verbs[1].loadID == "Hediff_420_0_0_Other",
            "verb loadID prefix matching requires underscore boundary and does not corrupt longer IDs");
        Check(uninitializedVerbGiver.verbTracker.verbs == null,
            "uninitialized VerbTracker.verbs stays null during remapping");
    }

    private sealed class ThrowingWhenDefNullHediff : Hediff
    {
        public override string GetUniqueLoadID()
        {
            if (def == null)
            {
                throw new NullReferenceException("def is null");
            }

            return base.GetUniqueLoadID();
        }
    }

    private sealed class AlwaysThrowingHediff : Hediff
    {
        public override string GetUniqueLoadID()
        {
            throw new InvalidOperationException("simulated mod failure");
        }
    }

    private sealed class SubHolder : IThingHolder
    {
        public readonly ThingOwner<Thing> inner = new ThingOwner<Thing>(null);
        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => inner;
        public void GetChildHolders(List<IThingHolder> holders) { }
    }

    private sealed class ContainerThing : ThingWithComps, IThingHolder
    {
        public readonly ThingOwner<Thing> inner = new ThingOwner<Thing>(null);
        public readonly List<IThingHolder> childHolders = new List<IThingHolder>();
        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => inner;
        public void GetChildHolders(List<IThingHolder> holders)
        {
            holders.AddRange(childHolders);
        }
    }
}

namespace Verse
{
    public interface ILoadReferenceable
    {
        string GetUniqueLoadID();
    }

    public static class Prefs
    {
        public static bool DevMode;
    }

    public class LoadedObjectDirectory
    {
        public readonly Dictionary<string, ILoadReferenceable> allObjectsByLoadID = new();
        public readonly Dictionary<int, ILoadReferenceable> allThingsByThingID = new();
        public int DuplicateCount { get; private set; }

        public void RegisterLoaded(ILoadReferenceable reffable)
        {
            string uniqueId = reffable.GetUniqueLoadID();
            if (allObjectsByLoadID.ContainsKey(uniqueId))
            {
                DuplicateCount++;
            }
            else
            {
                allObjectsByLoadID.Add(uniqueId, reffable);
            }

            if (reffable is Thing thing)
            {
                if (allThingsByThingID.ContainsKey(thing.thingIDNumber))
                {
                    DuplicateCount++;
                }
                else
                {
                    allThingsByThingID.Add(thing.thingIDNumber, thing);
                }
            }
        }
    }

    public class Verb : ILoadReferenceable
    {
        public string loadID;
        public string GetUniqueLoadID() => "Verb_" + loadID;
    }

    public class VerbTracker
    {
        public List<Verb> verbs;
        public List<Verb> AllVerbs => verbs;
    }

    public interface IVerbOwner
    {
        VerbTracker VerbTracker { get; }
        string UniqueVerbOwnerID();
    }

    public class CompEquippable : ThingComp, IVerbOwner
    {
        public VerbTracker verbTracker = new VerbTracker();
        public VerbTracker VerbTracker => verbTracker;
        public string UniqueVerbOwnerID() => "CompEquippable_" + parent.ThingID;
    }

    public class HediffComp
    {
    }

    public class HediffComp_VerbGiver : HediffComp
    {
        public VerbTracker verbTracker;
    }

    public class HediffWithComps : Hediff
    {
        public List<HediffComp> comps = new List<HediffComp>();
    }

    public class Corpse : ThingWithComps, IThingHolder
    {
        public readonly ThingOwner<Pawn> innerContainer = new ThingOwner<Pawn>(null);
        public Pawn InnerPawn { get; }

        public Corpse(Pawn innerPawn)
        {
            InnerPawn = innerPawn;
            if (innerPawn != null)
            {
                innerContainer.TryAdd(innerPawn);
            }
        }

        public IThingHolder ParentHolder => null;
        public ThingOwner GetDirectlyHeldThings() => innerContainer;
        public void GetChildHolders(List<IThingHolder> holders) { }
    }

    public class Gene
    {
        public int loadID;
    }
}

namespace RimWorld
{
    public class CompApparelVerbOwner : Verse.ThingComp, Verse.IVerbOwner
    {
        public Verse.VerbTracker verbTracker = new Verse.VerbTracker();
        public Verse.VerbTracker VerbTracker => verbTracker;
        public string UniqueVerbOwnerID() => "CompVerbOwner_" + parent.ThingID;
    }

    public class Pawn_GeneTracker
    {
        public List<Verse.Gene> GenesListForReading = new List<Verse.Gene>();
    }
}
