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

**v10.5.0: 2025-06-21**
* **[2025-06-21 04:15:34 CDT]** [m] Fixed a regression where the game would freeze if a buffer contained no pawns and only things.
* **[2025-06-19 05:53:52 CDT]** Radically refactored stargate relationships.
* **[2025-06-17 11:46:26 CDT]** Moved a lot of the receiving matter logic to the Stargate Buffer.
* **[2025-06-17 11:43:17 CDT]** Don't require power at all if stored mass is less than 1,000 kg.
* **[2025-06-17 11:31:02 CDT]** Improvements to the build system. Targetting .NET 4.72.
* **[2025-06-13 05:54:10 CDT]** The Stargate no longer casts a shadow.
* **[2025-05-26 06:44:59 CDT]** Now the Gate Traveler brain implant is ignored by Body Purists.
* **[2025-03-15 21:26:59 CST]** Improved the stability and performance of the Stargate system.
* **[2025-03-15 21:08:04 CST]** Converted the legacy project file to the SDK-style format.
* **[2025-03-15 18:53:25 CST]** Completely rewrote FindingThings to modern C# v10 standards and conciseness.
* **[2025-03-15 13:28:56 CST]** Migrated to .NET v9.0 and the Better Rimworlds build system.
* **[2025-03-05 22:03:43 CST]** Migrated to .NET v8.0 and C# v10.
* **[2025-02-15 14:33:11 CST]** [m] Added a link to the demo video.


**v10.0.0: 2025-02-13**
* **[2025-02-13 17:26:19 CST]** Rebuild relationships when a pawn comes through the Stargate.
* **[2025-02-12 10:30:18 CST]** Remove any ghost WorldPawns for all transmitted pawns. origin/relationships-redux.2, origin/relationships-redux, relationships-redux.2, relationships-redux
* **[2025-02-12 10:25:43 CST]** Completely reimplemented relationships to being stored inside each Pawn's Gate Traveler brain implant.
* **[2025-02-12 10:02:48 CST]** Added the Gate Traveler brain implant.
* **[2025-02-12 05:17:46 CST]** Introduce GenerateMissingRelationshipRecord for missing pawn relationships
* **[2025-02-09 08:39:40 CST]** Animals training is no longer reset by gate travel.
* **[2025-01-24 22:52:39 CST]** Fixed a reversion: Stargate's wormhole shows immediately on resources being sent through.
* **[2024-05-30 00:41:53 CDT]** More tweaks to hopefully address lack of training transfer in animals.
* **[2024-05-30 00:41:27 CDT]** Try to skip but continue when a particular Thing cannot be transmitted.
* **[2024-05-29 23:47:23 CDT]** Don't require extra power for incoming wormholes' Stargate Buffer.
* **[2024-05-27 23:35:21 CDT]** Fixed a reversion where animals couldn't be transmitted.
* **[2024-05-27 23:14:08 CDT]** Refactored power draw logic.
* **[2024-05-20 05:12:37 CDT]** Added enhanced logging to try to solve powering up bugs.
* **[2024-05-20 00:30:02 CDT]** Added more compat for transferring Humans between Rimworld v1.4 and v1.5 to v1.2 and v1.3.
* **[2024-05-09 00:10:46 CDT]** Fixed Rimworld v1.2 compatibility.

**v9.1.0: 2024-05-07**
* **[2024-05-07 01:14:20 CDT]** [major] Effectively cured Stargate Psychosis (!!!).
* **[2024-05-07 01:13:08 CDT]** [m] Reduced the size of the wormhole icon (from 1.56 MB to 31 KB (-98%)).
* **[2024-05-07 00:18:59 CDT]** [major] Found the cure for Animal Stargate Psychosis!
* **[2024-05-06 23:56:35 CDT]** Fixed a major edgecase when the Stargate tried to charge with no batteries pn the power grid.
* **[2024-05-06 23:55:49 CDT]** [m] Cosmetic edits to the definition files and README.
* **[2024-05-06 23:55:17 CDT]** Fixed some bugs with the stored mass not resetting when appropriate.
* **[2024-05-06 23:54:33 CDT]** Shuffled the offworld gate psionic curses to their own class.

**v9.0.0: 2024-03-21**
* **[2024-03-21 18:44:28 CDT]** **[Major]** Upgraded to Rimworld v1.5.
* **[2024-03-21 18:41:38 CDT]** Fixed a bug where local teleports didn't work correctly with an offworld team.
* **[2024-03-21 18:36:47 CDT]** Brought in the new Power-needs code from DeMaterializer.
* **[2024-03-21 16:39:41 CDT]** **[Major]** Made the Stargate UI gizmos dynamic based on the state of the stargate network.
* **[2024-03-21 04:46:32 CDT]** Shifted to the BetterRimworld CI/CD system.
* **[2024-03-20 21:08:57 CDT]** Added sounds to the Stargate.
* **[2024-03-20 03:42:52 CDT]** Disable power toggle on the Stargate, as it doesn't make sense.
* **[2024-03-20 03:37:47 CDT]** Fixed a bug where colonists couldn't be recalled after a local teleport.
* **[2024-03-12 05:57:00 CDT]** Make the Stargate require more and more power, 2 kW for every 1 kg in the Stargate buffer over 1,000 kg.
* **[2024-02-17 11:08:29 CST]** Added to Steam Workshop.

**v8.1.0: 2023-09-02**
* **[2023-09-02 23:00:35 CDT]** Fixed a terrible bug where Colonists without weapons get stuck in the Stargate Buffer.
* **[2023-09-02 22:57:36 CDT]** Do not destroy the Transdimensional Stargate until the entire buffer is emptied.

**v8.0.2: 2023-07-28**
* **[2023-07-28 17:30:51 CDT]** Fixed relationships reassignment on gate travel.
* **[2023-07-28 17:30:28 CDT]** Increased the stargate buffer to 5000 items.

**v8.0.1: 2023-06-16**
* **[2023-06-16 14:48:57 CDT]** Fixed a bug where the Stargate would not power up without a battery on the grid.

**v8.0.0: 2023-06-07**
* **[2023-05-22 18:50:19 CDT]** **[Major]** Added compilation support for Rimworld v1.4.
* **[2023-05-22 18:54:13 CDT]** Fixed a bug where Stargates from other instances of RimWorld interfered with one another.
* **[2023-05-22 18:57:44 CDT]** **[Major]** Completely reworked Power: Now increases based on Power Availability.
* **[2023-05-22 19:04:32 CDT]** **[Major]** Automatically add resources to the Stargate that surround it.
* **[2023-05-22 19:05:30 CDT]** [m] Removed some Stargate Psychosis fixes that are fixed elsewhere now.
* **[2023-05-22 19:06:55 CDT]** Fixed bugs with the local teleportation mechanism.
* **[2023-05-22 19:11:08 CDT]** **[Major]** Properly fixed Stargate Psychosis and fully remove Pawns after going through the stargate.
* **[2023-05-22 19:11:45 CDT]** Add Pawns to the top of the Stargate Buffer to ensure they're always exited first.
* **[2023-05-22 19:12:20 CDT]** Allow an unlimited number of Pawns through the stargate, because there are no stack issues.
* **[2023-05-22 20:54:13 CDT]** [m] Updated the deploy script.
* **[2023-05-22 20:55:35 CDT]** Added more prereq tech: Quantum Teleportation and Quantum Storage.
* **[2023-06-03 03:32:18 CDT]** Now, the colonists are removed from the top Colony Bar when they're transmitted.

**v7.0.0: 2022-10-21**
* Developed THE ACTUAL CURE for Stargate Psychosis!!!
* Arranged it so that the number of pawns doesn't count towards the total Stargate buffer.
* Added functionality to rebuild pawn relationships after gating.
* Reworked the re-adding of relationships across stargate jumps.
* Majorly refactored how relationships are loaded and rebuilt.
* Reduce the Stargate's power draw to 0 when fully charged.
* Move each existing Stargate buffer backup to its own file.
* Majorly refactored the transmission of Gate contents from the Stargate itself into the Stargate Buffer.
* Refactored the Stargate Recall() method.
* Removed the extremely deprecated ability to define the Stargate.xml path from in the ThingDef XML.
* Removed debug code.
* YESS!! I got everything working!

**v6.5.0: 2022-02-10**
* Migrated the build system to Linux.
* Refactored the namespaces from Enhanced_Development to BetterRimworlds.
* Refactored the Stargate.xml file location to be OS independent.
* Completely reimplemented the StargateBuffer mechanism so that buffer items are saved with the saved games.
* Reset the Guilty tag of Humans who come through the gate.
* Fixed viewing of the contents of the Stargate's outgoing buffer.
* Upgrade to .NET Framework v4.8.
* Fixed the Transdimensional Stargate.
* Upgraded to Rimworld v1.3.
* Refactored "colonists" to "pawns".
* Persist hediffs through gate rematerialization.
* An attempt to cure Animal Stargate Psychosis.
* Adjust the pawn's chronological age by time diffs of the origin + destination stargates.
* Misc. changes.

**v6.1.0: 2021-10-30**
* Automatically recall items Transdimensional Gates on activation.
* Fixed: Prevent the Stargate from demolecularizing bionics.
* Fixed: Recalled animals won't "collapse due to extreme exhaustion" anymore.
* Offset pawns' chronological age in reference to the time differential of when they entered the stargate.

**v6.0.0: 2021-08-10**
* Upgraded to C# v8.0.
* Disorient, sicken or kill nearly every pawn on the map after activating an Transdimensional Stargate.
* [Fixed] Fixed Humans being afflicted with Wormhole Insanity Disorder.
* Created a new StargateBuffer to hold Things in Rimworld v1.0 fashion.
* Stop drawing power if the circuits are full.
* Added a Stargate Network system.
* Added Teleportation between on-world gates.
* Changes necessary for Rimworld v1.2.
* Made Stargates substantially more expensive to build.
* [Fixed] Colonists' max-XP-per-day now resets after jumping through a gate.
* You can now view the contents of the Stargate's outgoing buffer!
* Limit the number of item sets held in the stargate buffer to 500.

**v5.0.0: 2020-08-06**
* Made the Stargate research much more difficult to achieve.
* Added the single-use Transdimensional Stargate.
* The Off-world Gate will no longer allow outgoing travel.
* The Off-world Gate now falls into ruin upon the first off-world recall.
* The cost for constructing the Stargate has been greatly, and appropriately, increased.
* Only one Transdimensional Gate is allowed per area.
* Lots of code cleanup.

**v4.4.0: 2020-08-06**
* v1.0 Update (v1.0.2559)
* Fixed the "inspect string for * contains empty lines" console error.
* Fixed all of the "can't assign items to a faction" error messages.
* Fixed the bug since B19 where colonists went *crazy* if they had ever been drafted.

**v4.3.0: 2020-08-05**
* Beta 19 Update (v0.19.2009)

**v4.2.0: 2020-08-05**
* Beta 18 Update (v0.18.1722)

**v4.1.0: 2020-08-05**
* Alpha 17 Update (v0.17.1557)

**v4.0.0: 2020-08-05**
* Officially ported the mod to the Better Rimworlds organization as a member project.

**v3.0.0: 2020-08-04**
* Alpha 16: Reworked the Offworld Gate so that when it's activated, all higher
  lifeforms on the map are damaged by a huge psionic blast.

**v2.5.0: 2020-08-03**
* Alpha 16 Update (lots of small compatibility changes, esp regarding multiple maps).

**v2.0.3: 2020-08-03**
* Alpha 15 Update (only had to change the supported version number)

--------------------------------------------------------------------------------------
* Officially forked from jaxxa/ED-Stargate.
--------------------------------------------------------------------------------------

**v2.0.2: 2016-08-27** [by Jaxxa]
* Building against 1249

**v2.0.1: 2016-07-26** [by Jaxxa]
* Fix for potentially not loading Graphical Resources on loading a saved game.

**v2.0.0: 2016-07-17** [by Jaxxa]
* Alpha 14 Update

**v1.0.1: 2016-05-29** [by Jaxxa]
* Fixing crash when loading with Stargates that locally have things in the Buffer.

**v1.0.0: 2016-04-21** [by Jaxxa]
* Initial Release
