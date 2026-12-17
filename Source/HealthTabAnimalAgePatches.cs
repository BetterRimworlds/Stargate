#if RIMWORLD15 || RIMWORLD16 || RIMWORLD17
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.Stargate;

// RimWorld 1.5 removed the pawn summary (race + bio/chrono age) from the Health
// Overview tab. Humanlikes still have it on the Bio tab; animals do not.
[StaticConstructorOnStartup]
internal static class HealthTabAnimalAgePatches
{
    static HealthTabAnimalAgePatches()
    {
        var harmony = new Harmony("com.betterrimworlds.stargate.health-tab-animal-age");
        harmony.Patch(
            AccessTools.Method(typeof(HealthCardUtility), "DrawOverviewTab"),
            prefix: new HarmonyMethod(typeof(HealthTabAnimalAgePatches), nameof(DrawOverviewTab_Prefix)));
    }

    public static void DrawOverviewTab_Prefix(Rect rect, Pawn pawn, ref float curY)
    {
        if (pawn?.ageTracker == null || pawn.RaceProps.Humanlike)
        {
            return;
        }

        GameFont oldFont = Text.Font;
        TextAnchor oldAnchor = Text.Anchor;
        Color oldColor = GUI.color;

        curY += 4f;
        Text.Font = GameFont.Tiny;
        Text.Anchor = TextAnchor.UpperLeft;
        GUI.color = new Color(0.9f, 0.9f, 0.9f);

        string summary = pawn.gender == Gender.None
            ? (string)"PawnSummary".Translate(pawn.Named("PAWN"))
            : (string)"PawnSummaryWithGender".Translate(pawn.Named("PAWN"));

        Rect summaryRect = new Rect(0f, curY, rect.width, 34f);
        Widgets.Label(summaryRect, summary.CapitalizeFirst());
        if (Mouse.IsOver(summaryRect))
        {
            TooltipHandler.TipRegion(summaryRect, () => pawn.ageTracker.AgeTooltipString, 73412);
            Widgets.DrawHighlight(summaryRect);
        }

        GUI.color = oldColor;
        Text.Anchor = oldAnchor;
        Text.Font = oldFont;
        curY += 34f;
    }
}
#endif
