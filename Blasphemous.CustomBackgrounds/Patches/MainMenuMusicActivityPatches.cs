using Blasphemous.CustomBackgrounds.Music.Production;
using Gameplay.UI;
using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;

namespace Blasphemous.CustomBackgrounds.Patches;

[HarmonyPatch(typeof(NewMainMenu), "SetState")]
internal static class NewMainMenu_SetState_MusicDisplaySync_Patch
{
    [HarmonyPostfix]
    private static void Postfix(NewMainMenu __instance)
    {
        MusicActivityBridge.ObserveMenuState(__instance);
    }
}

[HarmonyPatch(typeof(UIController), "HideMainMenu")]
internal static class UIController_HideMainMenu_MusicDisplayEnd_Patch
{
    [HarmonyPostfix]
    private static void Postfix()
    {
        // HideMainMenu deactivates the widget without calling NewMainMenu.SetState(OFF).
        MusicActivityBridge.OnMainMenuHidden();
    }
}

[HarmonyPatch(typeof(NewMainMenu), "ProcessMoveInput")]
internal static class NewMainMenu_ProcessMoveInput_MusicDisplaySync_Patch
{
    [HarmonyPostfix]
    private static void Postfix(NewMainMenu __instance)
    {
        MusicActivityBridge.ObserveMenuState(__instance);
    }
}
