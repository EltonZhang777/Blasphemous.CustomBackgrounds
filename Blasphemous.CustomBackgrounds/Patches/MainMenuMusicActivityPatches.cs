using Blasphemous.CustomBackgrounds.Music.Production;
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

[HarmonyPatch(typeof(NewMainMenu), "ProcessMoveInput")]
internal static class NewMainMenu_ProcessMoveInput_MusicDisplaySync_Patch
{
    [HarmonyPostfix]
    private static void Postfix(NewMainMenu __instance)
    {
        MusicActivityBridge.ObserveMenuState(__instance);
    }
}
