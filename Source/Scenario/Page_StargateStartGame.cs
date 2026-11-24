// ==== Source/Scenario/Page_StargateStartGame.cs ====
using RimWorld;
using UnityEngine;
using Verse;

namespace BetterRimworlds.Stargate;

/// Sentinel final page appended by Patch_Scenario_GetFirstConfigPage when the
/// scenario's last page is Page_ChooseIdeoPreset. Vanilla assumes a config page
/// follows the ideo chooser and dereferences `next` unconditionally, so this
/// page gives it a valid chain link and immediately starts the game.
internal sealed class Page_StargateStartGame : Page
{
    public override void PostOpen()
    {
        base.PostOpen();

        // No ConfigureStartingPawns part means nothing has initialized the
        // count yet; PrepForMapGen indexes the pawn list by this value.
        if (Find.GameInitData != null && Find.GameInitData.startingPawnCount < 0)
        {
            Find.GameInitData.startingPawnCount =
                Find.GameInitData.startingAndOptionalPawns?.Count ?? 0;
        }

        DoNext();
    }

    public override void DoWindowContents(Rect inRect)
    {
    }
}
