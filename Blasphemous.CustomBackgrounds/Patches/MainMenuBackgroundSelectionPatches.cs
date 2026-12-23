using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.Patches;

/// <summary>
/// Extends background selection with unlocked mod backgrounds and the currently available
/// background series. Ordinary-to-ordinary navigation retains the original behaviour.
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
        int previousIndex = owner.MainMenuBgIndex;
        owner.MainMenuBgIndex += movingRight ? 1 : -1;
        int newIndex = owner.MainMenuBgIndex;
        int ordinaryCount = owner.OrdinaryMainMenuEntryCount;

        if (newIndex >= ordinaryCount)
        {
            return MoveToSeries(
                movingRight,
                previousIndex,
                newIndex,
                ordinaryCount,
                owner,
                ___soundOnMove,
                ___backgroundLabel);
        }

        MainMenuBackgroundSeriesController controller = owner.MainMenuSeries;
        bool hadManagedPresentation = controller != null && controller.State.Active;
        bool wasSeriesCursor = previousIndex >= ordinaryCount;
        if (controller != null && (wasSeriesCursor || controller.HasRememberedSeries))
        {
            // Leaving a managed selection explicitly hands ownership back to ordinary.
            controller.SelectOrdinaryFromSelector(newIndex);
        }
        else
        {
            // Already ordinary: only remember the manual choice; do not repeat runtime persistence.
            controller?.RememberOrdinaryNavigation(newIndex);
        }

        // disable all mod backgrounds, as ordinary selection did before series existed
        BackgroundRegister.Backgrounds.ToList().ForEach(x => x.SetActive(false));

        if (newIndex < 4)
        {
            if (hadManagedPresentation)
            {
                if (___soundOnMove != string.Empty)
                {
                    Core.Audio.PlayOneShot(___soundOnMove, default);
                }

                controller.PresentOrdinaryChoice();
                return false;
            }

            // Special fixes for native selection boundaries remain unchanged for ordinary choices.
            if (owner.MainMenuBgIndex == 3 && __instance.bgIndex == 3)
            {
                __instance.bgIndex = 4;
            }

            if (owner.MainMenuBgIndex == 0 && __instance.bgIndex == 0)
            {
                __instance.bgIndex = -1;
            }

            PatchController.SetVanillaCounterpartActive<MainMenuBackground>(true);
            return true;
        }

        // play GUI audio
        if (___soundOnMove != string.Empty)
        {
            Core.Audio.PlayOneShot(___soundOnMove, default);
        }

        MainMenuBackground target = owner.UnlockedMainMenuBackgrounds[owner.ModMainMenuBgIndex];
        if (hadManagedPresentation)
        {
            // A managed direct draw may have hidden the native layer, so restore the manual choice's counterpart.
            PatchController.SetVanillaCounterpartActive<MainMenuBackground>(!target.info.disablesVanillaCounterpart);
        }
        else if (target.info.disablesVanillaCounterpart)
        {
            PatchController.SetVanillaCounterpartActive<MainMenuBackground>(false);
        }

        target.SetActive(true);
        ___backgroundLabel.text = target.ColoredLocalizedName;
        return false;
    }

    private static bool MoveToSeries(
        bool movingRight,
        int previousIndex,
        int newIndex,
        int ordinaryCount,
        CustomBackgrounds owner,
        string soundOnMove,
        Text backgroundLabel)
    {
        MainMenuBackgroundSeriesController controller = owner.MainMenuSeries;
        IList<BackgroundSeriesEntry> entries = controller?.AvailableEntries;
        int seriesIndex = newIndex - ordinaryCount;
        if (entries == null || seriesIndex < 0 || seriesIndex >= entries.Count)
        {
            owner.MainMenuBgIndex = previousIndex;
            controller?.ApplyCurrentLabel(backgroundLabel);
            return false;
        }

        BackgroundSeriesEntry target = entries[seriesIndex];
        if (previousIndex >= 0 && previousIndex < ordinaryCount)
        {
            controller.RememberOrdinaryNavigation(previousIndex);
        }

        if (!controller.SelectSeriesFromSelector(target.Id))
        {
            // The controller has already synchronized the menu with the runtime's rejected or
            // recovery state: either the still-active old series, or ordinary visuals with a
            // remembered but inactive selection. Do not put the cursor back on an untrusted layer.
            return false;
        }

        if (soundOnMove != string.Empty)
        {
            Core.Audio.PlayOneShot(soundOnMove, default);
        }

        return false;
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
