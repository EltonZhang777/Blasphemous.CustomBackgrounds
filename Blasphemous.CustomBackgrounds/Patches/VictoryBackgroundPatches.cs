using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Patches;

[HarmonyPatch(typeof(UIController), "ShowFullMessageCourrutine")]
class UIController_ShowFullMessageCourrutine_ShowModVictoryScreen_Patch
{
    [HarmonyPostfix]
    public static IEnumerator Postfix(
        IEnumerator result,
        UIController __instance,
        UIController.FullMensages message)
    {
        MainMenuBackgroundSeriesController series = Main.CustomBackgrounds?.MainMenuSeries;
        if (series == null)
        {
            yield return LegacyPostfix(result, message);
            yield break;
        }

        bool appeared = false;
        long appearance = 0;
        bool completed = false;
        try
        {
            // The first step activates fullMessages and selects its native type. Waiting for it
            // before attaching or looking up layers is essential: inactive UI is not discoverable
            // through active-scene lookup. Each following step preserves native fade/timing/input.
            while (result.MoveNext())
            {
                if (!appeared)
                {
                    appeared = true;
                    try
                    {
                        appearance = series.OnVictoryShown(__instance, message);
                    }
                    catch (Exception exception)
                    {
                        // Never strand the native full-message iterator after it has activated the
                        // message: the native fade, duration, fade-out and input gate must finish.
                        ModLog.Error($"Background series could not establish victory presentation: {exception.Message}");
                    }
                }

                yield return result.Current;
            }

            yield return new WaitForEndOfFrame();
            completed = true;
        }
        finally
        {
            if (!completed)
            {
                try
                {
                    series.OnVictoryAborted(appearance);
                }
                catch (Exception exception)
                {
                    ModLog.Error($"Background series could not abort victory presentation: {exception.Message}");
                }
            }
        }

        try
        {
            series.OnVictoryCompleted(appearance);
        }
        catch (Exception exception)
        {
            ModLog.Error($"Background series could not complete victory presentation: {exception.Message}");
        }
    }

    private static IEnumerator LegacyPostfix(IEnumerator result, UIController.FullMensages message)
    {
        // Prefix
        List<VictoryBackground> activeBackgrounds = BackgroundRegister.VictoryBackgrounds.SelectUnlocked(true).Where(x => Core.Events.GetFlag(x.info.activeFlag) && (x.victoryType == message)).ToList();
        if (activeBackgrounds.Count == 0)
        {
            // execute vanilla IEnumerator coroutine
            yield return result;
            yield break;
        }

        if (activeBackgrounds.Count > 1)
        {
            ModLog.Warn($"More than one VictoryBackgrounds are active simultaneously!");
        }
        if (activeBackgrounds.Any(x => x.info.disablesVanillaCounterpart))
        {
            PatchController.SetVanillaCounterpartActive<VictoryBackground>(false);
        }
        activeBackgrounds.ForEach(x => x.SetActive(true));

        // execute vanilla IEnumerator coroutine
        yield return result;

        // Postfix
        yield return new WaitForEndOfFrame();
        PatchController.SetVanillaCounterpartActive<VictoryBackground>(true);
        activeBackgrounds.ForEach(x => x.SetActive(false));
    }
}
