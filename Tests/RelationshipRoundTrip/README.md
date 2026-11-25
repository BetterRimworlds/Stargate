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
# Retained offworld lifecycle regressions

`OffworldLifecycleTests.cs` runs alongside every existing case:

```sh
dotnet run --project Tests/RelationshipRoundTrip/RelationshipRoundTrip.csproj
```

It covers living human retention, non-bonded animal destruction-path selection,
both directions of a one-sided animal Bond, bonded-animal return, the Suspended
and Social-card Offworld hooks, and 30 travelers making 100 round trips with
different numeric IDs each time. Every trip checks holder ownership, canonical
record counts, home and traveler-owned relationships, inter-traveler references,
and removal of superseded holder entries. Numeric-ID-only and ambiguous GUID
matches cannot consume an offworld record.

Ambiguous imports now fail closed: duplicate incoming traveler GUIDs, or a GUID
already owned by a living untracked resident, are rejected. XML preflight checks
the buffer before deserialization can register archive pawns or consume load IDs;
the in-memory reconciliation entry point validates the complete batch too. No
clone is silently merged or assigned a new identity. Outbound retention batches
are validated before the save callback, so duplicate, missing, already-retained,
and repeated-transmission identities cannot publish a consumable buffer. Tests
assert no save callback or holder mutation for rejected outbound batches.

Memory regressions cover `Thought_Memory.otherPawn` references on residents,
retained pawns, and the entire inbound team. References are retargeted even when
numeric IDs change, including every one of the 100 team round trips.

The holder's deep-scribe field and owner reconstruction are exercised using a
test double. This is **not** an actual RimWorld XML save/load test: cross-reference
resolution, Harmony application, paused age/health over elapsed game ticks, and
the rendered Social tab need an in-game smoke test. Save while the team is absent,
reload, advance time, verify Offworld status and unchanged biological ages/health,
then return the team twice and inspect the save's offworld holder/world-pawn counts.

Build without deploying or touching installed mods/saves (repeat for 1.2–1.6):

```sh
dotnet build Source/Stargate.csproj --configuration 'Release v1.6' --no-restore -p:OutputPath=/tmp/opencode/stargate-offworld/v1.6/
```
