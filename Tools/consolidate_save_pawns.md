# Selectively consolidate historical pawns

Requires PHP 8.1+ CLI with DOM/libxml; no Composer packages. Close RimWorld and
other save editors before writing. This tool handles `.rws` saves, not the
external Stargate buffer. Existing `clean_save_ghosts.php` is a separate tool.

```sh
php Tools/consolidate_save_pawns.php /path/to/save.rws
php Tools/consolidate_save_pawns.php /path/to/save.rws --json
php Tools/consolidate_save_pawns.php /path/to/save.rws --interactive
php Tools/consolidate_save_pawns.php /path/to/save.rws --merge=Human123:Human456 --dry-run
php Tools/consolidate_save_pawns.php /path/to/save.rws --merge=Human123:Human456 --apply
```

The root launcher sets PHP's memory limit to 2 GiB and forwards all arguments:

```sh
./fix-relationships /path/to/save.rws --interactive
./fix-relationships /path/to/save.rws --interactive --dry-run
./fix-relationships --help
```

Pass `--interactive` for manual per-group choices. Without flags, the launcher
automatically merges each unambiguous duplicate group, shows the planned merges,
and asks `Fix the entire file? [y/N]`. Explicit `--json`, `--merge`, `--apply`,
and `--dry-run` options retain their normal behavior.

**Automatic mode never writes without confirmation.** Each `--merge=SOURCE:SURVIVOR`
explicitly removes just SOURCE and redirects its references to SURVIVOR. Repeat it
for additional sources. Without `--apply`, mappings are validated but never
written. A plain `SAVE.rws` run builds an automatic plan: in each group with
exactly one living current pawn, that pawn survives and every other mergeable
member is removed. Groups with no living current pawn, multiple living current
pawns (possibly distinct people), race conflicts, or assignment conflicts are
skipped. The planned merges are shown, then `Fix the entire file? [y/N]` is asked;
answering `y` writes the whole plan without further prompts. Interactive mode
asks for each group directly and then confirms. Both confirmation prompts read a
single key without Enter, and only a lowercase `y` means yes. Every other key,
including `Y`, Enter, or end-of-input, means no. `--interactive --dry-run` only
plans.
There is intentionally no unreferenced delete-without-survivor operation.

Reports show IDs, full serialized name (including nick), XML holder path, map,
actual health/dead state, childhood/adulthood, GUID and confidence. Exact names
produce possible matches; changed childhood/backstories lower confidence.
Shared traveler GUIDs also find renamed pawns. Additional **low-confidence,
review-only** pairs use an exact first name and race, no explicit gender conflict,
and a shared nonempty birth surname or childhood/adulthood. This tolerates changed
nicknames, married surnames and childhoods when birth surname still agrees (for
example Jacob Aparock → Jacob Pecs Aparock and Clara Aparock → Clara Clara Hicks).
Omitted gender is reported as unknown, not asserted equal. First name alone is
insufficient. Automatic mode still only merges groups with a single living current
survivor; use `--interactive` or `--merge` for anything ambiguous.
Fuzzy first names are not matched:
Frederick and Fredrik are not evidence of a shared identity. Multiple current
living same-name pawns (such as the two Shaunas) are flagged as potentially
distinct. Genuine dead pawns are flagged and require their own explicit source
selection. `pawnsDead` alone does not prove death: RimWorld also places destroyed,
mobile historical copies there. `map=-2` indicates historical/destroyed status;
an offworld holder with `map=-1` can be the authoritative survivor.

## Consolidation semantics

* Targets must be living, not `map=-2`, and the same race. Conflicting GUIDs,
  ambiguous object IDs/numeric IDs, chained mappings and missing targets fail.
  Corpse-contained sources are refused: deleting only `innerPawn` would leave an
  invalid corpse. Corpse consolidation is not supported.
* Exact `Thing_ID` scalar references throughout the XML are redirected, including
  quests, memories and logs. Numeric replacements apply **only** to `owner` and
  `pawn` in GateTravelerImplant `relationships/li`; arbitrary numbers are untouched.
* Outgoing directed `Parent` rows and Parent implant snapshots are unioned into
  the survivor. Incoming rows are redirected. Parent direction is never inverted.
  Legacy omitted/`-1` snapshot owners mean the original implant holder; explicit
  owners retain their direction. A snapshot targeting its holder is valid when
  its owner is another pawn. True self rows and duplicate directed rows are removed.
* Existing survivor active romance (Spouse/Lover/Fiance), including incoming
  partner rows, wins over conflicting redirected active or ex rows/snapshots.
  Other outgoing historical relationships are not copied. Skills, inventory,
  memories and other source-owned data are discarded rather than merged.
* Referenced nested source objects (such as gear IDs) cause refusal instead of
  dangling references. Unreferenced source-owned objects disappear with the pawn.

## Writes and limits

DOM validates XML; a byte-offset tokenizer applies surgical edits, retaining
untouched formatting, comments, quoting and line endings. Added Parent snapshot
rows are DOM-serialized. Supported input is UTF-8 without DTD/entities or XML
namespaces. Unsupported attribute/mixed-content pawn references fail preflight.
Parent union creates a missing survivor `relations/directRelations` container, or
a missing `relationships` container on an existing GateTravelerImplant. Duplicate
rows keep the first row (survivor rows precede copied rows); metadata is not
combined.
Normalization runs over direct/implant relationship rows in the resulting save.
Unknown mod numeric-reference schemas cannot be inferred or globally remapped.
Detection is a review aid, not proof of identity, and does not fuzzy-match names.

Successful writes first exclusively create and SHA-256 verify the byte-exact
`SAVE.rws.before-pawn-consolidation-YYYYmmdd_HHMMSS.bak` (UTC). Name collisions
abort. The replacement is synced and renamed atomically in the source directory;
file permissions are preserved. Malformed/unsupported plans fail before backup.
Source identity/hash is rechecked before rename. Locks are advisory, so do not
edit concurrently. Symlinks/hardlinks are rejected. A write failure can leave a
backup, but does not deliberately replace the original with partial data.
Read-only listing skips the all-element byte-span index and retains only pawn
element wrappers; the actual `2026-08-31c.rws` listing was verified with PHP's
128 MiB limit. Interactive/merge planning builds byte indexes and holds several
parsed copies; large saves need ample RAM and may need a larger PHP limit, e.g.
`php -d memory_limit=2G Tools/consolidate_save_pawns.php SAVE.rws --interactive`.
Exit status is 0 on success (including list/no write), 1 on error.

## Focused synthetic tests (no real save access)

```sh
php -l Tools/consolidate_save_pawns.php
php -l Tests/SaveRelationshipRepair/test_consolidate_save_pawns.php
php Tests/SaveRelationshipRepair/test_consolidate_save_pawns.php
```
