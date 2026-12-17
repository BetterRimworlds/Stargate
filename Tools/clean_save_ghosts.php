#!/usr/bin/php -d memory_limit=-1
<?php
/** Standalone conservative world-pawn cleanup; requires ext-dom. */
declare(strict_types=1);

function ghostChild(DOMElement $node, string $tag): ?DOMElement
{
    foreach ($node->childNodes as $child) {
        if ($child instanceof DOMElement && $child->tagName === $tag) { return $child; }
    }
    return null;
}

function ghostValue(DOMElement $node, string $path): string
{
    foreach (explode('/', $path) as $part) {
        $node = ghostChild($node, $part);
        if ($node === null) { return ''; }
    }
    return trim($node->textContent);
}

function ghostAncestors(DOMNode $node): array
{
    $result = [];
    for ($p = $node->parentNode; $p instanceof DOMElement; $p = $p->parentNode) { $result[] = $p; }
    return $result;
}

// Traverse without building a full-document XPath node set: large saves can
// exhaust memory when //* materializes hundreds of thousands of nodes.
function ghostForEachElement(DOMElement $node, callable $visit): void
{
    $visit($node);
    foreach ($node->childNodes as $child) {
        if ($child instanceof DOMElement) { ghostForEachElement($child, $visit); }
    }
}

function ghostHasUniquePath(DOMElement $node, array $path): bool
{
    foreach ($path as $tag) {
        $next = null;
        foreach ($node->childNodes as $child) {
            if (!$child instanceof DOMElement || $child->tagName !== $tag) { continue; }
            if ($next !== null) { return false; }
            $next = $child;
        }
        if ($next === null) { return false; }
        $node = $next;
    }
    return true;
}

function ghostPlan(string $raw): array
{
    if (!class_exists('DOMDocument')) { throw new RuntimeException('PHP ext-dom is required.'); }
    if (preg_match('/<!DOCTYPE|<!ENTITY/i', $raw)) { throw new RuntimeException('DTD/entity declarations are unsupported.'); }
    $doc = new DOMDocument();
    $doc->preserveWhiteSpace = true;
    $previous = libxml_use_internal_errors(true);
    try {
        if (!$doc->loadXML($raw, LIBXML_NONET | LIBXML_COMPACT)) { throw new RuntimeException('Invalid XML.'); }
        // Encoding-independent check: byte scanning alone misses UTF-16 DTDs.
        if ($doc->doctype !== null) { throw new RuntimeException('DTD/entity declarations are unsupported.'); }
    } finally { libxml_clear_errors(); libxml_use_internal_errors($previous); }
    if ($doc->documentElement->tagName !== 'savegame' || !ghostHasUniquePath($doc->documentElement, ['game', 'world', 'worldPawns'])) {
        throw new RuntimeException('Expected savegame/game/world/worldPawns.');
    }
    $pawns = []; $ghosts = []; $live = []; $liveById = [];
    ghostForEachElement($doc->documentElement, static function (DOMElement $pawn) use (&$pawns, &$ghosts, &$live, &$liveById): void {
        if ($pawn->namespaceURI) { throw new RuntimeException('XML namespaces are unsupported.'); }
        if (ghostChild($pawn, 'id') === null || ghostChild($pawn, 'def') === null || ghostChild($pawn, 'healthTracker') === null) { return; }
        $id = ghostValue($pawn, 'id');
        if ($id === '') { return; }
        $pawns[$id][] = $pawn;
        $state = ghostValue($pawn, 'healthTracker/healthState');
        $dead = in_array(strtolower($state), ['dead', '2'], true);
        // RimWorld serializes Destroyed as the map index sentinel, not a bool.
        $destroyed = ghostValue($pawn, 'map') === '-2';
        $explicitDestroyed = strtolower(ghostValue($pawn, 'destroyed'));
        if ($explicitDestroyed !== '' && $explicitDestroyed !== ($destroyed ? 'true' : 'false')) {
            throw new RuntimeException("Conflicting destroyed/map schema for $id.");
        }
        $world = false; $corpse = false;
        foreach (ghostAncestors($pawn) as $ancestor) {
            if ($ancestor->tagName === 'worldPawns') { $world = true; }
            // pawnsDead is RimWorld's world-pawn pool for destroyed records. It
            // also contains genuine corpses and dead pawns, so those are filtered
            // by health state below; the container itself is not proof of death.
            if (in_array($ancestor->tagName, ['corpse', 'innerPawn', 'deadPawns'], true) || str_ends_with($ancestor->getAttribute('Class'), 'Corpse')) { $corpse = true; }
        }
        if ($destroyed && !$dead && !$corpse) {
            if (!$world || $pawn->tagName !== 'li' || $pawn->parentNode->parentNode->nodeName !== 'worldPawns') {
                throw new RuntimeException("Ghost-like pawn $id in unsupported nested holder.");
            }
            if (!in_array($state, ['', 'Mobile', 'Down', '0', '1'], true)) { throw new RuntimeException("Unknown health state for $id."); }
            $ghosts[$id][] = $pawn;
        } elseif (!$dead && !$destroyed && !$corpse) {
            $live[] = $pawn;
            $liveById[$id][] = $pawn;
        }
    });
    $guidCache = [];
    $guid = static function (DOMElement $p) use (&$guidCache): string {
        $key = spl_object_id($p);
        if (array_key_exists($key, $guidCache)) { return $guidCache[$key]; }
        $values = [];
        $health = ghostChild($p, 'healthTracker');
        $set = $health === null ? null : ghostChild($health, 'hediffSet');
        $hediffs = $set === null ? null : ghostChild($set, 'hediffs');
        if ($hediffs !== null) {
            foreach ($hediffs->childNodes as $li) {
                if (!$li instanceof DOMElement || $li->tagName !== 'li') { continue; }
                $implant = false;
                foreach ($li->childNodes as $child) {
                    if ($child instanceof DOMElement && $child->tagName === 'def' && $child->textContent === 'GateTravelerImplant') { $implant = true; break; }
                }
                if (!$implant) { continue; }
                foreach ($li->childNodes as $n) {
                    if (!$n instanceof DOMElement || $n->tagName !== 'travelerId') { continue; }
                    $v = strtolower(trim($n->textContent));
                    if ($v !== '' && !preg_match('/^(?:[a-f0-9]{32}|[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12})$/D', $v)) { throw new RuntimeException('Malformed traveler GUID.'); }
                    if ($v !== '') { $values[str_replace('-', '', $v)] = true; }
                }
            }
        }
        if (count($values) > 1) { throw new RuntimeException('Conflicting traveler identities.'); }
        return $guidCache[$key] = (string) (array_key_first($values) ?? '');
    };
    // Build GUID buckets only when a ghost actually needs GUID matching. The
    // original scan short-circuited same-ID candidates, so defer those GUIDs
    // until a different-ID ghost needs them (or the conflict check below does).
    $liveByGuid = []; $guidIndexBuilt = false; $deferredGuid = []; $deferredId = null;
    $indexGuid = static function (DOMElement $pawn) use ($guid, &$liveByGuid): void {
        $value = $guid($pawn);
        if ($value !== '') { $liveByGuid[$value][] = $pawn; }
    };
    $mapping = []; $numeric = []; $removed = []; $retargeted = 0; $nulled = 0; $rows = 0;
    foreach ($ghosts as $id => $copies) {
        if (count($copies) !== 1) { throw new RuntimeException("Ambiguous duplicate ghost ID $id."); }
        $ghost = $copies[0]; $candidates = []; $ghostGuid = $guid($ghost);
        // PHP coerces numeric array keys to integers; retain the original
        // strict string-ID comparison even for that unsupported-looking case.
        $sameId = is_string($id) ? ($liveById[$id] ?? []) : [];
        if ($ghostGuid !== '') {
            if (!$guidIndexBuilt) {
                foreach ($live as $candidate) {
                    if (ghostValue($candidate, 'id') === $id) { $deferredGuid[] = $candidate; }
                    else { $indexGuid($candidate); }
                }
                $deferredId = $id;
                $guidIndexBuilt = true;
            } elseif ($deferredGuid !== [] && $deferredId !== $id) {
                foreach ($deferredGuid as $candidate) { $indexGuid($candidate); }
                $deferredGuid = [];
            }
        }
        // A pawn matching both keys is one candidate, not an ambiguity.
        foreach ($sameId as $candidate) { $candidates[spl_object_id($candidate)] = $candidate; }
        if ($ghostGuid !== '') {
            foreach ($liveByGuid[$ghostGuid] ?? [] as $candidate) { $candidates[spl_object_id($candidate)] = $candidate; }
        }
        if (count($candidates) > 1 || count($pawns[$id]) > 1 + count($sameId)) {
            throw new RuntimeException("Ambiguous canonical pawn for $id.");
        }
        $candidates = array_values($candidates);
        $target = $candidates ? ghostValue($candidates[0], 'id') : null;
        if ($target !== null && ghostValue($candidates[0], 'def') !== ghostValue($ghost, 'def')) { throw new RuntimeException('Identity race mismatch.'); }
        if ($target !== null && $ghostGuid !== '' && $guid($candidates[0]) !== '' && $ghostGuid !== $guid($candidates[0])) { throw new RuntimeException('Same-ID pawns have conflicting traveler GUIDs.'); }
        if ($target !== null && $target !== $id && count($pawns[$target]) !== 1) { throw new RuntimeException('Canonical target ID is not unique.'); }
        $mapping['Thing_' . $id] = $target === null ? null : 'Thing_' . $target;
        $race = ghostValue($ghost, 'def');
        if (preg_match('/^' . preg_quote($race, '/') . '(\d+)$/D', $id, $m)) {
            $number = $m[1]; $to = null;
            if ($target !== null && preg_match('/^' . preg_quote($race, '/') . '(\d+)$/D', $target, $t)) { $to = $t[1]; }
            if (array_key_exists($number, $numeric) && $numeric[$number] !== $to) { throw new RuntimeException('Ambiguous numeric IDs.'); }
            $numeric[$number] = $to;
        }
        $removed[] = ['id' => $id, 'retarget' => $target];
    }
    $mappingKeys = array_fill_keys(array_keys($mapping), true);
    $numericKeys = array_fill_keys(array_keys($numeric), true);
    $numericPawnIds = [];
    if ($numeric !== []) {
        foreach ($pawns as $pawnId => $objects) {
            foreach ($objects as $object) {
                if (preg_match('/^' . preg_quote(ghostValue($object, 'def'), '/') . '(\d+)$/D', $pawnId, $m)) { $numericPawnIds[$m[1]][$pawnId] = true; }
            }
        }
    }
    // References in attributes or mixed-content XML are not RimWorld's supported schema.
    // With no ghosts there is no mapping, so skip both full-document reference scans.
    if ($mapping !== []) {
        ghostForEachElement($doc->documentElement, static function (DOMElement $element) use ($mappingKeys): void {
            foreach ($element->attributes as $attribute) {
                if (isset($mappingKeys[trim($attribute->value)])) { throw new RuntimeException('Unsupported attribute reference.'); }
            }
            $hasElementChild = false;
            foreach ($element->childNodes as $child) {
                if ($child instanceof DOMElement) { $hasElementChild = true; break; }
            }
            if (!$hasElementChild) { return; }
            foreach ($element->childNodes as $child) {
                if ($child instanceof DOMText && isset($mappingKeys[trim($child->textContent)])) {
                    throw new RuntimeException('Unsupported mixed-content reference.');
                }
            }
        });
    }
    $remove = []; $retargetRows = [];
    if ($mapping !== [] || $numeric !== []) {
        $ghostObjects = [];
        foreach ($ghosts as $copies) { $ghostObjects[spl_object_id($copies[0])] = true; }
        $hasNumeric = $numeric !== [];
        ghostForEachElement($doc->documentElement, static function (DOMElement $node) use (
            $mapping, $mappingKeys, $numeric, $numericKeys, $numericPawnIds, $hasNumeric, $ghostObjects, &$remove, &$retargetRows, &$retargeted, &$nulled
        ): void {
            foreach ($node->childNodes as $child) {
                if ($child instanceof DOMElement) { return; }
            }
            $value = trim($node->textContent);
            $mapped = isset($mappingKeys[$value]);
            $numericCandidate = $hasNumeric && in_array($node->tagName, ['owner', 'pawn'], true) && isset($numericKeys[$value]);
            if (!$mapped && !$numericCandidate) { return; }
            $insideGhost = false;
            for ($p = $node->parentNode; $p instanceof DOMElement; $p = $p->parentNode) {
                if (isset($ghostObjects[spl_object_id($p)])) { $insideGhost = true; break; }
            }
            if ($insideGhost) { return; }
            $ancestors = ghostAncestors($node);
            $ancTags = array_map(static fn(DOMElement $ancestor): string => $ancestor->tagName, $ancestors);
            $implantRelation = $node->parentNode instanceof DOMElement && $node->parentNode->tagName === 'li'
                && $node->parentNode->parentNode?->nodeName === 'relationships'
                && $node->parentNode->parentNode->parentNode instanceof DOMElement
                && ghostValue($node->parentNode->parentNode->parentNode, 'def') === 'GateTravelerImplant';
            if ($implantRelation && $numericCandidate) {
                $ids = $numericPawnIds[$value] ?? [];
                if (count($ids) > 1) { throw new RuntimeException('Ambiguous numeric snapshot endpoint.'); }
                $target = $numeric[$value];
            }
            elseif ($mapped) { $target = $mapping[$value]; }
            else { return; }
            $row = null; $known = false;
            if ($implantRelation) { $known = true; $row = $node->parentNode; }
            foreach ($ancestors as $a) {
                if ($a->tagName === 'li' && in_array($a->parentNode?->nodeName, ['directRelations', 'memories', 'tales'], true)) { $known = true; $row = $a; break; }
            }
            // Only known nullable scalar slots; quest/mod-specific references must be reviewed.
            if ($node->tagName === 'master' && $node->parentNode?->nodeName === 'playerSettings') { $known = true; }
            if ($node->tagName === 'li' && in_array($node->parentNode?->nodeName, ['worldPawnKeep', 'pawnsToKeep', 'pawnsForcefullyKeptAsWorldPawns'], true)) { $known = true; $row = $node; }
            // Historical combat/social log entries are display-only. Drop the
            // whole entry rather than leave one endpoint pointing at a removed pawn.
            if (in_array($node->tagName, ['initiator', 'recipient', 'initiatorPawn', 'recipientPawn', 'subjectPawn'], true)
                && $node->parentNode instanceof DOMElement && $node->parentNode->tagName === 'li'
                && $node->parentNode->parentNode instanceof DOMElement && $node->parentNode->parentNode->tagName === 'entries'
                && (in_array('playLog', $ancTags, true) || in_array('battleLog', $ancTags, true))) {
                $known = true; $row = $node->parentNode;
            }
            // relationshipRecords keeps historical ID aliases; drop just the
            // stale alias, not the record's other live references.
            if ($node->tagName === 'li'
                && $node->parentNode instanceof DOMElement && $node->parentNode->tagName === 'references'
                && $node->parentNode->parentNode instanceof DOMElement && $node->parentNode->parentNode->tagName === 'li'
                && in_array('relationshipRecords', $ancTags, true)) {
                $known = true; $row = $node;
            }
            if (!$known) { throw new RuntimeException('Unsupported ghost reference at ' . $node->getNodePath()); }
            if ($target !== null) {
                $node->textContent = $target; $retargeted++;
                if ($row !== null) { $retargetRows[spl_object_id($row)] = $row; }
            }
            elseif ($row !== null) { $remove[spl_object_id($row)] = $row; }
            else { $node->textContent = 'null'; $nulled++; }
        });
    }
    // A canonicalization must not turn a real relationship into a self-relationship.
    foreach ($retargetRows as $row) {
        if ($row->parentNode?->nodeName === 'directRelations') {
            foreach (ghostAncestors($row) as $owner) {
                if (ghostValue($owner, 'id') !== '' && ghostChild($owner, 'healthTracker') !== null) {
                    if (ghostValue($row, 'otherPawn') === 'Thing_' . ghostValue($owner, 'id')) { $remove[spl_object_id($row)] = $row; }
                    break;
                }
            }
        }
        if ($row->parentNode?->nodeName === 'relationships') {
            if (ghostValue($row, 'owner') !== '' && $row->parentNode->parentNode instanceof DOMElement && ghostValue($row->parentNode->parentNode, 'def') === 'GateTravelerImplant'
                && ghostValue($row, 'owner') === ghostValue($row, 'pawn')) { $remove[spl_object_id($row)] = $row; }
        }
    }
    foreach ($remove as $node) { if ($node->parentNode) { $node->parentNode->removeChild($node); $rows++; } }
    foreach ($ghosts as $copies) { $copies[0]->parentNode->removeChild($copies[0]); }
    $changed = $removed !== [] || $retargeted > 0 || $nulled > 0 || $rows > 0;
    if ($changed) {
        $xml = $doc->saveXML();
        if ($xml === false) { throw new RuntimeException('XML serialization failed.'); }
    } else {
        $xml = $raw;
    }
    return [$xml, ['ghosts_removed' => count($removed), 'ghosts' => $removed, 'references_retargeted' => $retargeted,
        'references_nulled' => $nulled, 'reference_rows_removed' => $rows]];
}

function ghostMain(array $args): int
{
    if (in_array('--help', $args, true)) {
        echo "Usage: php Tools/clean_save_ghosts.php [--dry-run] SAVE.rws\nRemoves destroyed, map=-2, non-dead world pawns only. Reports JSON.\n";
        return 0;
    }
    $dry = false; $paths = [];
    foreach (array_slice($args, 1) as $arg) {
        if ($arg === '--dry-run') { $dry = true; }
        elseif (str_starts_with($arg, '--')) { throw new RuntimeException("Unknown option $arg"); }
        else { $paths[] = $arg; }
    }
    if (count($paths) !== 1) { throw new RuntimeException('Supply exactly one .rws save; see --help.'); }
    $path = $paths[0];
    if (is_link($path) || !is_file($path) || strtolower(pathinfo($path, PATHINFO_EXTENSION)) !== 'rws') { throw new RuntimeException('Input must be a regular, non-symlink .rws file.'); }
    $handle = fopen($path, 'rb');
    if (!$handle) { throw new RuntimeException('Cannot open input.'); }
    if (!flock($handle, LOCK_EX | LOCK_NB)) {
        fclose($handle);
        throw new RuntimeException('Cannot lock input; another process may be using the save.');
    }
    $temp = null;
    try {
        $stat = fstat($handle);
        if ($stat['nlink'] !== 1) { throw new RuntimeException('Hard-linked saves are unsupported.'); }
        $raw = stream_get_contents($handle);
        if ($raw === false) { throw new RuntimeException('Cannot read save.'); }
        [$xml, $report] = ghostPlan($raw);
        $report['dry_run'] = $dry; $report['backup'] = null;
        if (!$dry && $report['ghosts_removed'] > 0) {
            $backup = substr($path, 0, -4) . '-' . date('Ymd_His') . '.rws';
            $b = @fopen($backup, 'xb');
            if (!$b) { throw new RuntimeException('Backup collision or creation failure: ' . $backup); }
            try {
                if (!chmod($backup, $stat['mode'] & 0777)) { throw new RuntimeException('Cannot preserve backup permissions.'); }
                if (fwrite($b, $raw) !== strlen($raw) || !fflush($b) || !fsync($b)) { throw new RuntimeException('Backup write failed; original unchanged.'); }
            } finally { fclose($b); }
            if (hash_file('sha256', $backup) !== hash('sha256', $raw)) { throw new RuntimeException('Backup verification failed.'); }
            $temp = tempnam(dirname($path), '.ghost-clean-');
            if ($temp === false || file_put_contents($temp, $xml) !== strlen($xml) || !chmod($temp, $stat['mode'] & 0777)) { throw new RuntimeException('Cannot prepare replacement.'); }
            $t = fopen($temp, 'rb');
            try { if (!$t || !fsync($t)) { throw new RuntimeException('Cannot sync replacement.'); } } finally { if ($t) { fclose($t); } }
            clearstatcache(true, $path); $now = lstat($path);
            if (!$now || $now['ino'] !== $stat['ino'] || $now['dev'] !== $stat['dev'] || hash_file('sha256', $path) !== hash('sha256', $raw)) { throw new RuntimeException('Input changed during cleanup.'); }
            if (!rename($temp, $path)) { throw new RuntimeException('Atomic replacement failed.'); }
            $temp = null; $report['backup'] = $backup;
        }
        echo json_encode($report, JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES | JSON_THROW_ON_ERROR) . "\n";
        return 0;
    } finally {
        if (is_string($temp) && is_file($temp)) { unlink($temp); }
        flock($handle, LOCK_UN); fclose($handle);
    }
}

if (realpath($_SERVER['SCRIPT_FILENAME'] ?? '') === __FILE__) {
    try { exit(ghostMain($argv)); }
    catch (Throwable $e) { fwrite(STDERR, 'Error: ' . $e->getMessage() . "\n"); exit(1); }
}
