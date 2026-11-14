// ==== Source/Services/StargatePawnService.cs ====
using System.Linq;
using RimWorld;
using Verse;

namespace BetterRimworlds.Stargate.Services
{
    /// Pawn helpers that are not part of the removed relationship subsystem.
    public static class StargatePawnService
    {
        /// Ensures a travelling pawn carries the Gate Traveler Implant and
        /// records its buffer-entry age ledger. The implant is retained; it no
        /// longer stores or restores any relationship data.
        public static GateTravelerImplant AttachGateTravelerImplant(Pawn pawn)
        {
            HediffDef gateTravelerImplant = HediffDef.Named("GateTravelerImplant");

            // Find any existing implant hediff
            Hediff existingImplant = pawn.health.hediffSet.hediffs
                .FirstOrDefault(h => h.def == gateTravelerImplant);

            GateTravelerImplant implant = existingImplant as GateTravelerImplant;
            if (implant == null)
            {
                BodyPartRecord brain = pawn.RaceProps.body.AllParts.Find(bpr => bpr.def.defName == "Brain");

                implant = pawn.health.AddHediff(gateTravelerImplant, brain) as GateTravelerImplant;
            }

            StargateTravelIdentity.EnsureTravelerId(implant);
            implant?.RecordStargateBufferEntry();
            return implant;
        }
    }
}
