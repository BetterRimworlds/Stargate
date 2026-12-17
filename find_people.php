#!/usr/bin/env php
<?php
/**
 * Find living pawns in the Stargate-style XML files in one directory.
 *
 * Usage:
 *   php find_people.php /path/to/directory Theo Smith
 *   php find_people.php --all /path/to/directory Theo Smith, John Doe
 *   php find_people.php --animals /path/to/directory Cargo
 *   php find_people.php --prisoners /path/to/directory
 *   php find_people.php --no-people /path/to/directory
 */

declare(strict_types=1);

namespace BettergistCollective\ConcurrencyHelper {
    class ConcurrencyHelper
    {
        public function concurrentlyRun(array $packages, int $numberOfThreads, callable $parallelFunction, array $parallelArgs = []): void
        {
            $packageBoxes = [];
            foreach ($packages as $index => $package) {
                $packageBoxes[$index % $numberOfThreads][] = $package;
            }

            foreach ($packageBoxes as $a => $packages) {
                $pid = pcntl_fork();
                if ($pid === -1) {
                    exit("Error forking...\n");
                }
                if ($pid === 0) {
                    $parallelFunction($a + 1, $packages, ...$parallelArgs);
                    exit(0);
                }
            }

            while (pcntl_waitpid(0, $status) != -1) {
            }
        }
    }
}

namespace {

function usage(int $exitCode = 0): void
{
    $out = $exitCode === 0 ? STDOUT : STDERR;
    fwrite($out, "Usage: php find_people.php [--all] [--animals] <directory> <name> [name_part ...]\n");
    fwrite($out, "       php find_people.php --prisoners <directory>\n");
    fwrite($out, "       php find_people.php --no-people <directory>\n");
    fwrite($out, "  Find living people in XML files directly inside a directory.\n");
    fwrite($out, "  --no-people lists files (alphabetically) with no Human pawns.\n");
    exit($exitCode);
}

const NAME_START = '<name Class="NameTriple">';
const SINGLE_NAME_START = '<name Class="NameSingle">';

/**
 * Find the byte ranges and name offsets of pawns that are not alive.
 *
 * World pawns are stored in three sections: alive, mothballed, and dead.
 * Everything under <pawnsDead> is a dead record, even when its serialized
 * health state is not Dead — older Stargate builds left destroyed ghosts there
 * without a Dead health state. Standalone dumps may not keep the world-pawn
 * sections, so a <healthState>Dead</healthState> or <dead>True</dead> marker
 * also marks the name immediately before it as dead.
 *
 * @return array{ranges: list<array{0: int, 1: int}>, names: array<int, true>}
 */
function findDeadPawnInfo(string $text): array
{
    $ranges = [];
    $searchFrom = 0;
    while (($start = strpos($text, '<pawnsDead>', $searchFrom)) !== false) {
        $end = strpos($text, '</pawnsDead>', $start);
        if ($end === false) {
            $end = strlen($text);
        } else {
            $end += strlen('</pawnsDead>');
        }
        $ranges[] = [$start, $end];
        $searchFrom = $end;
    }

    $names = [];
    if (preg_match_all(
        '/<healthState>\s*Dead\s*<\/healthState>|<dead>\s*(?:true|1)\s*<\/dead>/i',
        $text,
        $deadMatches,
        PREG_OFFSET_CAPTURE
    ) > 0) {
        foreach ($deadMatches[0] as [$marker, $markerOffset]) {
            $before = substr($text, 0, $markerOffset);
            $tripleNameStart = strrpos($before, NAME_START);
            $singleNameStart = strrpos($before, SINGLE_NAME_START);
            if ($tripleNameStart === false && $singleNameStart === false) {
                continue;
            }
            $nameStart = $tripleNameStart === false
                ? $singleNameStart
                : ($singleNameStart === false || $tripleNameStart > $singleNameStart
                    ? $tripleNameStart
                    : $singleNameStart);
            $names[$nameStart] = true;
        }
    }

    return ['ranges' => $ranges, 'names' => $names];
}

/** @param array{ranges: list<array{0: int, 1: int}>, names: array<int, true>} $deadPawnInfo */
function isDeadPawnOffset(int $nameStart, array $deadPawnInfo): bool
{
    if (isset($deadPawnInfo['names'][$nameStart])) {
        return true;
    }

    foreach ($deadPawnInfo['ranges'] as [$start, $end]) {
        if ($nameStart >= $start && $nameStart < $end) {
            return true;
        }
    }

    return false;
}

/**
 * True when the element can hold a serialized pawn record.
 *
 * World pawns serialize as <li> entries in the pawnsAlive, pawnsMothballed,
 * and pawnsDead sections. Pawns on a map serialize as <thing Class="Pawn">,
 * while older dumps may use <li Class="Pawn">.
 */
function isPawnElementCandidate(string $localName, ?string $class, ?string $parent): bool
{
    if ($localName === 'thing') {
        return $class === 'Pawn';
    }
    if ($localName === 'Pawn') {
        return true;
    }
    if ($localName !== 'li') {
        return false;
    }

    return $class === 'Pawn'
        || ($parent !== null && stripos($parent, 'pawn') !== false);
}

/**
 * Extract the name from a serialized pawn, or null when it is not an alive
 * pawn name we should report.
 *
 * @return array{first: string, nick: string, last: string}|null
 */
function pawnNameFromXml(string $xml, bool $animals, bool $inDeadSection): ?array
{
    if ($inDeadSection) {
        return null;
    }

    $previousErrorMode = libxml_use_internal_errors(true);
    $pawn = simplexml_load_string($xml);
    libxml_clear_errors();
    libxml_use_internal_errors($previousErrorMode);
    if ($pawn === false) {
        return null;
    }

    if (
        isset($pawn->healthTracker->healthState)
        && strcasecmp(trim((string) $pawn->healthTracker->healthState), 'Dead') === 0
    ) {
        return null;
    }
    if (
        isset($pawn->dead)
        && in_array(strtolower(trim((string) $pawn->dead)), ['true', '1'], true)
    ) {
        return null;
    }
    if (!isset($pawn->name)) {
        return null;
    }

    $name = $pawn->name;
    $nameClass = (string) ($name['Class'] ?? '');
    if ($nameClass === 'NameSingle') {
        return $animals
            ? [
                'first' => trim((string) $name->name),
                'nick' => '',
                'last' => '',
            ]
            : null;
    }
    if ($nameClass !== 'NameTriple') {
        return null;
    }

    return [
        'first' => trim((string) $name->first),
        'nick' => trim((string) $name->nick),
        'last' => trim((string) $name->last),
    ];
}

/** @return list<array{first: string, nick: string, last: string}> */
function findPeopleInFile(string $path, array $people, bool $animals = false): array
{
    $reader = new XMLReader();
    if (!@$reader->open($path)) {
        fwrite(STDERR, "warning: could not read: {$path}\n");
        return [];
    }

    $matchedNames = [];
    $ancestors = [];
    $continue = $reader->read();
    while ($continue) {
        $nodeType = $reader->nodeType;
        if ($nodeType === XMLReader::END_ELEMENT) {
            if ($ancestors !== []) {
                array_pop($ancestors);
            }
            $continue = $reader->read();
            continue;
        }
        if ($nodeType !== XMLReader::ELEMENT) {
            $continue = $reader->read();
            continue;
        }

        $localName = $reader->localName;
        $class = $reader->getAttribute('Class');
        $parent = $ancestors !== [] ? $ancestors[array_key_last($ancestors)] : null;
        if (isPawnElementCandidate($localName, $class, $parent)) {
            $name = pawnNameFromXml(
                $reader->readOuterXml(),
                $animals,
                in_array('pawnsDead', $ancestors, true)
            );
            if ($name !== null) {
                foreach ($people as $personIndex => $person) {
                    if (!isset($matchedNames[$personIndex]) && nameMatches($name, $person)) {
                        $matchedNames[$personIndex] = $name;
                        if (count($matchedNames) === count($people)) {
                            $reader->close();
                            ksort($matchedNames);
                            return array_values($matchedNames);
                        }
                        break;
                    }
                }
            }
            $continue = $reader->next();
            continue;
        }

        if (!$reader->isEmptyElement) {
            $ancestors[] = $localName;
        }
        $continue = $reader->read();
    }

    $reader->close();
    return [];
}

/**
 * True when a <guest> body marks the pawn as a prisoner.
 *
 * RimWorld 1.2 serializes this as <prisoner>True</prisoner> (with hostFaction
 * set). Later versions may use <guestStatus>Prisoner</guestStatus>.
 */
function guestIsPrisoner(string $guestBody): bool
{
    if (preg_match('/<guestStatus>\s*Prisoner\s*<\/guestStatus>/i', $guestBody) === 1) {
        return true;
    }

    return preg_match('/<prisoner>\s*(?:true|1)\s*<\/prisoner>/i', $guestBody) === 1;
}

/**
 * Find living pawns marked as prisoners in a Stargate dump or RimWorld save.
 *
 * Prisoner status lives on the pawn's <guest> block. Pawn wrappers differ by
 * file type (<li Class="Pawn">, <thing Class="Pawn">, bare <li> world pawns),
 * so we find prisoner guest blocks first, then walk back to that pawn's
 * NameTriple. Self-closing <guest … /> tags must not be treated as opens —
 * doing so swallows later real guest blocks and attaches the wrong name.
 *
 * @return list<array{first: string, nick: string, last: string}>
 */
function findPrisonersInFile(string $path): array
{
    $text = @file_get_contents($path);
    if ($text === false) {
        fwrite(STDERR, "warning: could not read: {$path}\n");
        return [];
    }

    $deadPawnInfo = findDeadPawnInfo($text);
    $matches = [];
    // (?<!/) rejects self-closing tags like <guest IsNull="True" />.
    $offset = 0;
    while (preg_match(
        '/<guest(?:\s[^>]*)?(?<!\/)>(.*?)<\/guest>/is',
        $text,
        $guestMatch,
        PREG_OFFSET_CAPTURE,
        $offset
    ) === 1) {
        $guestBody = $guestMatch[1][0];
        $guestStart = (int) $guestMatch[0][1];
        $offset = $guestStart + strlen($guestMatch[0][0]);

        if (!guestIsPrisoner($guestBody)) {
            continue;
        }

        // Name is serialized well before <guest> on the same pawn. Stay inside
        // this pawn by not crossing a prior </guest> when looking back.
        $lookbackStart = max(0, $guestStart - 100_000);
        $before = substr($text, $lookbackStart, $guestStart - $lookbackStart);
        $beforeOffset = $lookbackStart;
        $prevGuestEnd = strrpos($before, '</guest>');
        if ($prevGuestEnd !== false) {
            $before = substr($before, $prevGuestEnd + strlen('</guest>'));
            $beforeOffset += $prevGuestEnd + strlen('</guest>');
        }

        if (preg_match_all(
            '/<name Class="NameTriple">\s*'
            . '<first>([^<]*)<\/first>\s*'
            . '<nick>([^<]*)<\/nick>\s*'
            . '<last>([^<]*)<\/last>/s',
            $before,
            $nameMatches,
            PREG_SET_ORDER | PREG_OFFSET_CAPTURE
        ) && $nameMatches !== []) {
            $name = $nameMatches[array_key_last($nameMatches)];
            $nameStart = $beforeOffset + (int) $name[0][1];
            if (isDeadPawnOffset($nameStart, $deadPawnInfo)) {
                continue;
            }
            $matches[] = [
                'first' => trim($name[1][0]),
                'nick' => trim($name[2][0]),
                'last' => trim($name[3][0]),
            ];
        }
    }

    return $matches;
}

/**
 * True when the file contains at least one Human pawn.
 *
 * A pawn's race is its first serialized field: <def>Human</def> for humans.
 * The def is only matched inside pawn blocks — <li Class="Pawn">,
 * <thing Class="Pawn">, and the bare <li> entries of <worldPawns> — so defs
 * belonging to other things can never match.
 */
function fileContainsHumans(string $path): bool
{
    $text = @file_get_contents($path);
    if ($text === false) {
        fwrite(STDERR, "warning: could not read: {$path}\n");
        return false;
    }

    return preg_match(
        '/<li Class="Pawn">\s*<def>Human<\/def>|'
        . '<thing Class="Pawn">\s*<def>Human<\/def>|'
        . '<worldPawns>.*?<def>Human<\/def>/is',
        $text
    ) === 1;
}

/** @param list<string> $queryParts */
function nameMatches(array $name, array $queryParts): bool
{
    $fields = [$name['first'], $name['nick'], $name['last']];
    foreach ($queryParts as $queryPart) {
        $found = false;
        foreach ($fields as $field) {
            if (
                strlen($field) >= strlen($queryPart)
                && strncasecmp($field, $queryPart, strlen($queryPart)) === 0
            ) {
                $found = true;
                break;
            }
        }
        if (!$found) {
            return false;
        }
    }

    return true;
}

/** @param list<array{path: string, mtime: int}> $packages */
function searchFileBox(
    int $worker,
    array $packages,
    array $people,
    array $resultPaths,
    bool $prisoners = false,
    bool $animals = false
): void
{
    $matches = [];
    foreach ($packages as $file) {
        $matchedNames = $prisoners
            ? findPrisonersInFile($file['path'])
            : findPeopleInFile($file['path'], $people, $animals);
        if ($matchedNames !== []) {
            $matches[] = [$file, $matchedNames];
        }
    }
    file_put_contents($resultPaths[$worker - 1], serialize($matches), LOCK_EX);
}

$all = false;
$animals = false;
$prisoners = false;
$noPeople = false;
$args = array_slice($argv, 1);
foreach ($args as $index => $arg) {
    if ($arg === '-h' || $arg === '--help') {
        usage(0);
    }
    if ($arg === '--all') {
        $all = true;
        unset($args[$index]);
    }
    if ($arg === '--animals') {
        $animals = true;
        unset($args[$index]);
    }
    if ($arg === '--prisoners') {
        $prisoners = true;
        unset($args[$index]);
    }
    if ($arg === '--no-people') {
        $noPeople = true;
        unset($args[$index]);
    }
}
$args = array_values($args);

if ($noPeople && ($prisoners || $animals)) {
    fwrite(STDERR, "error: --no-people cannot be combined with --prisoners or --animals\n");
    usage(1);
}
if ($animals && $prisoners) {
    fwrite(STDERR, "error: --animals cannot be combined with --prisoners\n");
    usage(1);
}
if (($noPeople || $prisoners) && count($args) !== 1) {
    $flag = $noPeople ? '--no-people' : '--prisoners';
    fwrite(STDERR, "error: {$flag} requires exactly one directory argument\n");
    usage(1);
}
if (!$noPeople && !$prisoners && count($args) < 2) {
    fwrite(STDERR, "error: directory and name are required\n");
    usage(1);
}

$directory = $args[0];
$query = implode(' ', array_slice($args, 1));
$people = [];
foreach (explode(',', $query) as $person) {
    $parts = preg_split('/\s+/', strtolower(trim($person)), -1, PREG_SPLIT_NO_EMPTY);
    if ($parts !== false && $parts !== []) {
        $people[] = $parts;
    }
}
if (!$noPeople && !$prisoners && $people === []) {
    fwrite(STDERR, "error: name is required\n");
    usage(1);
}
if (!is_dir($directory)) {
    fwrite(STDERR, "error: directory not found: {$directory}\n");
    exit(1);
}

$files = [];
foreach (new DirectoryIterator($directory) as $file) {
    if (
        !$file->isDot()
        && $file->isFile()
        && in_array(strtolower($file->getExtension()), ['xml', 'rws'], true)
    ) {
        $files[] = [
            'path' => $file->getPathname(),
            'mtime' => $file->getMTime(),
        ];
    }
}
usort($files, static fn (array $left, array $right): int =>
    $right['mtime'] <=> $left['mtime'] ?: strcmp($left['path'], $right['path'])
);

if ($noPeople) {
    $humanless = [];
    foreach ($files as $file) {
        if (!fileContainsHumans($file['path'])) {
            $humanless[] = $file['path'];
        }
    }
    sort($humanless, SORT_STRING);
    foreach ($humanless as $path) {
        echo $path . "\n";
    }
    if ($humanless === []) {
        echo "(no files without Humans)\n";
    }
    exit(0);
}

$threadCount = min(8, max(1, count($files)));
$helper = new \BettergistCollective\ConcurrencyHelper\ConcurrencyHelper();
$matches = [];
foreach (array_chunk($files, $threadCount) as $fileBatch) {
    $batchThreadCount = count($fileBatch);
    $resultPaths = [];
    foreach (range(1, $batchThreadCount) as $worker) {
        $resultPaths[] = tempnam(sys_get_temp_dir(), 'find-people-');
    }
    $helper->concurrentlyRun(
        $fileBatch,
        $batchThreadCount,
        'searchFileBox',
        [$people, $resultPaths, $prisoners, $animals]
    );
    foreach ($resultPaths as $resultPath) {
        $workerMatches = @unserialize((string) file_get_contents($resultPath));
        if (is_array($workerMatches)) {
            $matches = array_merge($matches, $workerMatches);
        }
        unlink($resultPath);
    }
    if (!$all && count($matches) >= 10) {
        break;
    }
}
usort($matches, static fn (array $left, array $right): int =>
    $right[0]['mtime'] <=> $left[0]['mtime'] ?: strcmp($left[0]['path'], $right[0]['path'])
);

if (!$all) {
    $matches = array_slice($matches, 0, 10);
}

foreach ($matches as [$file, $matchedNames]) {
    echo sprintf("%s  %s\n", date('Y-m-d H:i:s', $file['mtime']), $file['path']);
    foreach ($matchedNames as $name) {
        echo sprintf("  %s \"%s\" %s\n", $name['first'], $name['nick'], $name['last']);
    }
}

if ($matches === []) {
    echo $prisoners ? "(no prisoners found)\n" : "(no files contain all matching people)\n";
}

}
