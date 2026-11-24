# Save relationship repair

`python3 Tools/repair_save_relationships.py SAVE` prints a dry-run Markdown report.
It does not write anything by default. The tool uses only the Python standard
library and accepts UTF-8 RimWorld XML (including BOM and CRLF).

Write a reviewable candidate and a report to new, distinct paths:

```sh
python3 Tools/repair_save_relationships.py SAVE --output /tmp/candidate.rws --report /tmp/relationships.md
```

After reviewing the report, pin the reported **input** hash when applying:

```sh
python3 Tools/repair_save_relationships.py SAVE --apply --expected-sha INPUT_SHA256
```

Apply creates an exclusive timestamped backup beside the save and atomically
replaces the save with the validated candidate, preserving permissions and
filesystem metadata (including extended attributes supported by `copystat`).
An unchanged candidate creates no backup. Existing artifacts, symlinks (including
dangling links), colliding paths, and changed inputs are rejected. Parent
artifact directories must already exist. `--apply` and `--output` are exclusive.

Matching uses exact race definition, normalized gender (including missing),
faction, kind, nested childhood/adulthood stories, and integer birth ticks.
Names may change. Both stories and birth are required; animals and incomplete
identities are deliberately excluded. Only direct `worldPawns/pawnsDead` records
with their own GateTravelerImplant qualify as ghosts. Corpse-contained, dead,
and destroyed records cannot be live matches. Ambiguous candidates and multiple
ghosts selecting one live identity are skipped.

A ghost is removed only when all its unique outgoing social and implant
snapshot keys already exist on the live record after the tentative mappings.
These checks repeat until stable; mappings creating self-links are skipped.
Full XML-decoded `Thing_ID` leaf references are retargeted throughout the save;
numeric pawn IDs are changed only in an owned implant's relationships.
Duplicates are removed within each individual relationship container, preserving
distinct relation definitions and parent identities. Existing canonical target
rows win; otherwise the latest `startTicks` wins. Snapshot canonical metadata
also wins. Formatting outside edited spans is preserved.

The report lists mappings, surviving replacement/removal counts, skipped
identities, and actual per-owner before/after social and snapshot records,
including dates and metadata. Candidate checks cover XML validity, preserved
map pawn IDs, missing ghost references, retained unique relationship keys,
and idempotence. This tool does not infer missing family relationships or
resolve uncertain identities. Concurrent writes after the final hash check
cannot be excluded without cooperation from the game: close the game before
applying.

Focused tests:

```sh
python3 -m unittest discover -s Tests/SaveRelationshipRepair -p 'test_repair_save_relationships.py' -v
```
