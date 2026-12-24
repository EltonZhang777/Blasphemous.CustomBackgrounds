using Blasphemous.CustomBackgrounds.Music.Production;
using Gameplay.UI;
using Gameplay.UI.Others.Buttons;
using HarmonyLib;

namespace Blasphemous.CustomBackgrounds.Patches;

// Observation-only Harmony hooks. Visual patches and selection logic are deliberately untouched.

[HarmonyPatch(typeof(Gameplay.UI.UIController), "ShowLoad")]
internal static class UIController_ShowLoad_MusicDisplayObservation_Patch
{
    [HarmonyPostfix]
    private static void Postfix(bool show)
    {
        MusicActivityBridge.OnLoadingObserved(show);
    }
}

[HarmonyPatch(typeof(DeadScreenWidget), "HideAll")]
internal static class DeadScreenWidget_HideAll_MusicDisplayObservation_Patch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        // HideAll is the vanilla screen teardown for both death presentations.
        MusicActivityBridge.EndPosition(MusicActivityBridge.DeathPosition);
        MusicActivityBridge.EndPosition(MusicActivityBridge.ArcadeDeathPosition);
    }
}

[HarmonyPatch(typeof(DeadScreenWidget), "OnDestroy")]
internal static class DeadScreenWidget_OnDestroy_MusicDisplayObservation_Patch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        MusicActivityBridge.EndPosition(MusicActivityBridge.DeathPosition);
        MusicActivityBridge.EndPosition(MusicActivityBridge.ArcadeDeathPosition);
    }
}

[HarmonyPatch(typeof(UIController), "OnLevelLoaded")]
internal static class UIController_OnLevelLoaded_MusicDisplayObservation_Patch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        // Vanilla forcibly stops/hides any full message on level load; no full-message visual
        // remains displayed even when the original coroutine was interrupted before its end.
        MusicActivityBridge.OnFullMessagesForceHidden();
    }
}
