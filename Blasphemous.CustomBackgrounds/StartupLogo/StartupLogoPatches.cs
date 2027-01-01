using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Within the first Landing.Start, admits the already completed inline preparation on the main thread before
/// Update or rendering, then makes the once-only presentation decision after the original body has established
/// the native hierarchy. In ModdingAPI 3.0.1 initialization happens inside that original body, so admission can
/// occur in the prefix when already initialized or in the matching postfix otherwise. Later Starts do nothing.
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
