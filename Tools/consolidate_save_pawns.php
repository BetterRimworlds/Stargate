#!/usr/bin/env php
<?php
declare(strict_types=1);

/** Validated XML with byte-addressable elements: untouched bytes stay untouched. */
final class PawnSave
{
    public DOMDocument $doc;
    public array $elements = [], $spans = [], $pawns = [], $info = [];
    // Retain wrappers used as object-ID keys, including ancestors in unindexed mode.
    private array $owners = [], $ownerNodes = [], $pawnOwners = [];
    public static function child(DOMElement $n, string $tag): ?DOMElement
    {
        foreach ($n->childNodes as $c) { if ($c instanceof DOMElement && $c->tagName === $tag) { return $c; } }
        return null;
    }
    public static function value(DOMElement $n, string $path): string
    {
        foreach (explode('/', $path) as $tag) { $n = self::child($n, $tag); if (!$n) { return ''; } }
        return trim($n->textContent);
    }
    public function __construct(public string $raw, bool $indexed = true, bool $metadata = true)
    {
        if (!class_exists('DOMDocument')) { throw new RuntimeException('PHP DOM extension required.'); }
        if (str_contains($raw, "\0") || preg_match('/<!DOCTYPE|<!ENTITY/i', $raw)) { throw new RuntimeException('Only UTF-8 XML without DTD/entities is supported.'); }
        $this->doc = new DOMDocument(); $old = libxml_use_internal_errors(true);
        try { if (!$this->doc->loadXML($raw, LIBXML_NONET | LIBXML_COMPACT)) { throw new RuntimeException('Malformed XML.'); } }
        finally { libxml_clear_errors(); libxml_use_internal_errors($old); }
        if ($this->doc->doctype || ($this->doc->encoding && strtoupper($this->doc->encoding) !== 'UTF-8') || $this->doc->documentElement->tagName !== 'savegame') { throw new RuntimeException('Expected UTF-8 savegame XML.'); }
        $walk = function (DOMElement $n) use (&$walk, $indexed): void {
            if ($n->namespaceURI) { throw new RuntimeException('Namespaces are unsupported.'); }
            if ($indexed || (self::child($n, 'healthTracker') && self::child($n, 'id') && self::child($n, 'def'))) { $this->elements[] = $n; }
            foreach ($n->childNodes as $c) { if ($c instanceof DOMElement) { $walk($c); } }
        };
        $walk($this->doc->documentElement);
        $offset = 0; $index = 0; $stack = [];
        $pattern = '~<!--.*?-->|<!\[CDATA\[.*?\]\]>|<\?.*?\?>|</?[^<>"\']*(?:(?:"[^"]*"|\'[^\']*\')[^<>"\']*)*>~s';
        while ($indexed && preg_match($pattern, $raw, $m, PREG_OFFSET_CAPTURE, $offset)) {
            [$token, $start] = $m[0]; $offset = $start + strlen($token);
            if (str_starts_with($token, '<!') || str_starts_with($token, '<?')) { continue; }
            if (str_starts_with($token, '</')) {
                $key = array_pop($stack); $this->spans[$key][2] = $start; $this->spans[$key][3] = $offset;
            } else {
                $n = $this->elements[$index++] ?? throw new RuntimeException('XML span mismatch.');
                if (!preg_match('~^<'.preg_quote($n->tagName, '~').'[\s/>]~', $token)) { throw new RuntimeException('XML span mismatch.'); }
                $key = spl_object_id($n); $this->spans[$key] = [$start, $offset, $offset, $offset];
                if (!str_ends_with($token, '/>')) { $stack[] = $key; }
            }
        }
        if ($indexed && ($stack || $index !== count($this->elements))) { throw new RuntimeException('XML span mismatch.'); }
        foreach ($this->elements as $n) {
            if (!self::child($n, 'healthTracker') || !self::child($n, 'id') || !self::child($n, 'def')) { continue; }
            $id = self::value($n, 'id');
            if (isset($this->pawns[$id])) { throw new RuntimeException("Duplicate object ID $id; cannot address copies unambiguously."); }
            $this->pawns[$id] = $n;
            $this->pawnOwners[spl_object_id($n)] = $id;
            $name = self::child($n, 'name'); $parts = [];
            if ($metadata && $name) { foreach (['first', 'nick', 'last'] as $p) { $parts[] = self::value($name, $p); } }
            $display = trim(implode(' ', array_filter($parts))); if ($metadata && $display === '' && $name) { $display = trim($name->textContent); }
            $guid = [];
            foreach ($n->getElementsByTagName('travelerId') as $g) {
                if (!$g->parentNode instanceof DOMElement || self::value($g->parentNode, 'def') !== 'GateTravelerImplant') { continue; }
                $v = strtolower(str_replace('-', '', trim($g->textContent)));
                if ($v === '') { continue; }
                if (!preg_match('/^[a-f0-9]{32}$/D', $v)) { throw new RuntimeException("Malformed traveler GUID on $id."); }
                $guid[] = $v;
            }
            $guid = array_values(array_unique($guid));
            if (count($guid) > 1) { throw new RuntimeException("Conflicting GUIDs on $id."); }
            if (!$metadata) { continue; }
            $state = self::value($n, 'healthTracker/healthState');
            $dead = in_array(strtolower($state), ['dead', '2'], true) || strtolower(self::value($n, 'dead')) === 'true';
            $corpse = false;
            for ($a = $n; $a instanceof DOMElement; $a = $a->parentNode) {
                if (str_contains($a->getAttribute('Class'), 'Corpse') || in_array($a->tagName, ['corpse', 'innerPawn'], true)) { $dead = true; $corpse = true; }
            }
            $map = self::value($n, 'map');
            $this->info[$id] = ['id'=>$id, 'name'=>$display, 'location'=>$n->getNodePath(), 'map'=>$map,
                'dead'=>$dead, 'health'=>$state ?: 'Mobile (default)', 'historical'=>$map === '-2',
                'childhood'=>self::value($n, 'story/childhood'), 'adulthood'=>self::value($n, 'story/adulthood'),
                'guid'=>$guid[0] ?? '', 'race'=>self::value($n, 'def'), 'corpse_contained'=>$corpse,
                'first'=>$name ? self::value($name, 'first') : '', 'gender'=>self::value($n, 'gender'),
                'birth_last_name'=>self::value($n, 'story/birthLastName')];
        }
    }
    public function groups(): array
    {
        $buckets = [];
        foreach ($this->info as $id=>$p) { if ($p['name'] !== '') { $buckets['name:'.$p['name']][] = $id; } if ($p['guid'] !== '') { $buckets['guid:'.$p['guid']][] = $id; } }
        // Review-only evidence buckets tolerate nick, married surname and childhood changes.
        // No fuzzy first-name matching, and no first-name-only candidates.
        $firsts = []; $evidence = [];
        foreach ($this->info as $id=>$p) { if ($p['first'] !== '') { $firsts[$p['race'].':'.$p['first']][] = $id; } }
        foreach ($firsts as $ids) {
            $names=[];
            foreach ($ids as $id) { $names[$this->info[$id]['name']]=true; }
            if (count($names) < 2) { continue; }
            // Only pairs sharing an evidence field can qualify. Keep the original
            // first-seen pair order so group numbering and automatic plans agree.
            $matches=[];
            foreach ($ids as $j=>$id) {
                foreach (['birth_last_name','childhood','adulthood'] as $field) {
                    $value=$this->info[$id][$field]; if ($value === '') { continue; }
                    $matches[$field][$value][]=$j;
                }
            }
            foreach ($ids as $i=>$a) {
                $others=[];
                foreach (['birth_last_name','childhood','adulthood'] as $field) {
                    $value=$this->info[$a][$field]; if ($value === '') { continue; }
                    foreach ($matches[$field][$value] as $j) { if ($j > $i) { $others[$j]=true; } }
                }
                ksort($others);
                foreach ($others as $j=>$_) { $b=$ids[$j];
                $p=$this->info[$a]; $q=$this->info[$b];
                if ($p['name'] === $q['name'] || ($p['gender'] !== '' && $q['gender'] !== '' && $p['gender'] !== $q['gender'])) { continue; }
                $proof=[];
                foreach (['birth_last_name'=>'birth surname', 'childhood'=>'childhood', 'adulthood'=>'adulthood'] as $field=>$label) {
                    if ($p[$field] !== '' && $p[$field] === $q[$field]) { $proof[]='shared '.$label.': '.$p[$field]; }
                }
                if (!$proof) { continue; }
                $key='review:'.$a.':'.$b; $buckets[$key]=[$a,$b]; $evidence[$key]=$proof;
            } }
        }
        $groups = []; $seen = [];
        foreach ($buckets as $key=>$ids) {
            if (count($ids) < 2) { continue; } sort($ids); $signature = implode(',', $ids); if (isset($seen[$signature])) { continue; } $seen[$signature] = true;
            $members = array_map(fn($id) => $this->info[$id], $ids);
            $backs = array_unique(array_map(fn($p) => $p['childhood'].'|'.$p['adulthood'], $members));
            $guids = array_unique(array_filter(array_column($members, 'guid'))); $warnings = [];
            if (count($backs) > 1) { $warnings[] = 'Different backstories: possibly distinct people; childhood changes are not identity proof.'; }
            if (count(array_filter($members, fn($p) => !$p['historical'] && !$p['dead'])) > 1) { $warnings[] = 'Multiple current living pawns: treat as distinct unless independently verified.'; }
            if (array_filter($members, fn($p) => $p['dead'])) { $warnings[] = 'Contains genuinely dead pawn(s); death is not evidence of a duplicate.'; }
            if (count($guids) > 1) { $warnings[] = 'Conflicting traveler GUIDs.'; }
            $confidence = str_starts_with($key, 'guid:') || (count($guids) === 1 && count(array_filter(array_column($members, 'guid'))) === count($members)) ? 'high: shared GUID' : (count($backs) === 1 ? 'possible: exact name/backstory' : 'low: name only');
            if (isset($evidence[$key])) {
                $confidence='low: changed name, review only';
                $warnings[]='Exact first name with '.implode('; ', $evidence[$key]).'. Changed nick/surname is not proof of identity.';
                if (in_array('', array_column($members, 'gender'), true)) { $warnings[]='Gender omitted on at least one record; no gender conflict observed, but equality is unproven.'; }
            }
            $groups[] = ['group'=>count($groups)+1, 'confidence'=>$confidence, 'warnings'=>$warnings, 'pawns'=>$members];
        }
        return $groups;
    }
    /** Automatic plan: each group with exactly one living current pawn keeps it and merges the rest. */
    public function automaticMap(?array $groups = null): array
    {
        $map = []; $sources = []; $targets = [];
        foreach ($groups ?? $this->groups() as $g) {
            $living = array_values(array_filter($g['pawns'], fn($p) => !$p['dead'] && !$p['historical'] && !$p['corpse_contained']));
            if (count($living) !== 1) { continue; }
            $to = $living[0];
            if (isset($sources[$to['id']])) { continue; }
            $entries = []; $conflict = false;
            foreach ($g['pawns'] as $p) {
                if ($p['id'] === $to['id'] || $p['corpse_contained'] || $p['race'] !== $to['race']) { continue; }
                if (isset($sources[$p['id']]) || isset($targets[$p['id']])) { $conflict = true; break; }
                $entries[$p['id']] = $to['id'];
            }
            if ($conflict || !$entries) { continue; }
            foreach ($entries as $from => $target) { $sources[$from] = true; }
            $targets[$to['id']] = true; $map += $entries;
        }
        return $map;
    }
    public function span(DOMElement $n): array { return $this->spans[spl_object_id($n)]; }
    public function fragment(DOMElement $n): string { [$s,,,$e] = $this->span($n); return substr($this->raw, $s, $e-$s); }
    public function edit(array $edits): string
    {
        if (!$edits) { return $this->raw; }
        // Validate in the original stable descending order. Equal-offset insertions
        // used to be prepended by substr_replace, so reverse their order on output.
        usort($edits, fn($a,$b) => $b[0] <=> $a[0]); $last = strlen($this->raw)+1;
        foreach ($edits as [$s,$e,$text]) {
            if ($s < 0 || $e < $s || $e > strlen($this->raw) || $e > $last) { throw new RuntimeException('Overlapping XML edits.'); }
            $last = $s;
        }
        $chunks = []; $cursor = 0;
        foreach (array_reverse($edits) as [$s,$e,$text]) { $chunks[] = substr($this->raw, $cursor, $s-$cursor); $chunks[] = $text; $cursor = $e; }
        $chunks[] = substr($this->raw, $cursor); return implode('', $chunks);
    }
    public static function numeric(string $id): string
    {
        if (!preg_match('/^.*?([0-9]+)$/D', $id, $m)) { throw new RuntimeException("Unsupported pawn ID $id."); } return $m[1];
    }
    public function owner(DOMElement $n): ?string
    {
        $path=[]; $owner=null;
        for ($a=$n; $a instanceof DOMElement; $a=$a->parentNode) {
            $key=spl_object_id($a);
            if (array_key_exists($key, $this->owners)) { $owner=$this->owners[$key]; break; }
            $path[$key]=$a;
            if (isset($this->pawnOwners[$key])) { $owner=$this->pawnOwners[$key]; break; }
        }
        foreach ($path as $key=>$node) { $this->ownerNodes[$key]=$node; $this->owners[$key]=$owner; }
        return $owner;
    }
    public static function snapshot(DOMElement $n): bool
    {
        return $n->tagName === 'li' && $n->parentNode?->nodeName === 'relationships' && $n->parentNode->parentNode instanceof DOMElement && self::value($n->parentNode->parentNode, 'def') === 'GateTravelerImplant';
    }
    public static function active(string $def): bool { return in_array($def, ['Spouse','Lover','Fiance'], true); }
    public static function romance(string $def): bool { return self::active($def) || in_array($def, ['ExSpouse','ExLover'], true); }
    public function consolidate(array $map): string
    {
        if (!$map) { return $this->raw; }
        $numeric = []; $removed = []; $authority = []; $edits = []; $append = []; $pending = []; $pendingImplant = [];
        $numbers=[]; $survivors=array_fill_keys(array_values($map), true);
        foreach ($this->pawns as $id=>$pawn) { $number=self::numeric($id); $numbers[$number]=($numbers[$number] ?? 0)+1; }
        foreach ($map as $from=>$to) {
            if (!isset($this->pawns[$from], $this->pawns[$to]) || $from === $to || isset($map[$to])) { throw new RuntimeException('Mappings need distinct existing sources and surviving targets; chains/cycles are forbidden.'); }
            if ($this->info[$from]['corpse_contained']) { throw new RuntimeException("Source $from is corpse-contained; removing its inner pawn would leave an invalid corpse. Corpse consolidation is unsupported."); }
            if ($this->info[$from]['race'] !== $this->info[$to]['race']) { throw new RuntimeException('Cannot consolidate different races.'); }
            if ($this->info[$to]['historical'] || $this->info[$to]['dead']) { throw new RuntimeException("Survivor $to must be living and not map=-2 (offworld holders are supported)."); }
            if (!in_array(strtolower(self::value($this->pawns[$to], 'healthTracker/healthState')), ['', 'mobile', 'down', '0', '1'], true)) { throw new RuntimeException("Unknown survivor health state on $to."); }
            $a=$this->info[$from]['guid']; $b=$this->info[$to]['guid'];
            if ($a !== '' && $b !== '' && $a !== $b) { throw new RuntimeException('Conflicting traveler GUIDs.'); }
            $number=self::numeric($from); $target=self::numeric($to);
            if ($numbers[$number] !== 1 || $numbers[$target] !== 1) { throw new RuntimeException('Numeric pawn ID collision.'); }
            $numeric[$number]=$target; $removed[$from]=true;
        }
        // Current survivor romance is authoritative, including rows owned by its partner.
        foreach ($this->elements as $n) {
            if ($n->tagName !== 'li' || $n->parentNode?->nodeName !== 'directRelations') { continue; }
            $owner=$this->owner($n); $other=preg_replace('/^Thing_/', '', self::value($n,'otherPawn')); $def=self::value($n,'def');
            if (isset($removed[$owner]) || isset($removed[$other]) || !self::active($def)) { continue; }
            if (isset($survivors[$owner])) { $authority[$owner][$other]=$def; }
            if (isset($survivors[$other])) { $authority[$other][$owner]=$def; }
        }
        $numericAuthority=[];
        foreach ($authority as $survivor=>$partners) { foreach ($partners as $partner=>$def) { $numericAuthority[self::numeric($survivor)][self::numeric((string)$partner)]=$def; } }
        $snapshotDestinations=[]; $survivorImplants=[];
        // Preserve directed Parent rows only, never resurrect historical romance.
        foreach ($map as $from=>$to) {
            $source=$this->pawns[$from]; $survivor=$this->pawns[$to];
            foreach ($source->getElementsByTagName('directRelations') as $container) {
                foreach ($container->childNodes as $row) {
                    if (!$row instanceof DOMElement || self::value($row,'def') !== 'Parent') { continue; }
                    $relations=self::child($survivor,'relations'); $dest=$relations ? self::child($relations,'directRelations') : null;
                    if ($dest) { $append[spl_object_id($dest)]['node']=$dest; $append[spl_object_id($dest)]['rows'][]=$this->fragment($row); }
                    else {
                        $pending[spl_object_id($survivor)]['node']=$survivor; $pending[spl_object_id($survivor)]['relations']=$relations;
                        $pending[spl_object_id($survivor)]['rows'][]=$this->fragment($row);
                    }
                }
            }
            foreach ($source->getElementsByTagName('relationships') as $container) {
                foreach ($container->childNodes as $row) {
                    if (!$row instanceof DOMElement || !self::snapshot($row) || self::value($row,'relationship') !== 'Parent') { continue; }
                    if (!array_key_exists($to, $snapshotDestinations)) {
                        $dest=null; foreach ($survivor->getElementsByTagName('relationships') as $possible) { if ($possible->parentNode instanceof DOMElement && self::value($possible->parentNode,'def') === 'GateTravelerImplant') { if ($dest) { throw new RuntimeException('Multiple survivor implants.'); } $dest=$possible; } }
                        $snapshotDestinations[$to]=$dest;
                    }
                    $dest=$snapshotDestinations[$to];
                    $copy=clone $row; $owner=self::child($copy,'owner');
                    if (!$owner) { $owner=$this->doc->createElement('owner'); $copy->appendChild($owner); }
                    if (trim($owner->textContent) === '' || trim($owner->textContent) === '-1') { $owner->textContent=self::numeric($from); }
                    if ($dest) { $append[spl_object_id($dest)]['node']=$dest; $append[spl_object_id($dest)]['rows'][]=$this->doc->saveXML($copy); }
                    else {
                        if (!array_key_exists($to, $survivorImplants)) {
                            $implant=null; foreach ($survivor->getElementsByTagName('li') as $possible) { if (self::value($possible,'def') === 'GateTravelerImplant') { $implant=$possible; break; } }
                            $survivorImplants[$to]=$implant;
                        }
                        $implant=$survivorImplants[$to];
                        if (!$implant) { throw new RuntimeException("Survivor $to lacks a GateTravelerImplant needed for Parent snapshot union."); }
                        $pendingImplant[spl_object_id($implant)]['node']=$implant; $pendingImplant[spl_object_id($implant)]['rows'][]=$this->doc->saveXML($copy);
                    }
                }
            }
            [$s,,,$e]=$this->span($source); $edits[]=[$s,$e,''];
        }
        // Objects owned by deleted pawns have no safe identity mapping.
        $nested=[];
        foreach ($map as $from=>$to) { foreach ($this->pawns[$from]->getElementsByTagName('id') as $id) { if ($id->parentNode !== $this->pawns[$from]) { $nested['Thing_'.trim($id->textContent)]=true; $nested[trim($id->textContent)]=true; } } }
        foreach ($this->elements as $n) {
            if (isset($removed[$this->owner($n)])) { continue; }
            foreach ($n->attributes as $attr) { if (isset($nested[trim($attr->value)])) { throw new RuntimeException('Referenced nested object would be deleted.'); } }
            if (!$n->childElementCount && isset($nested[trim($n->textContent)])) { throw new RuntimeException('Referenced nested object would be deleted at '.$n->getNodePath()); }
            foreach ($n->childNodes as $c) { if ($c instanceof DOMText && isset($nested[trim($c->textContent)])) { throw new RuntimeException('Referenced nested object would be deleted at '.$n->getNodePath()); } }
        }
        foreach ($append as $entry) {
            $n=$entry['node']; [$s,$open,$close,$end]=$this->span($n); $text=implode('', $entry['rows']);
            if ($open === $end) { $edits[]=[$s,$end,'<'.$n->tagName.'>'.$text.'</'.$n->tagName.'>']; }
            else { $edits[]=[$close,$close,$text]; }
        }
        // Survivors without a directRelations container get one created for the Parent union.
        foreach ($pending as $entry) {
            $n=$entry['node']; [$s,$open,$close,$end]=$this->span($n); $text=implode('', $entry['rows']); $relations=$entry['relations'];
            if ($relations) {
                [$rs,$ropen,$rclose,$rend]=$this->span($relations);
                if ($rclose === $rend) { $original=substr($this->raw,$rs,$rend-$rs); $edits[]=[$rs,$rend,rtrim(substr($original,0,-2)).'>'.'<directRelations>'.$text.'</directRelations></'.$relations->tagName.'>']; }
                else { $edits[]=[$rclose,$rclose,'<directRelations>'.$text.'</directRelations>']; }
            } elseif ($open === $end) {
                $original=substr($this->raw,$s,$end-$s); $edits[]=[$s,$end,rtrim(substr($original,0,-2)).'>'.'<relations><directRelations>'.$text.'</directRelations></relations></'.$n->tagName.'>'];
            } else {
                $edits[]=[$close,$close,'<relations><directRelations>'.$text.'</directRelations></relations>'];
            }
        }
        // Implants without a relationships container get one for the snapshot union.
        foreach ($pendingImplant as $entry) {
            $n=$entry['node']; [$s,$open,$close,$end]=$this->span($n); $text=implode('', $entry['rows']);
            if ($open === $end) { $original=substr($this->raw,$s,$end-$s); $edits[]=[$s,$end,rtrim(substr($original,0,-2)).'>'.'<relationships>'.$text.'</relationships></'.$n->tagName.'>']; }
            else { $edits[]=[$close,$close,'<relationships>'.$text.'</relationships>']; }
        }
        $stage=new self($this->edit($edits), true, false); $edits=[]; $things=[];
        foreach ($map as $from=>$to) { $things['Thing_'.$from]='Thing_'.$to; }
        foreach ($stage->elements as $n) {
            foreach ($n->attributes as $attr) { if (isset($things[trim($attr->value)])) { throw new RuntimeException('Unsupported attribute pawn reference.'); } }
            if ($n->childElementCount) {
                foreach ($n->childNodes as $c) { if ($c instanceof DOMText && isset($things[trim($c->textContent)])) { throw new RuntimeException('Unsupported mixed-content pawn reference.'); } } continue;
            }
            $value=trim($n->textContent); $target=$things[$value] ?? null;
            if (in_array($n->tagName,['owner','pawn'],true) && $n->parentNode instanceof DOMElement && self::snapshot($n->parentNode)) { $target=$numeric[$value] ?? $target; }
            if ($target !== null) { [, $s,$e]=$stage->span($n); $original=substr($stage->raw,$s,$e-$s); preg_match('/^\s*/',$original,$lead); preg_match('/\s*$/',$original,$trail); $edits[]=[$s,$e,$lead[0].$target.$trail[0]]; }
        }
        if ($edits) { $stage=new self($stage->edit($edits), true, false); } $edits=[]; $seen=[];
        foreach ($stage->elements as $row) {
            $snapshot=self::snapshot($row); $direct=$row->tagName === 'li' && $row->parentNode?->nodeName === 'directRelations';
            if (!$snapshot && !$direct) { continue; }
            $holder=$stage->owner($row); if (!$holder) { continue; }
            $owner=$snapshot ? self::value($row,'owner') : self::numeric($holder);
            if ($owner === '' || $owner === '-1') { $owner=self::numeric($holder); }
            $other=$snapshot ? self::value($row,'pawn') : preg_replace('/^Thing_/', '', self::value($row,'otherPawn'));
            if (!$snapshot) { if (!isset($stage->pawns[$other])) { continue; } $other=self::numeric($other); }
            $def=self::value($row,$snapshot ? 'relationship' : 'def'); $drop=$owner === $other;
            if (self::romance($def)) {
                foreach ([[$owner,$other],[$other,$owner]] as [$sid,$partner]) {
                    if (!isset($numericAuthority[$sid])) { continue; }
                    $expected=$numericAuthority[$sid][$partner] ?? null;
                    if ((self::active($def) && $expected !== $def) || (!self::active($def) && $expected !== null)) { $drop=true; }
                }
            }
            $key=spl_object_id($row->parentNode).':'.$owner.':'.$other.':'.$def;
            if (isset($seen[$key])) { $drop=true; } else { $seen[$key]=true; }
            if ($drop) { [$s,,,$e]=$stage->span($row); $edits[]=[$s,$e,'']; }
        }
        $result=$stage->edit($edits); if ($edits) { new self($result, false, false); } return $result;
    }
}

/** Read one key press from the terminal without requiring Enter. */
function readSingleKey(): string
{
    $isTty = function_exists('stream_isatty') ? @stream_isatty(STDIN) : false;
    $stty = $isTty ? trim((string) @shell_exec('stty -g 2>/dev/null')) : '';
    if ($stty === '') { $line = fgets(STDIN); return $line === false || $line === '' ? '' : $line[0]; }
    @shell_exec('stty -icanon -echo 2>/dev/null');
    try { $key = fgetc(STDIN); } finally { @shell_exec('stty '.escapeshellarg($stty).' 2>/dev/null'); }
    return $key === false ? '' : $key;
}

function pawnSaveMain(array $args): int
{
    $help="Usage: php Tools/consolidate_save_pawns.php SAVE.rws [--json] [--interactive]\n       ... SAVE.rws --merge=HumanOLD:HumanSURVIVOR [--merge=...] [--dry-run | --apply]\nDefault: automatically merge every unambiguous duplicate group, then ask before writing.\n--dry-run validates selected merges without writing. --apply backs up then replaces.\n--interactive shows groups and asks for survivor and explicit removed IDs per group.\n";
    if (in_array('--help',$args,true)) { echo $help; return 0; }
    $map=[]; $path=null; $json=false; $interactive=false; $apply=false; $dry=false;
    foreach (array_slice($args,1) as $arg) {
        if ($arg === '--json') { $json=true; } elseif ($arg === '--interactive') { $interactive=true; }
        elseif ($arg === '--apply') { $apply=true; } elseif ($arg === '--dry-run') { $dry=true; }
        elseif (str_starts_with($arg,'--merge=')) { $parts=explode(':',substr($arg,8)); if (count($parts)!==2 || isset($map[$parts[0]])) { throw new RuntimeException('Use one --merge=SOURCE:SURVIVOR per source.'); } $map[$parts[0]]=$parts[1]; }
        elseif (str_starts_with($arg,'--') || $path !== null) { throw new RuntimeException('Unexpected argument; see --help.'); } else { $path=$arg; }
    }
    if (!$path || is_link($path) || !is_file($path) || strtolower(pathinfo($path,PATHINFO_EXTENSION)) !== 'rws') { throw new RuntimeException('Supply a regular non-symlink .rws file.'); }
    if (($apply && $dry) || ($interactive && ($json || $map || $apply))) { throw new RuntimeException('Incompatible options.'); }
    $plain=!$json && !$interactive && !$map && !$apply && !$dry;
    $handle=fopen($path,'rb'); if (!$handle) { throw new RuntimeException('Cannot open save.'); }
    if (!flock($handle,LOCK_EX | LOCK_NB)) { fclose($handle); throw new RuntimeException('Cannot lock save: it may be in use by another process; try again later.'); } $temp=null;
    try {
        $stat=fstat($handle); if ($stat['nlink'] !== 1) { throw new RuntimeException('Hard-linked saves unsupported.'); }
        $raw=stream_get_contents($handle); if ($raw === false) { throw new RuntimeException('Cannot read save.'); }
        $save=new PawnSave($raw, $map !== [] || $interactive); $groups=$save->groups(); $auto=[];
        if (!$json) {
            if ($plain) {
                $auto=$save->automaticMap($groups);
                if ($auto) {
                    $fixed=array_unique(array_values($auto));
                    echo 'Found '.count($groups).' duplicate group(s); '.count($auto).' pawn(s) can be merged into '.count($fixed)." survivor(s).\n";
                    foreach ($auto as $from=>$to) {
                        $fromName=$save->info[$from]['name'] ?: '(unnamed)'; $toName=$save->info[$to]['name'] ?: '(unnamed)';
                        echo "  $fromName [$from] -> $toName [$to]\n";
                    }
                } elseif ($groups) {
                    echo "No automatic fixes: no group has exactly one living current survivor.\n";
                } else {
                    echo "No candidate groups with supported identity evidence.\n";
                }
            } else {
                foreach ($groups as $g) {
                    echo "Group {$g['group']} — {$g['confidence']}\n";
                    foreach ($g['pawns'] as $p) { echo "  {$p['id']} | {$p['name']} | map={$p['map']} | dead=".($p['dead']?'yes':'no')." | health={$p['health']} | {$p['childhood']} / {$p['adulthood']} | GUID=".($p['guid'] ?: '(none)')."\n    {$p['location']}\n"; }
                    foreach ($g['warnings'] as $w) { echo "  NOTE: $w\n"; }
                }
                if (!$groups) { echo "No candidate groups with supported identity evidence.\n"; }
            }
        }
        $consented=false;
        if ($plain && $auto) {
            echo 'Fix the entire file? [y/N] '; $consented=readSingleKey() === 'y'; echo PHP_EOL;
            if ($consented) { $apply=true; $save=new PawnSave($raw, true); $map=$auto; }
        }
        if ($interactive) {
            foreach ($groups as $g) {
                echo "Group {$g['group']}: survivor ID (Enter skips): "; $to=trim(fgets(STDIN) ?: ''); if ($to === '') { continue; }
                $ids=array_column($g['pawns'],'id'); if (!in_array($to,$ids,true)) { throw new RuntimeException('Survivor must be in this group.'); }
                echo 'Explicit IDs to remove, separated by spaces (Enter skips): '; $line=trim(fgets(STDIN) ?: ''); if ($line === '') { continue; }
                foreach (preg_split('/\s+/',$line) as $from) { if (!in_array($from,$ids,true) || isset($map[$from])) { throw new RuntimeException('Invalid/repeated source selection.'); } $map[$from]=$to; }
            }
        }
        $xml=$save->consolidate($map); $selected=[];
        foreach ($map as $from=>$to) { $selected[]=['remove'=>$save->info[$from], 'survivor'=>$save->info[$to]]; }
        if (!$json && $map) { foreach ($map as $from=>$to) { $fn=$save->info[$from]['name'] ?: '(unnamed)'; $tn=$save->info[$to]['name'] ?: '(unnamed)'; echo "Selected: $fn [$from] -> $tn [$to]".($save->info[$from]['dead']?' [DEAD SOURCE]':'').(!$save->info[$from]['historical']?' [CURRENT SOURCE]':'')."\n"; } }
        if ($interactive && $map && !$dry && !$consented) { echo 'Make changes to this file? [y/N] '; $apply=readSingleKey() === 'y'; echo PHP_EOL; }
        $backup=null;
        if ($apply && $map) {
            $backup=$path.'.before-pawn-consolidation-'.gmdate('Ymd_His').'.bak'; $b=@fopen($backup,'xb'); if (!$b) { throw new RuntimeException('Backup collision or creation failure: '.$backup); }
            try { if (!chmod($backup,$stat['mode'] & 0777) || fwrite($b,$raw)!==strlen($raw) || !fflush($b) || !fsync($b)) { throw new RuntimeException('Backup write failed.'); } } finally { fclose($b); }
            if (hash_file('sha256',$backup)!==hash('sha256',$raw)) { throw new RuntimeException('Backup verification failed.'); }
            $temp=tempnam(dirname($path),'.pawn-consolidate-');
            if (!$temp || file_put_contents($temp,$xml)!==strlen($xml) || !chmod($temp,$stat['mode'] & 0777)) { throw new RuntimeException('Cannot prepare replacement.'); }
            $t=fopen($temp,'rb'); try { if (!$t || !fsync($t)) { throw new RuntimeException('Cannot sync replacement.'); } } finally { if ($t) { fclose($t); } }
            clearstatcache(true,$path); $now=lstat($path);
            if (!$now || $now['ino']!==$stat['ino'] || $now['dev']!==$stat['dev'] || hash_file('sha256',$path)!==hash('sha256',$raw)) { throw new RuntimeException('Save changed during operation.'); }
            if (!rename($temp,$path)) { throw new RuntimeException('Atomic replacement failed.'); } $temp=null;
        }
        $report=['groups'=>$groups,'selected'=>$selected,'written'=>$backup!==null,'backup'=>$backup];
        if ($json) { echo json_encode($report,JSON_PRETTY_PRINT | JSON_UNESCAPED_SLASHES | JSON_THROW_ON_ERROR)."\n"; }
        else { echo $backup ? "Written; backup: $backup\n" : "No files written.\n"; }
        return 0;
    } finally { if ($temp && is_file($temp)) { unlink($temp); } flock($handle,LOCK_UN); fclose($handle); }
}
if (realpath($_SERVER['SCRIPT_FILENAME'] ?? '') === __FILE__) {
    try { exit(pawnSaveMain($argv)); } catch (Throwable $e) { fwrite(STDERR,'Error: '.$e->getMessage()."\n"); exit(1); }
}
