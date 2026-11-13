# Relationship snapshot regression checks

Run with the .NET 10 SDK (no game runtime or NuGet test packages required):

```sh
dotnet run --project Tests/RelationshipSnapshots/RelationshipSnapshots.csproj
```

Compiles the production reconciliation helper against minimal pawn/snapshot doubles.
Covers legacy divorce repair (including already-saved ExSpouse), empty trackers,
partial two-parent trackers, counterpart scoping, remarriage, breakup, compatible
history/modded relations, and reciprocal snapshot restoration in either order.
The order checks model the service's merge/guard/add loop and vanilla reflexive
addition; they are not an in-game integration test of the full pawn service.

The resolver cases cover surname changes, gender and first/nick mismatches,
reused IDs, stable generated-placeholder IDs, and asymmetric reflexive relation
repair including reverse-edge timestamps, back references, cache refreshes, and
duplicate prevention. The doubles model only the production fields and methods
used by these checks; they do not validate RimWorld's full social worker or
save/load behavior.

The imported-loadID cases compile the production remapper and cover endogenes,
xenogenes, duplicate IDs across distinct inbound pawns, corpse inner pawns,
repeated pawn references, absent gene/health trackers, null entries and allocator,
unchanged destination genes, and continued hediff remapping. Destination and
incoming gene IDs above the allocator counter must be skipped, including for the
next vanilla allocation. These are focused doubles, not a game save/load test.

Allocator regressions independently place map/world destination IDs above the
inbound maximum, and verify constant-time advancement for billion-scale and
near-limit IDs. The double mirrors vanilla's reset at `int.MaxValue`; exhausted
IDs/counters and insufficient batch space must throw before mutating anything.
The importer advances the private `nextGeneID` counter by reflection, then uses
`GetNextGeneID()` for assignments. It reserves room for the whole batch and one
subsequent allocation without triggering vanilla's reset; exhausted ranges fail
explicitly rather than wrapping or silently retaining colliding IDs.
