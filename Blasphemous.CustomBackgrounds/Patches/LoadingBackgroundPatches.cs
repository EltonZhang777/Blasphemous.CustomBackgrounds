using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using HarmonyLib;
using System.Collections.Generic;
using System.Linq;

namespace Blasphemous.CustomBackgrounds.Patches;

/// <summary>
/// Show mod loading screen
/// </summary>
[HarmonyPatch(typeof(UIController), "ShowLoad")]
class UIController_ShowLoad_ShowModLoadingBackground_Patch
{
    public static void Prefix(
        UIController __instance,
        bool show)
    {
        if (Core.GameModeManager.IsCurrentMode(GameModeManager.GAME_MODES.DEMAKE))  // arcade mini-game loading screen
        {
            if (!show) // loading screen is being deactivated by game
            {
                // disable all mod loading backgrounds on close, re-enabling vanilla
                BackgroundRegister.ArcadeLoadingBackgrounds.SelectUnlocked(true).ToList().ForEach(x => x.SetActive(false));
                PatchController.SetVanillaCounterpartActive<ArcadeLoadingBackground>(true);
                return;
            }
            else // loading screen is being activated by game
            {
                List<ArcadeLoadingBackground> activeBackgrounds = BackgroundRegister.ArcadeLoadingBackgrounds.SelectUnlocked(true).ToList().Where(x => Core.Events.GetFlag(x.info.activeFlag)).ToList();

                if (activeBackgrounds.Count == 0)
                    return;

                if (activeBackgrounds.Count > 1)
                {
                    ModLog.Warn($"More than one LoadingBackgrounds are active simultaneously!");
                }

                // enable mod backgrounds whose corresponding activeFlag is true
                if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart))
                {
                    PatchController.SetVanillaCounterpartActive<ArcadeLoadingBackground>(false);
                }
                activeBackgrounds.ForEach(x => x.SetActive(true));
            }
        }
        else  // main-game loading screen
        {
            MainMenu.MainMenuBackgroundSeriesController controller = Main.CustomBackgrounds?.MainMenuSeries;
            if (!show) // loading screen is being deactivated by game
            {
                controller?.OnLoadingHidden();
                // disable all mod loading backgrounds on close, re-enabling vanilla
                BackgroundRegister.LoadingBackgrounds.SelectUnlocked(true).ToList().ForEach(x => x.SetActive(false));
                PatchController.SetVanillaCounterpartActive<LoadingBackground>(true);
                return;
            }
            else // loading screen is being activated by game
            {
                if (controller != null)
                {
                    controller.OnLoadingShown(__instance);
                    return;
                }

                List<LoadingBackground> activeBackgrounds = BackgroundRegister.LoadingBackgrounds.SelectUnlocked(true).ToList().Where(x => Core.Events.GetFlag(x.info.activeFlag)).ToList();

                if (activeBackgrounds.Count == 0)
                    return;

                if (activeBackgrounds.Count > 1)
                {
                    ModLog.Warn($"More than one LoadingBackgrounds are active simultaneously!");
                }

                // enable mod backgrounds whose corresponding activeFlag is true
                if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart))
                {
                    PatchController.SetVanillaCounterpartActive<LoadingBackground>(false);
                }
                activeBackgrounds.ForEach(x => x.SetActive(true));
            }
        }
    }

    public static void Postfix(bool show)
    {
        if (!show || Core.GameModeManager.IsCurrentMode(GameModeManager.GAME_MODES.DEMAKE))
        {
            return;
        }

        Main.CustomBackgrounds?.MainMenuSeries?.OnLoadingAfterNativeShow();
    }
}
