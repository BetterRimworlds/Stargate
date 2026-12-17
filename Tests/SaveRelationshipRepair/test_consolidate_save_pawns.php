<?php
declare(strict_types=1);
require __DIR__.'/../../Tools/consolidate_save_pawns.php';

function verify(bool $ok, string $message): void { if (!$ok) { throw new RuntimeException($message); } }
function rejected(callable $fn, string $message): void
{
    try { $fn(); } catch (RuntimeException $e) { return; } throw new RuntimeException($message);
}
function relation(string $def, int $id): string { return "<li><def>$def</def><otherPawn>Thing_Human$id</otherPawn></li>"; }
function snapshot(int $owner, int $pawn, string $def='Parent'): string { return "<li><owner>$owner</owner><pawn>$pawn</pawn><relationship>$def</relationship></li>"; }
function person(int $id, string $name, int $map, string $child='ChildA', string $rows='', string $snapshots='', string $extra='', bool $dead=false, string $guid=''): string
{
    return '<li Class="Pawn"><def>Human</def><id>Human'.$id.'</id><map>'.$map.'</map><name Class="NameTriple"><first>'.$name.'</first><last>Test</last></name><story><childhood>'.$child.'</childhood><adulthood>Adult</adulthood></story><healthTracker>'.($dead?'<healthState>Dead</healthState>':'').'<hediffSet><hediffs><li><def>GateTravelerImplant</def><travelerId>'.$guid.'</travelerId><relationships>'.$snapshots.'</relationships></li></hediffs></hediffSet></healthTracker><relations><directRelations>'.$rows.'</directRelations></relations>'.$extra.'</li>';
}
function fixture(string $world, string $current, string $extra=''): string
{
    return "<?xml version='1.0' encoding='UTF-8'?>\r\n<!-- café untouched -->\r\n<savegame><game><world><worldPawns><pawnsDead>".$world.'</pawnsDead></worldPawns><offworldHolder>'.$current.'</offworldHolder></world>'.$extra."<untouched x='a > b' >  001 &amp; text </untouched></game></savegame>\r\n";
}

$raw=fixture(
    person(1,'Traveler',-2,'OldChild',relation('Parent',4).relation('Parent',4).relation('Lover',5),snapshot(-1,4).snapshot(3,1))
    .person(6,'Traveler',-2,'ChildA','','','',true)
    .person(12666,'Frederick',-2,'Shared','','','',true),
    person(2,'Traveler',-1,'ChildA',relation('Spouse',5).relation('Parent',4),snapshot(3,1).snapshot(2,1).snapshot(-1,2).snapshot(2,5,'ExSpouse'))
    .person(3,'Child',0,'ChildA',relation('Parent',1).relation('Parent',2),snapshot(3,1))
    .person(4,'Parent',0)
    .person(5,'Partner',0,'ChildA',relation('Spouse',2).relation('ExSpouse',1))
    .person(7,'OldPartner',0,'ChildA',relation('Lover',1))
    .person(706,'Shauna',0,'A').person(1884843,'Shauna',0,'B')
    .person(8,'Fredrik',0,'Shared'),
    '<quest><pawn>Thing_Human1</pawn><count>1</count><owner>1</owner></quest>'
);
$save=new PawnSave($raw); $groups=$save->groups();
// Regression cases for the chunk writer: compare with the prior stable,
// descending replacement semantics, especially insertions at shared offsets.
$writer=new PawnSave('<savegame>abcdefgh</savegame>');
foreach ([[], [[10,10,'A'],[10,10,'B']], [[10,12,'R'],[10,10,'I']], [[10,12,'R'],[12,12,'I']], [[10,11,'X'],[11,12,'Y']]] as $changes) {
    $expected=$writer->raw; $ordered=$changes;
    usort($ordered,fn($a,$b)=>$b[0]<=>$a[0]);
    foreach ($ordered as [$start,$end,$text]) { $expected=substr_replace($expected,$text,$start,$end-$start); }
    verify($writer->edit($changes)===$expected,'Chunk edits preserve descending replacement byte/order semantics');
}
rejected(fn()=>$writer->edit([[10,10,'I'],[10,12,'R']]),'Equal-offset replacement overlap remains rejected');
rejected(fn()=>$writer->edit([[10,13,'X'],[12,14,'Y']]),'Crossing edits remain rejected');
$nestedOwners=new PawnSave(fixture('',person(20,'Outer',0,'A','','',person(21,'Inner',0))));
foreach (array_reverse($nestedOwners->elements) as $node) {
    if ($node->tagName==='first') {
        $expected=trim($node->textContent)==='Inner' ? 'Human21' : 'Human20';
        verify($nestedOwners->owner($node)===$expected && $nestedOwners->owner($node)===$expected,'Cached ownership uses nearest recognized pawn');
    }
}
verify($nestedOwners->owner($nestedOwners->doc->documentElement)===null,'Unowned ancestors remain unowned');
rejected(fn()=>new PawnSave(fixture(person(1,'A',0,'A','','','',false,'bad'),''),false,false),'Light final validation still rejects malformed GUIDs');
verify(count($groups)===2,'Only exact names/GUIDs group; Frederick not Fredrik');
verify($groups[0]['confidence']==='low: name only','Changed childhood lowers confidence');
verify(count($groups[0]['warnings'])===2,'Backstory and observed death warnings');
verify(count($groups[1]['warnings'])===2,'Two distinct current Shaunas flagged');
verify($save->consolidate([])===$raw,'No implicit deletion');
verify($save->automaticMap()===['Human1'=>'Human2','Human6'=>'Human2'],'Automatic plan merges historical/dead copies into the only living survivor and skips ambiguous living groups');
$out=$save->consolidate(['Human1'=>'Human2']); $result=new PawnSave($out);
verify(!isset($result->pawns['Human1']) && isset($result->pawns['Human6'],$result->pawns['Human12666']),'Only explicitly selected pawn removed, dead retained');
verify(str_contains($out,"<untouched x='a > b' >  001 &amp; text </untouched>") && str_contains($out,"<!-- café untouched -->\r\n"),'Byte-exact untouched markup');
verify(str_contains($out,'<quest><pawn>Thing_Human2</pawn><count>1</count><owner>1</owner></quest>'),'Thing references remapped, arbitrary numeric values untouched');
$xp=new DOMXPath($result->doc);
verify($xp->query('//li[id="Human2"]/relations/directRelations/li[def="Parent" and otherPawn="Thing_Human4"]')->length===1,'Directed parent union deduplicated');
verify($xp->query('//li[id="Human3"]/relations/directRelations/li[def="Parent" and otherPawn="Thing_Human2"]')->length===1,'Incoming parent mapping deduplicated');
verify($xp->query('//li[id="Human4"]/relations/directRelations/li')->length===0,'No inverted parent rows');
$noRelations=str_replace('<relations><directRelations></directRelations></relations>','',person(2,'Traveler',-1,'ChildA'));
$missingContainer=fixture(person(1,'Traveler',-2,'ChildA',relation('Parent',4)), $noRelations.person(4,'Parent',0));
$missingOut=(new PawnSave($missingContainer))->consolidate(['Human1'=>'Human2']);
$missingXp=new DOMXPath((new PawnSave($missingOut))->doc);
verify($missingXp->query('//li[id="Human2"]/relations/directRelations/li[def="Parent" and otherPawn="Thing_Human4"]')->length===1,'Missing survivor directRelations container is created for Parent union');
$noImplantRel=str_replace('<relationships></relationships>','',person(2,'Traveler',-1,'ChildA'));
$missingSnap=fixture(person(1,'Traveler',-2,'ChildA','',snapshot(-1,4)), $noImplantRel.person(4,'Parent',0));
$snapOut=(new PawnSave($missingSnap))->consolidate(['Human1'=>'Human2']);
$snapXp=new DOMXPath((new PawnSave($snapOut))->doc);
verify($snapXp->query('//li[id="Human2"]//li[def="GateTravelerImplant"]/relationships/li[relationship="Parent" and pawn="4"]')->length===1,'Missing survivor implant relationships container is created for Parent snapshot union');
verify($xp->query('//li[id="Human2"]//relationships/li[owner="3" and pawn="2"]')->length===1,'Owner-direction target equals implant holder remains valid');
verify($xp->query('//li[id="Human2"]//relationships/li[owner="2" and pawn="4"]')->length===1,'Legacy owner materialized during union');
verify($xp->query('//li[id="Human2"]//relationships/li[pawn="2" and (owner="2" or owner="-1")]')->length===0,'Actual self snapshots removed');
verify($xp->query('//directRelations/li[def="ExSpouse" or def="Lover"]')->length===0,'Survivor spouse beats conflicting historical romance');
verify($xp->query('//directRelations/li[def="Spouse"]')->length===2,'Both current spouse directions retained');
verify($xp->query('//relationships/li[relationship="ExSpouse"]')->length===0,'Current spouse beats ex snapshot');
verify(!str_contains($out,'Thing_Human1<'),'No stale pawn Thing reference');
verify(!isset((new PawnSave($save->consolidate(['Human6'=>'Human2'])))->pawns['Human6']),'Dead source only removed when explicitly mapped');
rejected(fn()=>$save->consolidate(['Human1'=>'Human6']),'Dead survivor refused');
rejected(fn()=>$save->consolidate(['Human1'=>'Human2','Human2'=>'Human3']),'Mapping chains refused');
rejected(fn()=>new PawnSave('<savegame>'),'Malformed rejected');
rejected(fn()=>new PawnSave('<!DOCTYPE savegame [<!ENTITY x "x">]>'.$raw),'DTD rejected');
rejected(fn()=>new PawnSave(fixture(person(1,'A',-2),person(1,'A',0))),'Duplicate IDs refused');
$gear=fixture(person(1,'A',-2,'A','','','<equipment><li><id>Gun99</id></li></equipment>'),person(2,'A',0),'<quest><target>Thing_Gun99</target></quest>');
rejected(fn()=>(new PawnSave($gear))->consolidate(['Human1'=>'Human2']),'Referenced deleted gear refused');
$collision=str_replace('<id>Human4</id>','<id>Alien1</id>',$raw);
rejected(fn()=>(new PawnSave($collision))->consolidate(['Human1'=>'Human2']),'Numeric collision refused');
$guid=str_repeat('a',32);
$shared=new PawnSave(fixture(person(1,'OldName',-2,'A','','','',false,$guid),person(2,'NewName',-1,'B','','','',false,$guid)));
verify($shared->groups()[0]['confidence']==='high: shared GUID','GUID detects renamed identities');
verify(!isset((new PawnSave($shared->consolidate(['Human1'=>'Human2'])))->pawns['Human1']),'Offworld survivor supported');

// Actual review cases: nick added, married surname and childhood changed.
$jacobOld=str_replace('<last>Test</last>', '<nick/><last>Aparock</last>', person(1415320,'Jacob',-2,'Newborn79'));
$jacobNew=str_replace('<last>Test</last>', '<nick>Pecs</nick><last>Aparock</last>', person(1884852,'Jacob',0,'Child27'));
$claraOld=str_replace('<last>Test</last>', '<nick/><last>Aparock</last>', person(545568,'Clara',-2,'Child27'));
$claraNew=str_replace('<last>Test</last>', '<nick>Clara</nick><last>Hicks</last>', person(1884840,'Clara',0,'ColonyChild59'));
foreach (['jacobOld','jacobNew','claraOld','claraNew'] as $var) { $$var=str_replace('<story>','<story><birthLastName>Aparock</birthLastName>', $$var); }
$claraOld=str_replace('<story>','<gender>Female</gender><story>', $claraOld);
$claraNew=str_replace('<story>','<gender>Female</gender><story>', $claraNew);
$renamed=fixture($jacobOld.$claraOld,$jacobNew.$claraNew);
$review=new PawnSave($renamed); $reviewGroups=$review->groups();
verify(count($reviewGroups)===2,'Jacob and Clara reviewed despite nickname, surname and childhood changes');
foreach ($reviewGroups as $group) { verify($group['confidence']==='low: changed name, review only','Changed-name confidence always low'); }
verify($review->consolidate([])===$renamed,'Discovery never authorizes removal');
verify((new PawnSave($renamed,false))->groups()===$reviewGroups,'Memory-light listing yields identical candidates');
$conflict=str_replace('<nick>Clara</nick><last>Hicks</last></name>', '<nick>Clara</nick><last>Hicks</last></name><gender>Male</gender>', $claraNew);
verify((new PawnSave(fixture($claraOld,$conflict)))->groups()===[],'Explicit conflicting genders excluded from changed-name discovery');
$noEvidence=str_replace(['Aparock</birthLastName>','<adulthood>Adult</adulthood>'], ['Different</birthLastName>','<adulthood>OtherAdult</adulthood>'], $claraNew);
verify((new PawnSave(fixture($claraOld,$noEvidence)))->groups()===[],'First name without supporting evidence insufficient');
$corpsePawn=person(1,'CorpseSource',-2,'A','','','',true);
$corpsePawn='<innerPawn Class="Pawn">'.substr($corpsePawn,strlen('<li Class="Pawn">'),-strlen('</li>')).'</innerPawn>';
$corpseRaw=fixture('', '<thing Class="Corpse"><id>Corpse999</id>'.$corpsePawn.'</thing>'.person(2,'CorpseSource',0));
try { (new PawnSave($corpseRaw))->consolidate(['Human1'=>'Human2']); throw new LogicException('Corpse source was accepted'); }
catch (RuntimeException $e) { verify(str_contains($e->getMessage(),'corpse-contained'),'Corpse refusal gives actual reason'); }

$dir='/tmp/opencode/pawn-consolidation-'.bin2hex(random_bytes(6)); mkdir($dir,0700); $path=$dir.'/fixture.rws';
function cli(string $path, array $options): array
{
    $cmd=escapeshellarg(PHP_BINARY).' '.escapeshellarg(__DIR__.'/../../Tools/consolidate_save_pawns.php').' '.escapeshellarg($path);
    foreach ($options as $option) { $cmd.=' '.escapeshellarg($option); }
    exec($cmd.' 2>&1',$lines,$status); return [$status,implode("\n",$lines)];
}
try {
    file_put_contents($path,$raw); chmod($path,0640);
    $locked=fopen($path,'rb'); verify(flock($locked,LOCK_EX | LOCK_NB),'Fixture lock acquired');
    try {
        [$status,$text]=cli($path,['--json']);
        verify($status===1 && str_contains($text,'Cannot lock save') && file_get_contents($path)===$raw,'Contended lock fails clearly without mutation');
    } finally { flock($locked,LOCK_UN); fclose($locked); }
    foreach ([['--json'],['--json','--dry-run','--merge=Human1:Human2']] as $options) {
        [$status,$text]=cli($path,$options); verify($status===0,$text); verify(file_get_contents($path)===$raw && count(glob($dir.'/*'))===1,'List/dry-run no mutation or backup');
    }
    [$status,$text]=cli($path,['--json','--apply','--merge=Human1:Human2']); verify($status===0,$text);
    $report=json_decode($text,true,512,JSON_THROW_ON_ERROR);
    verify(file_get_contents($report['backup'])===$raw,'Exact original backup'); verify(file_get_contents($path)===$out,'Actual CLI XML matches plan');
    verify((fileperms($path)&0777)===0640,'Permissions retained');
    file_put_contents($path,$raw);
    for ($i=0;$i<10;$i++) { $backup=$path.'.before-pawn-consolidation-'.gmdate('Ymd_His',time()+$i).'.bak'; if (!file_exists($backup)) { file_put_contents($backup,'reserved'); } }
    verify(cli($path,['--apply','--merge=Human1:Human2'])[0]===1 && file_get_contents($path)===$raw,'Backup collision leaves original intact');
    $bad=$dir.'/bad.rws'; file_put_contents($bad,'<savegame>');
    verify(cli($bad,['--apply','--merge=Human1:Human2'])[0]===1 && file_get_contents($bad)==='<savegame>' && !glob($bad.'.*.bak'),'Malformed no mutation/backup');
    $corpsePath=$dir.'/corpse.rws'; file_put_contents($corpsePath,$corpseRaw);
    verify(cli($corpsePath,['--apply','--merge=Human1:Human2'])[0]===1 && file_get_contents($corpsePath)===$corpseRaw && !glob($corpsePath.'.*.bak'),'Corpse refusal leaves corpse, innerPawn and original file intact without backup');
    $link=$dir.'/link.rws'; symlink($path,$link); verify(cli($link,[])[0]===1,'Symlink refused');
} finally { foreach (glob($dir.'/*') as $file) { unlink($file); } rmdir($dir); }
echo "PASS: selective pawn consolidation fixtures and CLI\n";
