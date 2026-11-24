<?php
declare(strict_types=1);
require __DIR__ . '/../../Tools/clean_save_ghosts.php';

function check(bool $ok, string $message): void { if (!$ok) { throw new RuntimeException($message); } }
function pawn(string $id, string $state = 'Mobile', bool $ghost = true, string $extra = '', string $guid = ''): string
{
    $implant = $guid === '' ? '' : '<hediffSet><hediffs><li><def>GateTravelerImplant</def><travelerId>' . $guid . '</travelerId></li></hediffs></hediffSet>';
    return '<li Class="Pawn"><id>' . $id . '</id><def>Human</def><name>Same Name</name><map>' . ($ghost ? '-2' : '0') . '</map><healthTracker>' . ($state === '' ? '' : '<healthState>' . $state . '</healthState>') . $implant . '</healthTracker>' . $extra . '</li>';
}
function save(string $pawns, string $extra = ''): string
{
    return saveIn('pawnsAlive', $pawns, $extra);
}
function saveIn(string $collection, string $pawns, string $extra = ''): string
{
    return '<?xml version="1.0" encoding="UTF-8"?><!-- café -->' . '<savegame><game><world><worldPawns><' . $collection . '>' . $pawns . '</' . $collection . '></worldPawns></world>' . $extra . '</game></savegame>';
}
function fails(callable $call, string $message): void
{
    try { $call(); } catch (RuntimeException $e) { return; }
    throw new RuntimeException($message);
}

$guid = str_repeat('a', 32);
$refs = '<social><directRelations><li><def>Parent</def><otherPawn>Thing_Human1</otherPawn></li><li><def>Parent</def><otherPawn>Thing_Human3</otherPawn></li></directRelations></social>'
    . '<needs><memories><li><otherPawn>Thing_Human2</otherPawn></li></memories></needs>'
    . '<playerSettings><master>Thing_Human2</master></playerSettings>'
    . '<healthImplant><def>GateTravelerImplant</def><relationships><li><owner>4</owner><pawn>2</pawn><relationship>Parent</relationship></li></relationships><deadPawns><li><id>2</id><name>Historical mother</name></li></deadPawns></healthImplant>';
$raw = save(pawn('Human1', 'Mobile', true, '', $guid) . pawn('Human2', 'Down') . pawn('Human3', 'Dead') . pawn('Human4', 'Mobile', false, $refs, $guid), '<tales><li><firstPawn>Thing_Human2</firstPawn><label>unrelated</label></li></tales><label>prefix Thing_Human2 suffix</label>');
[$clean, $report] = ghostPlan($raw);
check($report['ghosts_removed'] === 2, 'Mobile and Down ghosts removed');
check(str_contains($clean, '<id>Human3</id>'), 'Real deceased mother preserved');
check($report['references_retargeted'] === 1, 'GUID retarget');
check(!str_contains($clean, '<otherPawn>Thing_Human4</otherPawn>'), 'Canonical self relation removed');
check(str_contains($clean, 'Thing_Human3'), 'Deceased relation preserved');
check(str_contains($clean, '<master>null</master>'), 'Nullable master');
check(!str_contains($clean, '<pawn>2</pawn>'), 'Numeric snapshot removed');
check(str_contains($clean, 'Historical mother'), 'Virtual deceased lineage preserved');
check(str_contains($clean, 'prefix Thing_Human2 suffix'), 'No substring replacement');
check(str_contains($clean, '<!-- café -->'), 'UTF-8 comment preserved');
check(ghostPlan($clean)[1]['ghosts_removed'] === 0, 'Idempotent plan');
check(ghostPlan(save(pawn('Human1', '')))[1]['ghosts_removed'] === 1, 'Default Mobile');
$realSchemaGhost = '<li><def>Human</def><id>Human1178027</id><map>-2</map><name Class="NameTriple"><first>Briana</first></name><healthTracker><hediffSet><hediffs /></hediffSet></healthTracker></li>';
$realSchemaMother = '<li><def>Human</def><id>Human1178028</id><map>-2</map><name Class="NameTriple"><first>Mother</first></name><healthTracker><healthState>Dead</healthState><hediffSet><hediffs /></hediffSet></healthTracker></li>';
[$realClean, $realReport] = ghostPlan(save($realSchemaGhost . $realSchemaMother));
check($realReport['ghosts_removed'] === 1 && $realReport['ghosts'][0]['id'] === 'Human1178027', 'Real map sentinel/default health schema detected');
check(str_contains($realClean, '<id>Human1178028</id>') && !str_contains($realClean, '<id>Human1178027</id>'), 'Real deceased mother preserved with map=-2');
[$deadPoolClean, $deadPoolReport] = ghostPlan(saveIn('pawnsDead', pawn('Human1', 'Mobile') . pawn('Human2', 'Dead') . pawn('Human3', 'Down')));
check($deadPoolReport['ghosts_removed'] === 2, 'Non-dead destroyed pawnsDead records are ghosts');
check(str_contains($deadPoolClean, '<id>Human2</id>') && !str_contains($deadPoolClean, '<id>Human1</id>') && !str_contains($deadPoolClean, '<id>Human3</id>'), 'Genuine dead pawnsDead record preserved');
fails(fn() => ghostPlan(save(str_replace('<map>-2</map>', '<map>-2</map><destroyed>false</destroyed>', $realSchemaGhost))), 'Conflicting explicit destroyed schema rejected');
fails(fn() => ghostPlan(save(pawn('Human1'), '<quests><li><pawn>Thing_Human1</pawn></li></quests>')), 'Unknown quest references must fail');
fails(fn() => ghostPlan(save(pawn('Human1') . pawn('Human1'))), 'Duplicate identity must fail');
fails(fn() => ghostPlan('<!DOCTYPE savegame [<!ENTITY x SYSTEM "file:///etc/passwd">]>' . save('')), 'XXE must fail');
fails(fn() => ghostPlan('<savegame>'), 'Invalid XML must fail');
foreach (['UTF-16LE' => "\xff\xfe", 'UTF-16BE' => "\xfe\xff"] as $encoding => $bom) {
    $utf16Xml = str_replace('encoding="UTF-8"', 'encoding="UTF-16"', save(pawn('Human1')));
    foreach (['<!DOCTYPE savegame [<!ENTITY probe "internal">]>', '<!DOCTYPE savegame SYSTEM "file:///nonexistent-ghost-test.dtd">', '<!DOCTYPE savegame [<!ENTITY probe SYSTEM "file:///nonexistent-ghost-test.txt">]>'] as $doctype) {
        $withDtd = str_replace('?><', '?>' . $doctype . '<', $utf16Xml);
        $encoded = $bom . iconv('UTF-8', $encoding, $withDtd);
        fails(fn() => ghostPlan($encoded), "$encoding DTD must fail");
    }
    [$utf16Clean, $utf16Report] = ghostPlan($bom . iconv('UTF-8', $encoding, $utf16Xml));
    check($utf16Report['ghosts_removed'] === 1, "$encoding normal XML accepted");
    $decoded = iconv('UTF-16', 'UTF-8', $utf16Clean);
    check($decoded !== false && str_contains($decoded, 'encoding="UTF-16"') && str_contains($decoded, '<!-- café -->'), "$encoding output retains UTF-16 encoding and comment");
}
$latin = str_replace(['UTF-8', 'café'], ['ISO-8859-1', "caf\xe9"], save(pawn('Human1')));
[$latinClean] = ghostPlan($latin);
check(str_contains($latinClean, 'encoding="ISO-8859-1"') && str_contains($latinClean, "caf\xe9"), 'Declared encoding preserved');
fails(fn() => ghostPlan(save(pawn('Human1'), '<unknown ref="Thing_Human1"/>')), 'Attribute reference must fail');
// No matching by names, even when all pawns happen to have identical names.
check(ghostPlan(save(pawn('Human1') . pawn('Human2', 'Mobile', false)))[1]['ghosts'][0]['retarget'] === null, 'No name matching');
check(ghostPlan(save(pawn('Human1') . pawn('Human1', 'Mobile', false)))[1]['ghosts'][0]['retarget'] === 'Human1', 'Unique exact-ID canonical');
fails(fn() => ghostPlan(save(pawn('Human1', 'Mobile', true, '', $guid) . pawn('Human2', 'Mobile', false, '', $guid) . pawn('Human3', 'Mobile', false, '', $guid))), 'Ambiguous GUID');

$dir = '/tmp/opencode/ghost-tests-' . bin2hex(random_bytes(6));
mkdir($dir, 0700); $path = $dir . '/2026-08-31b.rws';
function runTool(string $path, bool $dry = false): array
{
    $command = escapeshellarg(PHP_BINARY) . ' ' . escapeshellarg(__DIR__ . '/../../Tools/clean_save_ghosts.php') . ($dry ? ' --dry-run' : '') . ' ' . escapeshellarg($path) . ' 2>&1';
    exec($command, $out, $status); return [$status, implode("\n", $out)];
}
try {
    file_put_contents($path, $raw); chmod($path, 0640);
    check(runTool($path, true)[0] === 0, 'Dry-run exits successfully');
    check(file_get_contents($path) === $raw && count(glob($dir . '/*')) === 1, 'Dry-run no writes');
    [$status, $out] = runTool($path);
    check($status === 0, 'Real cleanup: ' . $out);
    $r = json_decode($out, true, 512, JSON_THROW_ON_ERROR);
    check(preg_match('/2026-08-31b-\d{8}_\d{6}\.rws$/', $r['backup']) === 1, 'Standard timestamp');
    check(file_get_contents($r['backup']) === $raw, 'Byte-exact backup');
    check((fileperms($path) & 0777) === 0640, 'Permissions preserved');
    $before = file_get_contents($path);
    check(runTool($path)[0] === 0 && file_get_contents($path) === $before && count(glob($dir . '/*')) === 2, 'Second run no backup/rewrite');
    // Reserve several seconds of backup names to avoid a clock-boundary race in the test.
    file_put_contents($path, $raw);
    for ($i = 0; $i < 10; $i++) { $collision = $dir . '/2026-08-31b-' . date('Ymd_His', time() + $i) . '.rws'; if (!file_exists($collision)) { file_put_contents($collision, 'reserved'); } }
    check(runTool($path)[0] === 1 && file_get_contents($path) === $raw, 'Collision leaves original intact');
    $bad = $dir . '/invalid.rws'; file_put_contents($bad, '<invalid>');
    check(runTool($bad)[0] === 1 && count(glob($dir . '/invalid-*.rws')) === 0, 'Invalid XML no backup');
    $link = $dir . '/link.rws'; symlink($path, $link);
    check(runTool($link)[0] === 1, 'Symlink rejected');
} finally {
    foreach (glob($dir . '/*') as $file) { unlink($file); }
    rmdir($dir);
}
echo "PASS: ghost cleanup synthetic plan and CLI tests\n";
