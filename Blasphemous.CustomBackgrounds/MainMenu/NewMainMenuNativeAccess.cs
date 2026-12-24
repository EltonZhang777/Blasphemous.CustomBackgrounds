using Blasphemous.ModdingAPI;
using Gameplay.UI.Others.MenuLogic;
using HarmonyLib;
using System;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// The only access path to private members of the native main menu. The publicized game reference
/// assemblies make direct calls compile, but those calls throw MethodAccessException at runtime;
/// Harmony's binders plus cached MethodInfo/FieldInfo invoke the real private members instead.
/// </summary>
internal static class NewMainMenuNativeAccess
{
    private static readonly NativeMethodAccess SetBackgroundSpriteAndAnimationAccess = NativeMethodAccess.Bind(
        typeof(NewMainMenu),
        "SetBackgroundSpriteAndAnimation",
        AccessTools.Method(typeof(NewMainMenu), "SetBackgroundSpriteAndAnimation", Type.EmptyTypes),
        ReportBindingFailure);

    private static readonly NativeMethodAccess UpdateBackgroundLabelTextAccess = NativeMethodAccess.Bind(
        typeof(NewMainMenu),
        "UpdateBackgroundLabelText",
        AccessTools.Method(typeof(NewMainMenu), "UpdateBackgroundLabelText", Type.EmptyTypes),
        ReportBindingFailure);

    private static readonly NativeFieldAccess BackgroundLabelAccess = NativeFieldAccess.Bind(
        typeof(NewMainMenu),
        "backgroundLabel",
        AccessTools.Field(typeof(NewMainMenu), "backgroundLabel"),
        ReportBindingFailure);

    internal static void SetBackgroundSpriteAndAnimation(NewMainMenu menu)
    {
        SetBackgroundSpriteAndAnimationAccess.Invoke(menu);
    }

    internal static void UpdateBackgroundLabelText(NewMainMenu menu)
    {
        UpdateBackgroundLabelTextAccess.Invoke(menu);
    }

    internal static Text GetBackgroundLabel(NewMainMenu menu)
    {
        return BackgroundLabelAccess.TryGetValue(menu, out object value) ? value as Text : null;
    }

    private static void ReportBindingFailure(string message)
    {
        ModLog.Error(message);
    }
}
