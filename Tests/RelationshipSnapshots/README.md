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
