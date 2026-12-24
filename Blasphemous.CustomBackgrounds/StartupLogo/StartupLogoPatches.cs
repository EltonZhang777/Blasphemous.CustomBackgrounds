using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Admits already prepared media before the original native Landing.Start body, then makes the once-only
/// presentation decision after that body has established the native hierarchy.
/// </summary>
[HarmonyPatch(typeof(Landing), "Start")]
internal static class Landing_Start_StartupLogoPatch
{
    private static void Prefix()
    {
        StartupLogoRuntime.Instance.HandleLandingStarting();
    }

    private static void Postfix(Landing __instance)
    {
        StartupLogoRuntime.Instance.HandleLandingStarted(__instance);
    }
}
