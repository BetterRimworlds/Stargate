using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;
using BetterRimworlds.Stargate.Saving;

namespace BetterRimworlds.Stargate.Services
{
    /// Persists the identity of a psychic bond while a pawn is serialized in a
    /// Stargate buffer. The snapshot deliberately contains no Pawn references;
    /// cross-world Scribe references are not reliable for this relationship.
    public sealed class StargatePsychicBondSnapshot : IExposable
    {
        public int pawnId;
        public Gender pawnGender = Gender.None;
        public string firstName;
        public string nickName;
        public string lastName;
        public string fullName;
        public bool ownerHadGene;
        public bool partnerHadGene;
        public bool pending;
        public bool restored;

        public StargatePsychicBondSnapshot Clone()
        {
            return new StargatePsychicBondSnapshot
            {
                pawnId = this.pawnId,
                pawnGender = this.pawnGender,
                firstName = this.firstName,
                nickName = this.nickName,
                lastName = this.lastName,
                fullName = this.fullName,
                ownerHadGene = this.ownerHadGene,
                partnerHadGene = this.partnerHadGene,
                pending = this.pending,
                restored = this.restored
            };
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref this.pawnId, "pawnId", 0);
            Scribe_Values.Look(ref this.pawnGender, "pawnGender", Gender.None);
            Scribe_Values.Look(ref this.firstName, "firstName");
            Scribe_Values.Look(ref this.nickName, "nickName");
            Scribe_Values.Look(ref this.lastName, "lastName");
            Scribe_Values.Look(ref this.fullName, "fullName");
            Scribe_Values.Look(ref this.ownerHadGene, "ownerHadGene", false);
            Scribe_Values.Look(ref this.partnerHadGene, "partnerHadGene", false);
            Scribe_Values.Look(ref this.pending, "pending", false);
            Scribe_Values.Look(ref this.restored, "restored", false);
        }

        public bool HasIdentity => this.pawnId != 0 && !this.fullName.NullOrEmpty();
    }

    public static class StargatePsychicBondService
    {
#if RIMWORLD14 || RIMWORLD15 || RIMWORLD16
        private static readonly FieldInfo BondedPawnField =
            typeof(Gene_PsychicBonding).GetField(
                "bondedPawn", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void CaptureBeforeStargateEntry(GateTravelerImplant implant)
        {
            Pawn pawn = implant?.pawn;
            if (pawn?.health?.hediffSet == null)
            {
                return;
            }

            implant.psychicBondSnapshotInitialized = true;
            if (pawn.genes == null)
            {
                return;
            }

            Gene_PsychicBonding gene = pawn.genes.GetFirstGeneOfType<Gene_PsychicBonding>();
            Hediff_PsychicBond bond = pawn.health.hediffSet.GetFirstHediffOfDef(
                HediffDefOf.PsychicBond) as Hediff_PsychicBond;
            Pawn partner = bond?.target as Pawn;
            if (partner == null && gene != null && BondedPawnField != null)
            {
                partner = BondedPawnField.GetValue(gene) as Pawn;
            }

            if (partner != null && !partner.Dead && partner != pawn)
            {
                if (implant.psychicBondSnapshot != null
                    && !MatchesSnapshotPawn(partner, implant.psychicBondSnapshot)
                    && (implant.psychicBondSnapshot.pending
                        || !HasBondTo(partner, pawn)
                        || !CanRestoreDirection(pawn, partner)
                        || !CanRestoreDirection(partner, pawn)))
                {
                    return;
                }

                implant.psychicBondSnapshot = MakeSnapshot(
                    partner,
                    ownerHadGene: gene != null,
                    partnerHadGene: partner.genes?.GetFirstGeneOfType<Gene_PsychicBonding>() != null);
                implant.psychicBondSnapshotCleared = false;
                return;
            }

            // A missing partner may simply be off-world. Clear a previous
            // snapshot only when the owner has deliberately lost its gene, or
            // when the known partner is present and no longer bonded.
            if (implant.psychicBondSnapshot == null)
            {
                return;
            }

            if (gene == null && implant.psychicBondSnapshot.ownerHadGene)
            {
                ClearSnapshot(implant);
                return;
            }

            Pawn knownPartner = FindBySnapshot(implant.psychicBondSnapshot);
            if (knownPartner != null && !HasBondTo(knownPartner, pawn)
                && implant.psychicBondSnapshot.restored
                && !implant.psychicBondSnapshot.pending)
            {
                ClearSnapshot(implant);
                return;
            }

            Pawn deadPartner = FindBySnapshot(
                implant.psychicBondSnapshot,
                PawnsFinder.All_AliveOrDead.Where(pawnCandidate => pawnCandidate != null),
                requireLive: false);
            if (deadPartner?.Dead == true)
            {
                ClearSnapshot(implant);
            }
        }

        public static void RestorePsychicBonds()
        {
            List<Pawn> pawns = PawnsFinder.All_AliveOrDead
                .Where(IsLivePawn)
                .ToList();

            foreach (Pawn pawn in pawns)
            {
                GateTravelerImplant implant = pawn.health?.hediffSet?.hediffs
                    ?.OfType<GateTravelerImplant>()
                    .FirstOrDefault();
                StargatePsychicBondSnapshot snapshot = implant?.psychicBondSnapshot;
                if (snapshot == null || !snapshot.HasIdentity
                    || !snapshot.pending)
                {
                    continue;
                }

                Pawn partner = FindBySnapshot(snapshot, pawns);
                if (partner == null || partner == pawn)
                {
                    Pawn deadPartner = FindBySnapshot(snapshot, PawnsFinder.All_AliveOrDead, requireLive: false);
                    if (deadPartner?.Dead == true)
                    {
                    ClearSnapshot(implant);
                    }
                    continue;
                }

                if (snapshot.ownerHadGene
                    && pawn.genes?.GetFirstGeneOfType<Gene_PsychicBonding>() == null)
                {
                        ClearSnapshot(implant);
                    continue;
                }

                if (snapshot.partnerHadGene
                    && partner.genes?.GetFirstGeneOfType<Gene_PsychicBonding>() == null)
                {
                    ClearSnapshot(implant);
                    continue;
                }

                if (HasTornBond(pawn) || HasTornBond(partner)
                    || !CanRestoreDirection(pawn, partner)
                    || !CanRestoreDirection(partner, pawn))
                {
                    ClearSnapshot(implant);
                    continue;
                }

                if (pawn.genes?.GetFirstGeneOfType<Gene_PsychicBonding>() == null
                    && partner.genes?.GetFirstGeneOfType<Gene_PsychicBonding>() == null)
                {
                    continue;
                }

                RestoreOneDirection(pawn, partner);
                RestoreOneDirection(partner, pawn);
                snapshot.pending = false;
                snapshot.restored = true;
            }
        }

        private static void RestoreOneDirection(Pawn pawn, Pawn partner)
        {
            Gene_PsychicBonding gene = pawn.genes?.GetFirstGeneOfType<Gene_PsychicBonding>();
            if (pawn.health?.hediffSet == null)
            {
                return;
            }

            if (gene != null)
            {
                BondedPawnField?.SetValue(gene, partner);
            }

            Hediff_PsychicBond existing = pawn.health.hediffSet.GetFirstHediffOfDef(
                HediffDefOf.PsychicBond) as Hediff_PsychicBond;
            if (existing == null)
            {
                existing = (Hediff_PsychicBond)HediffMaker.MakeHediff(
                    HediffDefOf.PsychicBond, pawn);
                existing.target = partner;
                pawn.health.AddHediff(existing);
            }

            existing.target = partner;
        }

        private static bool CanRestoreDirection(Pawn pawn, Pawn partner)
        {
            Gene_PsychicBonding gene = pawn.genes?.GetFirstGeneOfType<Gene_PsychicBonding>();
            if (gene != null && BondedPawnField != null
                && BondedPawnField.GetValue(gene) is Pawn current
                && current != partner
                && !SamePawnIdentity(current, partner))
            {
                return false;
            }

            if (gene != null && BondedPawnField == null)
            {
                return false;
            }

            Hediff_PsychicBond existing = pawn.health?.hediffSet?.GetFirstHediffOfDef(
                HediffDefOf.PsychicBond) as Hediff_PsychicBond;
            return existing == null || !(existing.target is Pawn other) || other == partner
                || SamePawnIdentity(other, partner);
        }

        private static StargatePsychicBondSnapshot MakeSnapshot(
            Pawn partner,
            bool ownerHadGene,
            bool partnerHadGene)
        {
            NameTriple triple = partner.Name as NameTriple;
            return new StargatePsychicBondSnapshot
            {
                pawnId = partner.thingIDNumber,
                pawnGender = partner.gender,
                firstName = triple?.First,
                nickName = triple?.Nick,
                lastName = triple?.Last,
                fullName = partner.Name?.ToStringFull,
                ownerHadGene = ownerHadGene,
                partnerHadGene = partnerHadGene,
                pending = true,
                restored = false
            };
        }

        private static Pawn FindBySnapshot(
            StargatePsychicBondSnapshot snapshot,
            IEnumerable<Pawn> candidates = null,
            bool requireLive = true)
        {
            if (snapshot == null || !snapshot.HasIdentity)
            {
                return null;
            }

            IEnumerable<Pawn> source = candidates ?? PawnsFinder.All_AliveOrDead;
            return source.FirstOrDefault(pawn => (!requireLive || IsLivePawn(pawn))
                && pawn.thingIDNumber == snapshot.pawnId
                && pawn.gender == snapshot.pawnGender
                && NameMatches(pawn.Name, snapshot));
        }

        private static bool NameMatches(Name name, StargatePsychicBondSnapshot snapshot)
        {
            if (name == null || snapshot == null)
            {
                return false;
            }

            NameTriple triple = name as NameTriple;
            if (triple != null && !snapshot.firstName.NullOrEmpty())
            {
                return triple.First == snapshot.firstName
                    && triple.Nick == snapshot.nickName;
            }

            return name.ToStringFull == snapshot.fullName;
        }

        private static bool SamePawnIdentity(Pawn first, Pawn second)
        {
            return first != null && second != null
                && first.thingIDNumber == second.thingIDNumber
                && first.gender == second.gender
                && first.Name != null && second.Name != null
                && (first.Name.Equals(second.Name)
                    || (first.Name is NameTriple firstTriple
                        && second.Name is NameTriple secondTriple
                        && firstTriple.First == secondTriple.First
                        && firstTriple.Nick == secondTriple.Nick));
        }

        private static bool HasBondTo(Pawn pawn, Pawn target)
        {
            Hediff_PsychicBond bond = pawn?.health?.hediffSet?.GetFirstHediffOfDef(
                HediffDefOf.PsychicBond) as Hediff_PsychicBond;
            return bond?.target == target;
        }

        private static bool HasTornBond(Pawn pawn)
        {
            return pawn?.health?.hediffSet?.HasHediff(HediffDefOf.PsychicBondTorn) == true;
        }

        private static bool IsLivePawn(Pawn pawn)
        {
            return pawn != null && !pawn.Dead && !pawn.Destroyed;
        }

        public static int ApplyPawnIdRemapsToSnapshots(
            IEnumerable<GateTravelerImplant> implants,
            IReadOnlyList<StargateLoadIdRemapper.PawnIdRemap> remaps)
        {
            if (implants == null || remaps == null || remaps.Count == 0)
            {
                return 0;
            }

            int updated = 0;
            foreach (GateTravelerImplant implant in implants)
            {
                StargatePsychicBondSnapshot snapshot = implant?.psychicBondSnapshot;
                if (snapshot == null)
                {
                    continue;
                }

                List<StargateLoadIdRemapper.PawnIdRemap> candidates = remaps
                    .Where(remap => remap.PreviousId == snapshot.pawnId
                        && (snapshot.pawnGender == Gender.None
                            || remap.PawnGender == Gender.None
                            || remap.PawnGender == snapshot.pawnGender)
                        && NameMatches(remap.PawnName, snapshot))
                    .ToList();
                List<StargateLoadIdRemapper.PawnIdRemap> exact = candidates
                    .Where(remap => remap.PawnName?.ToStringFull == snapshot.fullName)
                    .ToList();
                if (exact.Count == 1)
                {
                    candidates = exact;
                }
                else if (candidates.Count != 1)
                {
                    continue;
                }

                if (snapshot.pawnId != candidates[0].NewId)
                {
                    snapshot.pawnId = candidates[0].NewId;
                    updated++;
                }
            }

            return updated;
        }

        public static void AdoptGhostSnapshot(Pawn live, Pawn ghost)
        {
            if (live?.health?.hediffSet == null || ghost?.health?.hediffSet == null)
            {
                return;
            }

            GateTravelerImplant liveImplant = live.health.hediffSet.hediffs
                .OfType<GateTravelerImplant>().FirstOrDefault();
            GateTravelerImplant ghostImplant = ghost.health.hediffSet.hediffs
                .OfType<GateTravelerImplant>().FirstOrDefault();
            if (liveImplant != null && liveImplant.psychicBondSnapshot == null
                && ghostImplant?.psychicBondSnapshot != null)
            {
                if (!liveImplant.psychicBondSnapshotInitialized
                    && !liveImplant.psychicBondSnapshotCleared)
                {
                    liveImplant.psychicBondSnapshot = ghostImplant.psychicBondSnapshot.Clone();
                    liveImplant.psychicBondSnapshotInitialized = true;
                }
            }
        }

        private static void ClearSnapshot(GateTravelerImplant implant)
        {
            implant.psychicBondSnapshot = null;
            implant.psychicBondSnapshotCleared = true;
        }

        private static bool MatchesSnapshotPawn(Pawn pawn, StargatePsychicBondSnapshot snapshot)
        {
            return pawn != null && snapshot != null
                && pawn.thingIDNumber == snapshot.pawnId
                && pawn.gender == snapshot.pawnGender
                && NameMatches(pawn.Name, snapshot);
        }
#else
        public static void CaptureBeforeStargateEntry(GateTravelerImplant implant)
        {
        }

        public static void RestorePsychicBonds()
        {
        }

        public static int ApplyPawnIdRemapsToSnapshots(
            IEnumerable<GateTravelerImplant> implants,
            IReadOnlyList<StargateLoadIdRemapper.PawnIdRemap> remaps)
        {
            return 0;
        }

        public static void AdoptGhostSnapshot(Pawn live, Pawn ghost)
        {
        }
#endif
    }
}
