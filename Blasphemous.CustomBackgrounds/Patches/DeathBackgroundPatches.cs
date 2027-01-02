using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using Gameplay.UI.Others.Buttons;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Patches;

/// <summary>
/// For main game, show mod death background if any is activated
/// </summary>
[HarmonyPatch(typeof(DeadScreenWidget), "OnDeadAction")]
class DeadScreenWidget_OnDeadAction_ShowModDeathBackground_Patch
{
    [HarmonyPostfix]
    public static IEnumerator Postfix(
        IEnumerator result,
        DeadScreenWidget __instance)
    {
        MainMenuBackgroundSeriesController series = Main.CustomBackgrounds?.MainMenuSeries;
        if (series == null)
        {
            yield return LegacyPostfix(result);
            yield break;
        }

        long appearance = 0;
        try
        {
            appearance = series.OnDeathShown(UIController.instance);
        }
        catch (Exception exception)
        {
            // Series presentation is optional. It must never prevent the native death iterator
            // from setting its blocker, waiting for input, fading and respawning the Penitent.
            ModLog.Error($"Background series could not establish death presentation: {exception.Message}");
        }

        bool completed = false;
        try
        {
            // The native iterator remains untouched: dialog wait, blockers, fades, input wait,
            // respawn callback, reverb and every delay execute in their original order.
            yield return result;
            yield return new WaitForSeconds(1.5f);
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                try
                {
                    series.OnDeathAborted(appearance);
                }
                catch (Exception exception)
                {
                    ModLog.Error($"Background series could not abort death presentation: {exception.Message}");
                }
            }
        }

        try
        {
            series.OnDeathCompleted(appearance);
        }
        catch (Exception exception)
        {
            ModLog.Error($"Background series could not complete death presentation: {exception.Message}");
        }
    }

    private static IEnumerator LegacyPostfix(IEnumerator result)
    {
        // Prefix
        List<DeathBackground> activeBackgrounds = BackgroundRegister.DeathBackgrounds.SelectUnlocked(true).ToList().Where(x => Core.Events.GetFlag(x.info.activeFlag)).ToList();
        if (activeBackgrounds.Count == 0)
        {
            // execute vanilla IEnumerator coroutine
            yield return result;
            yield break;
        }

        if (activeBackgrounds.Count > 1)
        {
            ModLog.Warn($"More than one DeathBackgrounds are active simultaneously!");
        }
        if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart == true))
        {
            PatchController.SetVanillaCounterpartActive<DeathBackground>(false);
        }
        activeBackgrounds.ForEach(x => x.SetActive(true));

        // execute vanilla IEnumerator coroutine
        yield return result;

        // Postfix
        yield return new WaitForSeconds(1.5f);
        activeBackgrounds.ForEach(x => x.SetActive(false));
        PatchController.SetVanillaCounterpartActive<DeathBackground>(true);
    }
}

/// <summary>
/// For mini-game, show mod death background if any is activated
/// </summary>
[HarmonyPatch(typeof(DeadScreenWidget), "OnDeadDemake")]
class DeadScreenWidget_OnDeadDemake_ShowModDeathBackground_Patch
{
    [HarmonyPostfix]
    public static IEnumerator Postfix(
        IEnumerator result,
        DeadScreenWidget __instance)
    {
        // Prefix
        List<ArcadeDeathBackground> activeBackgrounds = BackgroundRegister.ArcadeDeathBackgrounds.SelectUnlocked(true).ToList().Where(x => Core.Events.GetFlag(x.info.activeFlag)).ToList();
        if (activeBackgrounds.Count == 0)
        {
            // execute vanilla IEnumerator coroutine
            yield return result;
            yield break;
        }

        if (activeBackgrounds.Count > 1)
        {
            ModLog.Warn($"More than one DeathBackgrounds are active simultaneously!");
        }
        if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart == true))
        {
            PatchController.SetVanillaCounterpartActive<ArcadeDeathBackground>(false);
        }
        activeBackgrounds.ForEach(x => x.SetActive(true));

        // execute vanilla IEnumerator coroutine
        yield return result;

        // Postfix
        yield return new WaitForSeconds(1.5f);
        activeBackgrounds.ForEach(x => x.SetActive(false));
        PatchController.SetVanillaCounterpartActive<ArcadeDeathBackground>(true);
    }
}
