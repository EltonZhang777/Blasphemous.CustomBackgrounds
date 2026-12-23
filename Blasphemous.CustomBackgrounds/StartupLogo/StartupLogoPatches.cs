using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>Captures the first native Landing after ModdingAPI has had the opportunity to initialize mods.</summary>
[HarmonyPatch(typeof(Landing), "Start")]
internal static class Landing_Start_StartupLogoPatch
{
    private static void Postfix(Landing __instance)
    {
        StartupLogoRuntime.Instance.HandleLandingStarted(__instance);
    }
}
