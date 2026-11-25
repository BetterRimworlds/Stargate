# Relationship round-trip regression harness

Run `dotnet run --project Tests/RelationshipRoundTrip/RelationshipRoundTrip.csproj`.

The harness compiles the production `StargateRelation`, `StargateTravelIdentity`,
`StargateRelationshipService`, and `PawnThingIdClashPolicy` sources against small
Verse/RimWorld doubles. It covers:

* the pre-fix control: a destroyed departure copy survives and a second Spouse
  row is added to the live pawn;
* the fixed path: the departure copy is recognised by `travelerId`, references
  are retargeted, the ghost is removed, and one Spouse row remains;
* legacy records without `travelerId`, matched by complete birth/backstory
  fingerprint;
* a genuinely different living pawn with the same ThingID (the arrival is
  remapped, the living pawn is preserved);
* ambiguous destroyed copies (both retained, arrival remapped);
* exact duplicate direct rows normalised while distinct Parent targets survive;
* legacy split migration (destroyed 733263 into live 3675077 with a changed
  nickname).
* dead archive selection/registration, existing destroyed-dead destination reuse,
  exact ThingIDs despite identical names, living archive rejection and no spawning;
* repeated unresolved departures, missing living endpoints, and resolved relationships
  deliberately removed in play;
* capture/clone/restore timestamps, directed reciprocal timestamps, legacy defaults,
  idempotence and snapshot restoration without romance lifecycle callbacks or
  indiscriminate removal of legitimate ExSpouse history.

This is a deterministic helper harness, not a full RimWorld Scribe lifecycle
test. In particular, the actual SaveThings XML/Scribe load lifecycle and implant
ExposeData require in-game validation. Production builds must redirect OutputPath
away from the configured /rimworld mod folders when validating without deployment.
