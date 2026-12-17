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

function directChildElement(DOMElement $parent, string $tagName): ?DOMElement
{
    foreach ($parent->childNodes as $child) {
        if ($child instanceof DOMElement && $child->tagName === $tagName) {
            return $child;
        }
    }

    return null;
}

function directChildText(DOMElement $parent, string $tagName): ?string
{
    $child = directChildElement($parent, $tagName);
    if ($child === null) {
        return null;
    }

    if (strcasecmp($child->getAttribute('IsNull'), 'True') === 0) {
        return null;
    }

    return $child->textContent;
}

/**
 * @return array{
 *   first: string,
 *   nick: string,
 *   last: string,
 *   kind: ?string,
 *   gender: ?string,
 *   childhood: ?string,
 *   adulthood: ?string,
 *   age_years: ?float,
 *   faction: ?string
 * }
 */
function parsePawnElement(DOMElement $pawn): array
{
    $first = '?';
    $nick = '?';
    $last = '?';
    $nameEl = directChildElement($pawn, 'name');
    if ($nameEl !== null && $nameEl->getAttribute('Class') === 'NameTriple') {
        $firstVal = directChildText($nameEl, 'first');
        $nickVal = directChildText($nameEl, 'nick');
        $lastVal = directChildText($nameEl, 'last');
        if ($firstVal !== null && $nickVal !== null && $lastVal !== null) {
            $first = $firstVal;
            $nick = $nickVal;
            $last = $lastVal;
        }
    }

    $kind = directChildText($pawn, 'kindDef');
    $gender = directChildText($pawn, 'gender');
    $faction = directChildText($pawn, 'faction');

    $storyEl = directChildElement($pawn, 'story');
    $childhood = $storyEl !== null
        ? directChildText($storyEl, 'childhood')
        : directChildText($pawn, 'childhood');
    $adulthood = $storyEl !== null
        ? directChildText($storyEl, 'adulthood')
        : directChildText($pawn, 'adulthood');

    $ageTrackerEl = directChildElement($pawn, 'ageTracker');
    $ageTicks = $ageTrackerEl !== null
        ? directChildText($ageTrackerEl, 'ageBiologicalTicks')
        : directChildText($pawn, 'ageBiologicalTicks');
    $ageYears = null;
    if ($ageTicks !== null && is_numeric(trim($ageTicks))) {
        $ageYears = ((int) trim($ageTicks)) / 3_600_000.0;
    }

    return [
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
    if (trim($text) === '') {
        return [];
    }

    $prevUseErrors = libxml_use_internal_errors(true);
    libxml_clear_errors();

    $pawns = [];
    $reader = new XMLReader();
    try {
        if (!$reader->XML($text, null, LIBXML_PARSEHUGE | LIBXML_NONET)) {
            return [];
        }

        $doc = new DOMDocument();
        while ($reader->read()) {
            if (
                $reader->nodeType === XMLReader::ELEMENT
                && $reader->name === 'li'
                && $reader->getAttribute('Class') === 'Pawn'
            ) {
                $node = $reader->expand($doc);
                if ($node instanceof DOMElement) {
                    $pawns[] = parsePawnElement($node);
                }
            }
        }
    } finally {
        $reader->close();
        libxml_clear_errors();
        libxml_use_internal_errors($prevUseErrors);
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
