using BetterRimworlds.Stargate;
using BetterRimworlds.Stargate.Services;
using BetterRimworlds.Stargate.Saving;
using RimWorld;
using Verse;

static void Check(bool ok, string msg) { if (!ok) throw new Exception(msg); }
static Pawn P(int id, Gender g, string f, string n, string l, bool gene = true) {
    var p = new Pawn { thingIDNumber=id, gender=g, Name=new NameTriple(f,n,l) };
    if (gene) p.genes.AddGene(new Gene_PsychicBonding()); return p;
}
static GateTravelerImplant I(Pawn p) { p.health.hediffSet.hediffs.RemoveAll(h => h is GateTravelerImplant); var i=new GateTravelerImplant { pawn=p }; p.health.AddHediff(i); return i; }
static void B(Pawn a, Pawn b) => a.health.AddHediff(new Hediff_PsychicBond { def=HediffDefOf.PsychicBond, target=b });
static StargatePsychicBondSnapshot S(int id, Gender g, string f, string n, string l) =>
    new() { pawnId=id, pawnGender=g, firstName=f, nickName=n, lastName=l, fullName=$"{f} '{n}' {l}", ownerHadGene=true, pending=true };
static void World(params Pawn[] p) => PawnsFinder.Set(p);
static Pawn GeneBond(Pawn p) => p.genes.GetFirstGeneOfType<Gene_PsychicBonding>()?.BondedPawn;
static void Clear(Pawn p) => p.health.hediffSet.hediffs.RemoveAll(h => h is Hediff_PsychicBond || h.def == HediffDefOf.PsychicBondTorn);
static (Pawn owner, Pawn partner, GateTravelerImplant implant) Fixture(bool ownerGene = true, bool partnerGene = false) {
    var owner = P(101, Gender.Male, "Owner", "O", "One", ownerGene);
    var partner = P(102, Gender.Female, "Partner", "P", "Old", partnerGene);
    var implant = I(owner);
    implant.psychicBondSnapshot = S(102, Gender.Female, "Partner", "P", "Old");
    implant.psychicBondSnapshot.ownerHadGene = ownerGene;
    implant.psychicBondSnapshot.partnerHadGene = partnerGene;
    World(owner, partner);
    return (owner, partner, implant);
}

var a=P(1,Gender.Male,"A","A","One"); var b=P(2,Gender.Female,"B","B","Old");
var ai=I(a); B(a,b); B(b,a); World(a,b);
StargatePsychicBondService.CaptureBeforeStargateEntry(ai);
var snap=ai.psychicBondSnapshot;
Check(snap.pawnId==2 && snap.ownerHadGene && snap.partnerHadGene && snap.pending, "capture");
Check(!snap.GetType().GetFields().Any(f=>typeof(Pawn).IsAssignableFrom(f.FieldType)), "pawn reference in snapshot");

var values=Scribe_Values.Save(); snap.ExposeData(); var copy=new StargatePsychicBondSnapshot();
Scribe_Values.Load(values); copy.ExposeData();
Check(copy.pawnId==2 && copy.firstName=="B" && copy.pending, "Scribe roundtrip");

World(a); StargatePsychicBondService.CaptureBeforeStargateEntry(ai);
Clear(a);
StargatePsychicBondService.CaptureBeforeStargateEntry(ai);
Check(ai.psychicBondSnapshot!=null, "absent partner clears pending");
StargatePsychicBondService.RestorePsychicBonds();
Check(a.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicBond)==null
 && PawnsFinder.All_AliveOrDead.Count()==1, "unresolved snapshot must not manufacture a partner or bond");
var wrong=P(3,Gender.Male,"Wrong","W","Pawn"); Clear(a); B(a,wrong); World(a,wrong);
StargatePsychicBondService.CaptureBeforeStargateEntry(ai);
Check(ai.psychicBondSnapshot!=null && ai.psychicBondSnapshot.pawnId==2, "conflicting travel must retain pending snapshot");
b.Destroyed=true; World(a,b); StargatePsychicBondService.CaptureBeforeStargateEntry(ai);
Check(ai.psychicBondSnapshot!=null, "destroyed/offworld partner retains pending snapshot");

b.Destroyed=false; Clear(a); Clear(b); a.genes.Clear(); a.genes.AddGene(new Gene_PsychicBonding());
b.genes.Clear(); B(a,b); World(a,b); ai=I(a);
StargatePsychicBondService.CaptureBeforeStargateEntry(ai); Clear(a); Clear(b);
StargatePsychicBondService.RestorePsychicBonds();
Check(a.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicBond) is Hediff_PsychicBond
 && b.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicBond) is Hediff_PsychicBond
 && GeneBond(a)==b && ai.psychicBondSnapshot.restored, "reunion");
StargatePsychicBondService.RestorePsychicBonds();
Check(a.health.hediffSet.hediffs.OfType<Hediff_PsychicBond>().Count()==1, "idempotent");

Clear(a); Clear(b); a.genes.Clear(); b.genes.Clear(); b.genes.AddGene(new Gene_PsychicBonding()); B(a,b); Clear(a); Clear(b); var noGene=I(a); B(a,b); World(a,b);
StargatePsychicBondService.CaptureBeforeStargateEntry(noGene);
Check(noGene.psychicBondSnapshot!=null && !noGene.psychicBondSnapshot.ownerHadGene, "gene-less capture");
Clear(a); Clear(b);
StargatePsychicBondService.RestorePsychicBonds();
Check(a.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicBond)!=null
 && b.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.PsychicBond)!=null
 && GeneBond(b)==a, "gene-less restore");

var c=P(11,Gender.Male,"C","C","One"); var d=P(12,Gender.Female,"B","B","Old"); var idI=I(c); idI.psychicBondSnapshot=S(12,Gender.Female,"B","B","Old"); d.Name=new NameTriple("B","B","New");
World(c,d); StargatePsychicBondService.RestorePsychicBonds(); Check(idI.psychicBondSnapshot.restored, "surname tolerance");
foreach (var change in new Action[] {
 ()=>d.Name=new NameTriple("X","B","New"), ()=>d.Name=new NameTriple("B","X","New"),
 ()=>d.gender=Gender.Male, ()=>d.thingIDNumber=99 }) {
 idI.psychicBondSnapshot=S(12,Gender.Female,"B","B","Old"); change();
 StargatePsychicBondService.RestorePsychicBonds(); Check(!idI.psychicBondSnapshot.restored, "identity mismatch");
 d.thingIDNumber=12; d.gender=Gender.Female; d.Name=new NameTriple("B","B","New");
}

var stale=P(2,Gender.Female,"B","B","Old"); stale.Destroyed=true; Clear(a); Clear(b); a.genes.Clear(); a.genes.AddGene(new Gene_PsychicBonding()); b.genes.Clear(); b.genes.AddGene(new Gene_PsychicBonding());
var staleImplant=I(a); staleImplant.psychicBondSnapshot=S(2,Gender.Female,"B","B","Old");
var liveBond=new Hediff_PsychicBond { def=HediffDefOf.PsychicBond, target=stale }; a.health.AddHediff(liveBond);
World(a,stale,b); StargatePsychicBondService.RestorePsychicBonds();
Check(liveBond.target==b, "stale object must be replaced");

Clear(a); Clear(b); var other=P(3,Gender.Male,"O","O","Other"); var conflict=I(a);
conflict.psychicBondSnapshot=S(2,Gender.Female,"B","B","New"); B(a,other); B(b,other); World(a,b,other);
StargatePsychicBondService.RestorePsychicBonds(); Check(conflict.psychicBondSnapshot==null || !conflict.psychicBondSnapshot.restored, "conflict either end");

Clear(a); Clear(b); a.genes.Clear(); a.genes.AddGene(new Gene_PsychicBonding()); var guard=I(a);
guard.psychicBondSnapshot=S(2,Gender.Female,"B","B","New"); a.genes.Clear(); StargatePsychicBondService.CaptureBeforeStargateEntry(guard);
Check(guard.psychicBondSnapshot==null, "owner gene removal");
var death = Fixture(); death.partner.Dead=true;
StargatePsychicBondService.RestorePsychicBonds();
Check(death.implant.psychicBondSnapshot==null && GeneBond(death.owner)==null, "known death invalidates pending bond");
var torn = Fixture(); torn.partner.health.AddHediff(new Hediff { def=HediffDefOf.PsychicBondTorn });
StargatePsychicBondService.RestorePsychicBonds();
Check(torn.implant.psychicBondSnapshot==null && GeneBond(torn.owner)==null, "torn bond must not be resurrected");
var removedOwner = Fixture(); removedOwner.owner.genes.Clear();
StargatePsychicBondService.RestorePsychicBonds();
Check(removedOwner.implant.psychicBondSnapshot==null && removedOwner.partner.health.hediffSet.hediffs.Count==0, "owner gene removal blocks reunion");
var removedPartner = Fixture(partnerGene:true); removedPartner.partner.genes.Clear();
StargatePsychicBondService.RestorePsychicBonds();
Check(removedPartner.implant.psychicBondSnapshot==null && GeneBond(removedPartner.owner)==null, "partner gene removal blocks reunion");
foreach (bool conflictOnOwner in new[] { true, false }) {
    var pair = Fixture(); var stranger=P(103,Gender.Female,"Stranger","S","Other");
    B(conflictOnOwner ? pair.owner : pair.partner, stranger);
    StargatePsychicBondService.RestorePsychicBonds();
    Check(pair.implant.psychicBondSnapshot==null && GeneBond(pair.owner)==null,
        "a conflict on either side must block all reciprocal mutations");
}

var remap=S(22,Gender.Female,"B","B","Old"); var remapImplant=I(a); remapImplant.psychicBondSnapshot=remap;
var rm=new StargateLoadIdRemapper.PawnIdRemap(22,122,new NameTriple("B","B","New"),Gender.Female);
Check(StargatePsychicBondService.ApplyPawnIdRemapsToSnapshots(new[]{remapImplant},new[]{rm})==1, "remap API");
Check(remap.pawnId==122, "remap ID");
var exactRemap = Fixture();
var loose = new StargateLoadIdRemapper.PawnIdRemap(102,202,new NameTriple("Partner","P","Other"),Gender.Female);
var exact = new StargateLoadIdRemapper.PawnIdRemap(102,302,new NameTriple("Partner","P","Old"),Gender.Female);
Check(StargatePsychicBondService.ApplyPawnIdRemapsToSnapshots(new[]{exactRemap.implant},new[]{loose,exact})==1
 && exactRemap.implant.psychicBondSnapshot.pawnId==302, "unique exact-name remap must beat a loose candidate");
var ambiguousRemap = Fixture();
var looseTwo = new StargateLoadIdRemapper.PawnIdRemap(102,402,new NameTriple("Partner","P","Another"),Gender.Female);
Check(StargatePsychicBondService.ApplyPawnIdRemapsToSnapshots(new[]{ambiguousRemap.implant},new[]{loose,looseTwo})==0
 && ambiguousRemap.implant.psychicBondSnapshot.pawnId==102, "ambiguous remaps must preserve the original identity");
var adopted = Fixture(); var oldOwner=P(101,Gender.Male,"Owner","O","One");
var oldImplant=I(oldOwner); oldImplant.psychicBondSnapshot=adopted.implant.psychicBondSnapshot;
adopted.implant.psychicBondSnapshot=null;
StargatePsychicBondService.AdoptGhostSnapshot(adopted.owner,oldOwner);
Check(adopted.implant.psychicBondSnapshot!=null
 && !ReferenceEquals(adopted.implant.psychicBondSnapshot,oldImplant.psychicBondSnapshot), "ghost adoption must clone its value snapshot");
adopted.implant.psychicBondSnapshot=null; adopted.implant.psychicBondSnapshotInitialized=true;
StargatePsychicBondService.AdoptGhostSnapshot(adopted.owner,oldOwner);
Check(adopted.implant.psychicBondSnapshot==null, "an intentionally cleared bond must not inherit a ghost's stale snapshot");
var newBond=Fixture(); newBond.implant.psychicBondSnapshot.pending=false; newBond.implant.psychicBondSnapshot.restored=true;
var newPartner=P(104,Gender.Female,"New","N","Partner"); B(newBond.owner,newPartner);
StargatePsychicBondService.CaptureBeforeStargateEntry(newBond.implant);
Check(newBond.implant.psychicBondSnapshot.pawnId==102 && !newBond.implant.psychicBondSnapshot.pending,
    "a one-sided conflicting reference must not replace a fulfilled bond identity");
B(newPartner,newBond.owner);
newBond.owner.genes.GetFirstGeneOfType<Gene_PsychicBonding>().SetBond(newPartner);
newPartner.genes.GetFirstGeneOfType<Gene_PsychicBonding>().SetBond(newBond.owner);
StargatePsychicBondService.CaptureBeforeStargateEntry(newBond.implant);
Check(newBond.implant.psychicBondSnapshot.pawnId==104 && newBond.implant.psychicBondSnapshot.pending,
    "a fulfilled snapshot must allow capture of a later new bond");
Console.WriteLine("Passed psychic bond capture, Scribe, reunion, identity, stale object, guard, idempotence, and remap cases.");

namespace BetterRimworlds.Stargate {
 public class GateTravelerImplant:Hediff_Implant { public StargatePsychicBondSnapshot psychicBondSnapshot; public bool psychicBondSnapshotInitialized; public bool psychicBondSnapshotCleared; }
}
namespace BetterRimworlds.Stargate.Saving {
 public static class StargateLoadIdRemapper {
  public sealed class PawnIdRemap {
   public readonly int PreviousId, NewId; public readonly Name PawnName; public readonly Gender PawnGender;
   public PawnIdRemap(int oldId,int newId,Name name,Gender gender=Gender.None){PreviousId=oldId;NewId=newId;PawnName=name;PawnGender=gender;}
  }
 }
}
namespace RimWorld {
 public enum Gender { None,Male,Female }
 public static class HediffDefOf { public static HediffDef PsychicBond=new(){defName="PsychicBond"}; public static HediffDef PsychicBondTorn=new(){defName="PsychicBondTorn"}; }
 public class Gene_PsychicBonding { private Pawn bondedPawn; public Pawn BondedPawn=>bondedPawn; public void SetBond(Pawn partner)=>bondedPawn=partner; }
 public class Hediff_PsychicBond:Hediff { public Pawn target; }
}
namespace Verse {
 public interface IExposable { void ExposeData(); }
 public enum LoadSaveMode { Inactive,Saving,LoadingVars }
 public static class Scribe { public static LoadSaveMode mode; }
 public static class Scribe_Values {
  static Dictionary<string,object> d=new();
  public static Dictionary<string,object> Save(){d=new();Scribe.mode=LoadSaveMode.Saving;return d;}
  public static void Load(Dictionary<string,object>x){d=x;Scribe.mode=LoadSaveMode.LoadingVars;}
  public static void Look(ref int v,string k,int x=0){if(Scribe.mode==LoadSaveMode.Saving)d[k]=v;else if(d.TryGetValue(k,out var z))v=(int)z;}
  public static void Look(ref bool v,string k,bool x=false){if(Scribe.mode==LoadSaveMode.Saving)d[k]=v;else if(d.TryGetValue(k,out var z))v=(bool)z;}
  public static void Look(ref RimWorld.Gender v,string k,RimWorld.Gender x=RimWorld.Gender.None){if(Scribe.mode==LoadSaveMode.Saving)d[k]=v;else if(d.TryGetValue(k,out var z))v=(RimWorld.Gender)z;}
  public static void Look(ref string v,string k,string x=null){if(Scribe.mode==LoadSaveMode.Saving)d[k]=v;else if(d.TryGetValue(k,out var z))v=(string)z;}
 }
 public static class StringExtensions { public static bool NullOrEmpty(this string v)=>string.IsNullOrEmpty(v); }
 public class Name { public virtual string ToStringFull=>string.Empty; }
 public class NameTriple:Name { public string First,Nick,Last; public NameTriple(string f,string n,string l){First=f;Nick=n;Last=l;} public override string ToStringFull=>$"{First} '{Nick}' {Last}"; }
 public class Thing { public int thingIDNumber; public bool Dead,Destroyed; }
 public class Pawn:Thing { public RimWorld.Gender gender; public Name Name; public GeneTracker genes=new(); public HealthTracker health=new(); }
 public class GeneTracker { List<object> x=new(); public void AddGene(object g)=>x.Add(g); public void Clear()=>x.Clear(); public T GetFirstGeneOfType<T>() where T:class=>x.OfType<T>().FirstOrDefault(); }
 public class Hediff { public HediffDef def; } public class Hediff_Implant:Hediff { public Pawn pawn; } public class HediffDef { public string defName; }
 public class HealthTracker { public HediffSet hediffSet=new(); public void AddHediff(Hediff h)=>hediffSet.hediffs.Add(h); }
 public class HediffSet { public List<Hediff> hediffs=new(); public Hediff GetFirstHediffOfDef(HediffDef d)=>hediffs.FirstOrDefault(h=>h.def==d); public bool HasHediff(HediffDef d)=>GetFirstHediffOfDef(d)!=null; }
 public static class HediffMaker { public static Hediff MakeHediff(HediffDef d,Pawn p)=>new RimWorld.Hediff_PsychicBond{def=d}; }
 public static class PawnsFinder { static Pawn[] x=Array.Empty<Pawn>(); public static IEnumerable<Pawn> All_AliveOrDead=>x; public static void Set(params Pawn[] p)=>x=p; }
}
