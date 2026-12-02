#!/usr/bin/env php
<?php
/**
 * List pawns from a Stargate-style saved things XML (e.g. Shuttle.xml).
 *
 * Usage:
 *   php list_people.php /path/to/Shuttle.xml
 *   php list_people.php -v /path/to/Shuttle.xml
 */

declare(strict_types=1);

function usage(int $exitCode = 0): void
{
    $out = $exitCode === 0 ? STDOUT : STDERR;
    fwrite($out, "Usage: php list_people.php [-v|--verbose] <xml_file>\n");
    fwrite($out, "  List people (pawns) from a Stargate Shuttle.xml / Stargate.xml dump.\n");
    exit($exitCode);
}

/**
 * @return list<array{
 *   first: string,
 *   nick: string,
 *   last: string,
 *   kind: ?string,
 *   gender: ?string,
 *   childhood: ?string,
 *   adulthood: ?string,
 *   age_years: ?float,
 *   faction: ?string
 * }>
 */
function extractPawns(string $text): array
{
    $parts = explode('<li Class="Pawn">', $text);
    array_shift($parts); // drop preamble before first pawn

    $pawns = [];
    foreach ($parts as $part) {
        $sliceName = substr($part, 0, 3000);
        $sliceGender = substr($part, 0, 2000);
        $sliceFaction = substr($part, 0, 1500);
        $sliceBackstory = substr($part, 0, 8000);
        $sliceAge = substr($part, 0, 5000);

        $first = '?';
        $nick = '?';
        $last = '?';
        if (preg_match(
            '/<name Class="NameTriple">\s*'
            . '<first>([^<]*)<\/first>\s*'
            . '<nick>([^<]*)<\/nick>\s*'
            . '<last>([^<]*)<\/last>/s',
            $sliceName,
            $m
        )) {
            $first = $m[1];
            $nick = $m[2];
            $last = $m[3];
        }

        $kind = null;
        if (preg_match('/<kindDef>([^<]*)<\/kindDef>/', $sliceName, $m)) {
            $kind = $m[1];
        }

        $gender = null;
        if (preg_match('/<gender>([^<]*)<\/gender>/', $sliceGender, $m)) {
            $gender = $m[1];
        }

        $childhood = null;
        if (preg_match('/<childhood>([^<]*)<\/childhood>/', $sliceBackstory, $m)) {
            $childhood = $m[1];
        }

        $adulthood = null;
        if (preg_match('/<adulthood>([^<]*)<\/adulthood>/', $sliceBackstory, $m)) {
            $adulthood = $m[1];
        }

        $ageYears = null;
        if (preg_match('/<ageBiologicalTicks>([^<]*)<\/ageBiologicalTicks>/', $sliceAge, $m)) {
            if (is_numeric($m[1])) {
                $ageYears = ((int) $m[1]) / 3_600_000.0;
            }
        }

        $faction = null;
        if (preg_match('/<faction>([^<]*)<\/faction>/', $sliceFaction, $m)) {
            $faction = $m[1];
        }

        $pawns[] = [
            'first' => $first,
            'nick' => $nick,
            'last' => $last,
            'kind' => $kind,
            'gender' => $gender,
            'childhood' => $childhood,
            'adulthood' => $adulthood,
            'age_years' => $ageYears,
            'faction' => $faction,
        ];
    }

    return $pawns;
}

/** Turn e.g. Geologist66 into a short label for display. */
function formatAdulthood(?string $defName): string
{
    if ($defName === null || $defName === '') {
        return '—';
    }

    $label = preg_replace('/\d+$/', '', $defName);
    return ($label !== null && $label !== '') ? $label : $defName;
}

// --- CLI ---

$verbose = false;
$path = null;

$args = array_slice($argv, 1);
foreach ($args as $arg) {
    if ($arg === '-h' || $arg === '--help') {
        usage(0);
    }
    if ($arg === '-v' || $arg === '--verbose') {
        $verbose = true;
        continue;
    }
    if ($arg !== '' && $arg[0] === '-') {
        fwrite(STDERR, "error: unknown option: {$arg}\n");
        usage(1);
    }
    if ($path !== null) {
        fwrite(STDERR, "error: unexpected argument: {$arg}\n");
        usage(1);
    }
    $path = $arg;
}

if ($path === null) {
    fwrite(STDERR, "error: xml_file is required\n");
    usage(1);
}

if (!is_file($path)) {
    fwrite(STDERR, "error: file not found: {$path}\n");
    exit(1);
}

$text = file_get_contents($path);
if ($text === false) {
    fwrite(STDERR, "error: could not read: {$path}\n");
    exit(1);
}

$pawns = extractPawns($text);
$resolved = realpath($path) ?: $path;

echo "file: {$resolved}\n";
echo 'pawns: ' . count($pawns) . "\n";
echo "\n";

if ($pawns === []) {
    echo "(no Class=\"Pawn\" entries found)\n";
    exit(0);
}

foreach ($pawns as $i => $p) {
    $n = $i + 1;
    $name = sprintf('%s "%s" %s', $p['first'], $p['nick'], $p['last']);
    $role = formatAdulthood($p['adulthood']);

    if ($verbose) {
        $age = $p['age_years'] !== null ? sprintf('%.0fy', $p['age_years']) : '?';
        echo sprintf(
            "%2d. %s  role=%s  kind=%s  gender=%s  age=%s  faction=%s  childhood=%s  adulthood=%s\n",
            $n,
            $name,
            $role,
            $p['kind'] ?? '?',
            $p['gender'] ?? '?',
            $age,
            $p['faction'] ?? '?',
            $p['childhood'] ?? '?',
            $p['adulthood'] ?? '?'
        );
    } else {
        echo sprintf("%2d. %s  —  %s\n", $n, $name, $role);
    }
}

exit(0);
