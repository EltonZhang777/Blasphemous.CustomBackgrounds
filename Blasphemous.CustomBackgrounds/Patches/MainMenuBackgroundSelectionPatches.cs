using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.Patches;

/// <summary>
/// Extends background selection with unlocked mod backgrounds and the currently available
/// background series. Every ordinary target is resolved and presented explicitly from the owner's
/// cursor; the native relative original-only move must never run against a stale native index.
/// </summary>
[HarmonyPatch(typeof(NewMainMenu), "ProcessMoveInput")]
class NewMainMenu_ProcessMoveInput_IndexExtension_Patch
{
    public static bool Prefix(
        bool movingRight,
        NewMainMenu __instance,
        string ___soundOnMove,
        Text ___backgroundLabel)
    {
        CustomBackgrounds owner = Main.CustomBackgrounds;
        MainMenuBackgroundSeriesController controller = owner.MainMenuSeries;
        if (controller == null)
        {
            return true;
        }

        try
        {
            MainMenuSelectorMove move = MainMenuSelectorNavigation.Resolve(
                owner.MainMenuBgIndex,
                movingRight,
                owner.OrdinaryMainMenuEntryCount,
                controller.SelectorSeriesEntryCount);
            if (move.IsSeries)
            {
                return MoveToSeries(
                    move,
                    owner,
                    controller,
                    ___soundOnMove,
                    ___backgroundLabel);
            }

            controller.NavigateOrdinaryFromSelector(move, ___soundOnMove);
            return false;
        }
        catch (Exception exception)
        {
            // Input handlers run inside the game's update loop. Persistence and presentation
            // callbacks already diagnose their own failures; this is the final containment
            // boundary, and the native relative move must never run after an extension failure.
            controller.ReportSelectorInputFailure(exception);
            return false;
        }
    }

    private static bool MoveToSeries(
        MainMenuSelectorMove move,
        CustomBackgrounds owner,
        MainMenuBackgroundSeriesController controller,
        string soundOnMove,
        Text backgroundLabel)
    {
        IList<BackgroundSeriesEntry> entries = controller.AvailableEntries;
        int seriesIndex = move.EntryIndex;
        if (entries == null || seriesIndex < 0 || seriesIndex >= entries.Count)
        {
            owner.MainMenuBgIndex = move.PreviousCursor;
            controller.ApplyCurrentLabel(backgroundLabel);
            return false;
        }

        BackgroundSeriesEntry target = entries[seriesIndex];
        if (move.PreviousCursor >= 0
            && move.PreviousCursor < move.OrdinaryEntryCount
            && !controller.RememberOrdinaryBeforeSeries(move.PreviousCursor))
        {
            // The non-authoritative ordinary preference could not be persisted. Abort before
            // series selection so neither the runtime nor the visible menu changes.
            return false;
        }

        if (!controller.SelectSeriesFromSelector(target.Id))
        {
            // The controller has already synchronized the menu with the runtime's rejected or
            // recovery state: either the still-active old series, or ordinary visuals with a
            // remembered but inactive selection. Do not put the cursor back on an untrusted layer.
            return false;
        }

        if (!string.IsNullOrEmpty(soundOnMove))
        {
            Core.Audio.PlayOneShot(soundOnMove, default);
        }

        return false;
    }
}

/// <summary>Reopening the chooser restores the complete ordinary-plus-series ring.</summary>
[HarmonyPatch(typeof(NewMainMenu), "ShowChooseBackground")]
class NewMainMenu_ShowChooseBackground_SeriesRing_Patch
{
    public static void Postfix()
    {
        Main.CustomBackgrounds.MainMenuSeries?.OnChooseBackgroundOpened();
    }
}

/// <summary>
/// Binds a new main menu instance to the shared runtime and restores its remembered presentation.
/// </summary>
[HarmonyPatch(typeof(NewMainMenu), "Awake")]
class NewMainMenu_Awake_UpdateBackgroundIndexToModIndex_Patch
{
    public static void Postfix(NewMainMenu __instance)
    {
        Main.CustomBackgrounds.MainMenuSeries?.OnMenuAwake(__instance);
    }
}

/// <summary>
/// Keeps the selector label on the series display name while managed, or on the ordinary mod name.
/// </summary>
[HarmonyPatch(typeof(NewMainMenu), "UpdateBackgroundLabelText")]
class NewMainMenu_UpdateBackgroundLabelText_UpdateModText_Patch
{
    public static bool Prefix(Text ___backgroundLabel)
    {
        MainMenuBackgroundSeriesController controller = Main.CustomBackgrounds.MainMenuSeries;
        return controller == null || !controller.TryApplySeriesOrModLabel(___backgroundLabel);
    }
}

/// <summary>Hides managed presentation while the menu is off or fading out.</summary>
[HarmonyPatch(typeof(NewMainMenu), "SetState")]
class NewMainMenu_SetState_SeriesVisibility_Patch
{
    public static void Postfix(NewMainMenu __instance, NewMainMenu.MenuState state)
    {
        Main.CustomBackgrounds.MainMenuSeries?.OnMenuStateChanged(__instance, state);
    }
}

/// <summary>
/// The game's Back input handler reloads and repaints its saved ordinary original. Adopt that
/// ordinary baseline, then reapply only the runtime's already displayed direct instruction.
/// </summary>
[HarmonyPatch(typeof(NewMainMenu), "ProcessBackInput")]
class NewMainMenu_ProcessBackInput_SeriesPresentation_Patch
{
    public static void Postfix(NewMainMenu __instance)
    {
        Main.CustomBackgrounds.MainMenuSeries?.OnNativeBackCompleted(__instance);
    }
}

/// <summary>
/// Native ShowMenu calls SetState(MENU) and then repaints its own background. Reapply only the
/// runtime's displayed candidate after the native repaint for original, custom and mod branches.
/// </summary>
[HarmonyPatch(typeof(NewMainMenu), "ShowMenu")]
class NewMainMenu_ShowMenu_SeriesPresentation_Patch
{
    public static void Postfix(NewMainMenu __instance)
    {
        Main.CustomBackgrounds.MainMenuSeries?.OnNativeMenuShown(__instance);
    }
}
