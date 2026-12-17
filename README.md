# Rimworld Stargate

RimWorld Stargate is not just a themed transport building. It is the core of a larger Stargate
expansion framework for RimWorld: a cross-world traversal, persistence, scenario-generation, and
long-horizon campaign system.

It provides:

- A real Stargate transport and recall system
- Off-world team persistence across saves
- Atlantis and Tok'ra style starting worlds
- A shared-seed pseudo-multiplayer planets
- Story continuity systems designed for centuries-long and millennia-long campaigns

When combined with the other Better RimWorlds Stargate mods such as ZPM, Zatgun, CryoRegenesis,
Atlantean Teleporter Room, Wraith Dematerializer, and ALZ-112 uplift systems, this becomes
effectively a DLC-scale interconnected expansion suite.

![Stargate](https://github.com/BetterRimworlds/Rimworld-Stargate/assets/1125541/375be511-ea8c-4964-bb56-93689ceb6535)

Demo Video: https://youtu.be/PR_j4uGLeGw

## Latest Changes

**v12.0.0: 2026-12-17**

* **[2026-12-17 16:41:41 COT]** [m] Code review changes.
* **[2026-12-01 20:42:49 COT]** Added tools for comparing and extracting RimWorld backstories.
* **[2026-12-01 20:42:49 COT]** Added command-line tools for finding and listing Stargate pawns.
* **[2026-12-01 20:42:09 COT]** Exposed the active outgoing Stargate state to other mods.
* **[2026-12-01 20:41:59 COT]** Remapped imported ThingIDs and protected duplicate load-ID registration.
* **[2026-11-24 19:10:16 COT]** Rebound stale biocode owners on Stargate arrival.
* **[2026-11-24 19:00:44 COT]** Restored ownership of biocoded objects after Stargate travel.
* **[2026-11-24 19:00:38 COT]** Retained living offworld travelers and reconciled their returning copies.
* **[2026-11-24 19:00:29 COT]** Added the documented save pawn consolidation launcher.
* **[2026-11-24 19:00:29 COT]** Archived deceased relationship endpoints across Stargate transfers.
* **[2026-11-24 19:00:27 COT]** Preserved relationship snapshots and reconciled legacy departure copies.
* **[2026-11-24 18:58:59 COT]** Added a save relationship repair tool and regression tests.
* **[2026-11-24 18:58:59 COT]** Added a selective save pawn consolidation tool and regression tests.
* **[2026-11-24 18:58:59 COT]** Added a save ghost cleanup tool and regression tests.
* **[2026-11-24 18:58:58 COT]** Preserved pending save references while remapping duplicate thing IDs.
* **[2026-11-24 18:58:52 COT]** Guarded royal title lookups against missing faction references.
* **[2026-11-24 18:58:52 COT]** Recalculated Stargate power draw when the buffer contents changed.
* **[2026-11-24 18:58:30 COT]** Switched the build script to one-shot builds and synced the RimWorld 1.7 install.
* **[2026-11-24 18:58:30 COT]** Updated mod dependency download links.
* **[2026-11-24 18:58:30 COT]** Restored animal age summaries in the Health tab.
* **[2026-11-24 18:58:30 COT]** Fixed Stargate scenario startup after Ideology selection.
* **[2026-11-24 18:58:30 COT]** Prevented wild Timbershrooms from spawning in sealed Tok’ra caverns.
* **[2026-11-24 18:58:30 COT]** Restored the luminescent wall power helpers.
* **[2026-11-14 02:07:48 COT]** Fixed relationship duplication across gate round trips.
* **[2026-11-12 20:41:33 COT]** Captured reverse relationships in Gate Traveler snapshots.
* **[2026-11-12 20:34:46 COT]** Prevented duplicate gene IDs during Stargate imports.
* **[2026-11-06 08:40:13 COT]** Fixed relationship identity after renames and kept departed pawns Missing.
* **[2026-11-04 11:37:41 COT]** Preserved psychic bonds across Stargate travel.
* **[2026-11-04 10:56:39 COT]** Preserved pawn identities across surname changes.
* **[2026-11-04 06:37:53 COT]** Stopped stamping off-world Gate Travelers as dead.
* **[2026-11-01 12:36:31 COT]** Stopped the pawn texture atlas from crashing after an ID remap.
* **[2026-11-01 12:24:44 COT]** Prevented a crash when removing an asymmetric relation.
* **[2026-11-01 11:52:52 COT]** Stopped destroyed world-pawn records from showing as Missing.
* **[2026-10-19 10:30:54 EEST]** Kept missing relationship placeholders distinct per saved ID.
* **[2026-10-19 09:55:29 EEST]** Preserved multi-valued relations when merging relationship snapshots.
* **[2026-10-19 07:31:00 EEST]** Deduplicated relationship snapshots against incompatible live relations.
* **[2026-10-19 00:41:16 EEST]** Removed XML summary tags from source comments.
* **[2026-10-19 00:41:14 EEST]** Fixed Stargate relationship restoration for world pawns.
* **[2026-10-18 17:03:19 EEST]** Made pawn texture atlas cleanup tolerate duplicate pawn IDs.
* **[2026-10-18 17:03:17 EEST]** Fixed Royalty title faction references after cross-world Stargate travel.
* **[2026-10-18 08:37:34 EEST]** Fixed the Tok'ra Secret Lab ZPM placement and power ownership.
* **[2026-10-18 07:59:47 EEST]** Connected and paved the Janus's Lab approach.
* **[2026-10-18 07:42:25 EEST]** Restored the ZPM fallback for non-Atlantis Stargate facilities.
* **[2026-10-18 07:17:49 EEST]** Connected Janus's Lab to the Atlantis main base power grid.
* **[2026-08-30 13:25:02 EEST]** Added the Lab of Janus to the Atlantis scenario.
* **[2026-08-30 12:01:28 EEST]** [m] Code review changes.
* **[2026-08-28 17:38:55 EEST]** Adjusted the power sources in the Gate Room and Secret Lab.
* **[2026-08-28 01:51:25 EEST]** [m] Renamed Luminscent Walls.
* **[2026-08-28 01:47:52 EEST]** Migrated scenario code to DailySeedUtility.
* **[2026-08-26 22:52:05 EEST]** [m] Refreshed the README.md
* **[2026-08-13 05:04:04 EEST]** Added Illuminescent Limestone walls to light the Atlantis interiors.
* **[2026-08-09 08:55:44 EEST]** Added a disclaimer about the Stargate Atlantis scenario being incomplete.
* **[2026-08-08 21:23:50 EEST]** Preserve pawns and things in stasis while inside the event horizon.
* **[2026-08-09 08:52:28 EEST]** Rebalanced Atlantis Rising so the colonists don't starve.
* **[2026-08-09 08:44:38 EEST]** bbce23cc48
* **[2026-08-08 20:17:52 EEST]** Guarded biome plant-cache invalidation against non-nullable value types.
* **[2026-08-08 20:06:32 EEST]** Removed the redundant get_ method fallback from the research visibility hook.
* **[2026-08-08 08:27:23 EEST]** Stocked the Atlantis Rising dining room with steel shelves of packaged survival meals and shifted the table grid west.
* **[2026-08-08 08:27:23 EEST]** Shifted the Atlantis research bench placement and simplified its def lookup.
* **[2026-08-08 08:27:19 EEST]** Forced the Atlantis Gate Room entrance onto the north wall so the door always faces north.
* **[2026-08-07 21:23:25 EEST]** Removed the random Gate Room power conduits and pushed the shared vanometric cell one row south.
* **[2026-08-07 19:25:05 EEST]** Fully fleshed out the Atlantian Dining Room blueprints.
* **[2026-08-07 19:24:40 EEST]** Blueprints: Added code for conduit rings and roofs.
* **[2026-08-07 08:55:07 EEST]** FIXED: The Atlantis vanometric power cell now hugs the wall conduit ring.
* **[2026-08-07 08:15:35 EEST]** Added specific Gate Room items for Atlantis and Tok'ra bases.
* **[2026-08-07 08:15:23 EEST]** FIXED: The Gate Room power conduits are now properly in the walls.
* **[2026-08-07 03:19:05 EEST]** FIXED: Power conduits can now spawn inside inside walls.
* **[2026-08-06 23:14:22 EEST]** Skipped water-cluster seeds already claimed by earlier clusters.
* **[2026-08-06 23:01:31 EEST]** Pruned sealed edge-band cells from cavern results (Found by OpenAI Codex).
* **[2026-08-06 22:16:22 EEST]** Aligned the cavern opening with the facility entrance side.
* **[2026-08-06 13:01:46 EEST]** Fixed Atlantis maps on Rimworld v1.4+.
* **[2026-08-05 17:52:04 EEST]** Added Stargate destination chooser page for Random, Atlantis, and Tok'ra starts.
* **[2026-08-05 17:10:17 EEST]** Removed unneeded SkyAccess XML patches.
* **[2026-08-05 17:08:32 EEST]** Fixed RimWorld v1.6 Stargate rematerialization load crashes and verb rebinding.
* **[2026-08-04 23:08:50 EEST]** Fixed the Stargate scenario for Rimworld v1.2 and v1.6.
* **[2026-08-04 22:47:15 EEST]** FIXED: Only generate the Gate Room on initial Stargate Scenario maps.
* **[2026-08-04 18:34:41 EEST]** Updated Stargate load ID remapping for hediff verbs.
* **[2026-08-03 23:31:28 EEST]** Remapped imported hediff loadIDs after cross-world Stargate loads.
* **[2026-08-03 07:09:35 EEST]** Fell back unclassified Stargate prisoners to Outlanders.
* **[2026-08-02 23:11:40 EEST]** Properly transmit prisoners across the stars.
* **[2026-07-31 23:17:52 EEST]** Added Stargate facility door control scaffolding.
* **[2026-07-31 23:16:27 EEST]** Extended SoilRich lookup to RimWorld 1.3.
* **[2026-07-31 17:45:17 EEST]** Added oak trees to the Ocean biome.
* **[2026-06-21 08:29:50 COT]** [Tok'ra Base] Fixed the laying out of mineable components.
* **[2026-06-19 15:15:00 COT]** Added a Stargate mod main entry class.
* **[2026-06-19 14:29:00 COT]** Added Atlantean and Tokra terrain definitions.
* **[2026-06-19 13:45:00 COT]** Added the Secret Lab to the Tok'ra Base scenario.
* **[2026-06-19 13:00:00 COT]** Added deterministic Stargate CavernArchitect generator.
* **[2026-06-19 12:00:00 COT]** Added deterministic daily Stargate seeds.
* **[2026-06-19 11:08:00 COT]** Hooked Atlantis Rising research completion into a map-transforming homecoming event.
* **[2026-06-19 10:26:38 COT]** Added Atlantis research project definitions.
* **[2026-06-17 12:14:00 COT]** Added support for hiding research that requires an ocean base.
* **[2026-06-18 18:37:19 COT]** Added a rotatable Secret Lab furnishing layout.
* **[2026-06-18 17:52:02 COT]** Added reusable blueprint placement utilities.
* **[2026-06-17 21:22:00 COT]** Helped Daily Stargate Outpost start with no traditional colonists.
* **[2026-06-18 10:16:00 COT]** Added dynamic map resizing for specific map biomes.
* **[2026-06-17 10:37:00 COT]** Added Gate Traveler research memory and reconstruction.
* **[2026-06-16 13:26:13 COT]** Added the ZPM, and CryoRegenesis mod dependencies.
* **[2026-06-16 10:44:00 COT]** Added UnityEngine.IMGUIModule, UnityEngine.TextRendingModule module and Harmony C# references.
* **[2026-06-16 10:27:18 COT]** Fixed a Rimworld v1.2.3005 backward compatibility break.
* **[2026-06-01 12:06:19 COT]** [m] Micro changes to support git worktrees.
* **[2026-06-01 12:05:00 COT]** Added the missing Harmony dependency.
* **[2026-05-22 16:06:38 COT]** Fixed the YYYY-MM-DD daily world seed.
* **[2026-05-22 16:06:13 COT]** Added the needed Harmony dependency.
* **[2026-05-21 17:25:44 COT]** Reimplemented the cavern-connected-to-gateroom logic.
* **[2026-05-21 14:17:27 COT]** Massively refactored the cavern code from 62,500 sqrts to 1,017.
* **[2026-05-21 13:42:46 COT]** Refactored Tok'ra cavern generator: Code cleanup and contextual terrain
* **[2026-05-21 09:58:07 COT]** Moved Stargate.StargateSeedUtility to Utilities.DailySeedUtility maintaing BC.
* **[2026-05-20 22:01:39 COT]** Fixed the cavern top layer bug that overwrote the Stargate's Rich Soil zone.
* **[2026-05-20 19:46:30 COT]** Fully fixed the generation of cavern maps on IMPASSABLE.
* **[2026-05-20 02:50:21 COT]** Added the CC BY-ND v4.0 license.
* **[2026-05-20 02:35:15 COT]** [m] Deleted totally commented out files never used by me.
* **[2026-05-19 17:14:10 COT]** Fixed the generation of caverns and mineable minerals in IMPASSABLE maps.
* **[2026-05-19 01:17:38 COT]** Added a system to prevent airdrop incidents
* **[2026-05-17 17:49:28 COT]** Added comprehensive scenario for Atlantis Rising and Tok'ra for a stargate base.
* **[2026-05-12 05:49:24 COT]** Refactored stargate recall into the Stargate Operator class.
* **[2026-05-12 04:58:05 COT]** Added true-age ledger to GateTravelerImplant to track lived time, suspended time, and CryoRegenesis de-aging independently of vanilla biological age across Stargate transits.

**v11.0.0: 2025-07-08**
* **[2025-07-08 23:50:33 CDT]** Massively refactored the relationship restoration to count for existing gate traveler implants.
* **[2025-07-08 23:49:22 CDT]** Added support for Rimworld v1.6.
* **[2025-07-08 23:45:38 CDT]** Fixes for many problems with Rimworld v1.4-v1.5.
* **[2025-07-08 23:43:42 CDT]** [m] Added debug log.warnings to help the v1.6 port.
* **[2025-07-08 18:55:23 CDT]** Removed some XML interferring with other mods.
* **[2025-07-08 18:11:12 CDT]** Majorly improved ./build.sh to handle XML changes as well.
* **[2025-07-08 18:05:17 CDT]** Reorganized the source code per the Better Rimworlds standard layout.

You can also read the full [CHANGELOG.md](CHANGELOG.md).

## Contributors

This mod is forked off of the incredible engineering work by Jaxxa in his [**ED-Stargate mod**](https://github.com/jaxxa/ED-Stargate).
I asked him for years to port this to A16, but then I learned C# and ported it myself ;-)

Then I made it even better!
