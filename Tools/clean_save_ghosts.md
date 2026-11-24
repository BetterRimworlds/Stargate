# Remove world-pawn ghosts (PHP CLI)

Requires PHP 8.1+ with DOM/libxml. Close RimWorld first. Works on a supplied
`.rws` save, not Stargate's external buffer. No game/mod installation is needed.

```sh
php Tools/clean_save_ghosts.php --dry-run /path/to/2026-08-31b.rws
php Tools/clean_save_ghosts.php /path/to/2026-08-31b.rws
```

Dry-run parses and plans only: no writes or backups. Actual cleanup first creates
an exclusive, byte-for-byte, SHA-256-verified backup alongside the save:
`2026-08-31b-20261114_153045.rws` (local time). A same-second collision aborts;
it never overwrites a backup. Only after verification does a same-directory
temporary file replace the original atomically. Permissions are retained.
Malformed or unsupported saves fail preflight without backups. An unchanged
save is not rewritten and gets no unnecessary backup. JSON lists deleted IDs,
canonical targets and reference-edit counts. Exit 0 means success (including
no changes); exit 1 means error, with an explanatory stderr message.

## Deliberately narrow scope

Only real serialized pawn objects in direct `world/worldPawns/*/li` collections
are deleted, and only when `map=-2` (RimWorld's serialized Destroyed sentinel), and health is Mobile
(including omitted default) or Down. No `destroyed` boolean element is required;
an explicit boolean conflicting with the map sentinel is rejected. Live canonical
candidates must not have `map=-2`. **Dead pawns, including genuine deceased
parents, and implant `deadPawns` historical records are preserved.** RimWorld
stores destroyed-but-not-dead departure copies in `worldPawns/pawnsDead`, so
that collection is searched too; the container alone is not treated as proof of
death. Ghost-like objects in unsupported nested holders cause an error, not
speculative deletion.

References are retargeted only to a unique living object with the exact same
object ID or persistent GateTravelerImplant traveler GUID; conflicting IDs or
GUIDs abort. Names and birth ticks are never identity evidence. Without proof,
direct relationship entries, memories, tales, keep-list entries and implant
numeric relationship rows referencing a ghost are removed; playerSettings/master
is nulled. Both owner and pawn endpoints of implant snapshots are checked.
Unknown reference schemas (including quest/mod-specific fields) abort before
writing rather than leave knowingly dangling references. Substrings in prose
are never replaced. Deleted ghosts' own outgoing history is not reconstructed:
this cannot recover lost kinship or infer which same-named historical copy was
the same person. Review the dry-run and retain the backup.

XML is parsed without external resolution; DTD/entities and namespaces are
rejected. DOM serialization can change XML formatting while preserving comments
and the declared encoding. This is an in-memory tool: allow several times the
save size in RAM. Symlinks and hard links are refused. Locks are advisory: do not
run concurrently with the game or another editor; the final source identity/hash
check detects ordinary external changes but is not a hostile-writer guarantee.
Numeric identifiers outside the known implant relationship schema cannot be
inferred safely and are not searched/replaced globally. A failed write may leave
a backup (possibly partial if backup creation itself failed); the original is
not replaced. Save ownership is not transferred to another user.

Focused synthetic tests (never access real saves):

```sh
php -l Tools/clean_save_ghosts.php
php -l Tests/SaveRelationshipRepair/test_clean_save_ghosts.php
php Tests/SaveRelationshipRepair/test_clean_save_ghosts.php
```
