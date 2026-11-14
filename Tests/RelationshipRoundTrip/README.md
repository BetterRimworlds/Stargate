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

This is a deterministic helper harness, not a full RimWorld Scribe lifecycle
test. The production assembly is additionally built for RimWorld 1.2 through 1.6.
