using Gameplay.UI.Others.MenuLogic;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Captured references into the native Landing hierarchy. Only the two prompt silhouette Images are ever changed.
/// </summary>
internal sealed class NativeLandingView
{
    private readonly bool _pressImageWasEnabled;
    private readonly bool _ornamentImageWasEnabled;

    private NativeLandingView(
        Landing nativeLanding,
        Image mainImage,
        CanvasGroup promptGroup,
        Image pressImage,
        Image ornamentImage)
    {
        NativeLanding = nativeLanding;
        MainImage = mainImage;
        PromptGroup = promptGroup;
        PressImage = pressImage;
        OrnamentImage = ornamentImage;
        _pressImageWasEnabled = pressImage.enabled;
        _ornamentImageWasEnabled = ornamentImage.enabled;
    }

    internal Landing NativeLanding { get; }

    internal Image MainImage { get; }

    internal CanvasGroup PromptGroup { get; }

    internal Image PressImage { get; }

    internal Image OrnamentImage { get; }

    internal static bool TryCapture(Landing landing, out NativeLandingView view, out string failureReason)
    {
        view = null;
        failureReason = null;
        if (landing == null)
        {
            failureReason = "the Landing component was unavailable";
            return false;
        }

        Transform root = landing.transform;
        Transform main = FindUnique(root, "MainMenu");
        Transform press = FindUnique(root, "PressAKey");
        Transform textPress = FindUnique(root, "TextPress");
        Transform version = FindUnique(root, "Version");
        Transform copyright = FindUnique(root, "Copyright");
        if (main == null || press == null || textPress == null || version == null || copyright == null)
        {
            failureReason = "the native Landing is missing a unique MainMenu, PressAKey, TextPress, Version or Copyright object";
            return false;
        }

        Transform background = FindUnique(press, "Background");
        if (background == null || background == press)
        {
            failureReason = "the native PressAKey object is missing its unique child Background ornament";
            return false;
        }

        Image mainImage = main.GetComponent<Image>();
        CanvasGroup promptGroup = press.GetComponent<CanvasGroup>();
        Image pressImage = press.GetComponent<Image>();
        Image ornamentImage = background.GetComponent<Image>();
        if (mainImage == null || promptGroup == null || pressImage == null || ornamentImage == null)
        {
            failureReason = "a required native Image or the PressAKey CanvasGroup is missing";
            return false;
        }

        if (!mainImage.enabled || !main.gameObject.activeInHierarchy || !press.gameObject.activeInHierarchy)
        {
            failureReason = "the native dark underlay or PressAKey prompt is not active";
            return false;
        }

        Transform layerParent = main.parent;
        if (layerParent == null || !IsDescendantOf(press, layerParent)
            || !IsDescendantOf(background, layerParent)
            || !IsDescendantOf(textPress, layerParent)
            || !IsDescendantOf(version, layerParent)
            || !IsDescendantOf(copyright, layerParent))
        {
            failureReason = "the native Landing layers do not share the dark underlay's parent";
            return false;
        }

        List<Transform> ordered = new();
        CollectPreorder(layerParent, ordered);
        int mainIndex = ordered.IndexOf(main);
        Transform[] afterCustom = { press, background, textPress, version, copyright };
        foreach (Transform native in afterCustom)
        {
            if (ordered.IndexOf(native) <= mainIndex || IsDescendantOf(native, main))
            {
                failureReason = "the native MainMenu underlay is not below every required native text and prompt layer";
                return false;
            }
        }

        view = new NativeLandingView(landing, mainImage, promptGroup, pressImage, ornamentImage);
        return true;
    }

    internal void HidePromptGraphics()
    {
        PressImage.enabled = false;
        OrnamentImage.enabled = false;
    }

    internal void RestorePromptGraphics()
    {
        if (PressImage != null)
        {
            PressImage.enabled = _pressImageWasEnabled;
        }

        if (OrnamentImage != null)
        {
            OrnamentImage.enabled = _ornamentImageWasEnabled;
        }
    }

    private static Transform FindUnique(Transform scope, string name)
    {
        Transform found = null;
        Transform[] transforms = scope.GetComponentsInChildren<Transform>(true);
        foreach (Transform candidate in transforms)
        {
            if (!string.Equals(candidate.name, name, System.StringComparison.Ordinal))
            {
                continue;
            }

            if (found != null)
            {
                return null;
            }

            found = candidate;
        }

        return found;
    }

    private static bool IsDescendantOf(Transform candidate, Transform ancestor)
    {
        Transform current = candidate;
        while (current != null)
        {
            if (current == ancestor)
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private static void CollectPreorder(Transform current, List<Transform> ordered)
    {
        ordered.Add(current);
        for (int i = 0; i < current.childCount; i++)
        {
            CollectPreorder(current.GetChild(i), ordered);
        }
    }
}
