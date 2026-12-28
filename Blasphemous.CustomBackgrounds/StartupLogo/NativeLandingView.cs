using Gameplay.UI.Others.MenuLogic;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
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
        Image ornamentImage,
        Transform layerParent,
        int layerSiblingIndex)
    {
        NativeLanding = nativeLanding;
        MainImage = mainImage;
        PromptGroup = promptGroup;
        PressImage = pressImage;
        OrnamentImage = ornamentImage;
        LayerParent = layerParent;
        LayerSiblingIndex = layerSiblingIndex;
        _pressImageWasEnabled = pressImage.enabled;
        _ornamentImageWasEnabled = ornamentImage.enabled;
    }

    internal Landing NativeLanding { get; }

    internal Image MainImage { get; }

    internal CanvasGroup PromptGroup { get; }

    internal Image PressImage { get; }

    internal Image OrnamentImage { get; }

    internal Transform LayerParent { get; }

    internal int LayerSiblingIndex { get; }

    internal static bool TryCapture(Landing landing, out NativeLandingView view, out string failureReason)
    {
        view = null;
        failureReason = null;
        if (landing == null)
        {
            failureReason = "the Landing component was unavailable";
            return false;
        }

        List<Transform> roots = CollectSceneRoots(landing);
        Transform main = FindUnique(roots, "MainMenu");
        Transform press = FindUnique(roots, "PressAKey");
        Transform textPress = FindUnique(roots, "TextPress");
        Transform version = FindUnique(roots, "Version");
        Transform copyright = FindUnique(roots, "Copyright");
        if (main == null || press == null || textPress == null || version == null || copyright == null)
        {
            failureReason = "the loaded Landing scene is missing a unique MainMenu, PressAKey, TextPress, Version or Copyright object";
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

        // Landing Manager is a sibling of Canvas, and the native prompt and text live under MainMenu.
        // A first child of MainMenu draws above MainMenu's own underlay Image and below every existing
        // child subtree, leaving PressAKey, CanvasGroup, Animator, and all native text objects in place.
        if (!IsStrictDescendantOf(press, main)
            || !IsStrictDescendantOf(background, main)
            || !IsStrictDescendantOf(textPress, main)
            || !IsStrictDescendantOf(version, main)
            || !IsStrictDescendantOf(copyright, main))
        {
            failureReason = "the native prompt or text layers are not descendants of the MainMenu underlay";
            return false;
        }

        view = new NativeLandingView(
            landing,
            mainImage,
            promptGroup,
            pressImage,
            ornamentImage,
            main,
            0);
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

    private static List<Transform> CollectSceneRoots(Landing landing)
    {
        List<Transform> roots = new();
        Scene scene = landing.gameObject.scene;
        if (scene.IsValid() && scene.isLoaded)
        {
            foreach (GameObject rootObject in scene.GetRootGameObjects())
            {
                if (rootObject != null)
                {
                    roots.Add(rootObject.transform);
                }
            }
        }

        if (roots.Count == 0)
        {
            Transform fallback = landing.transform.root;
            if (fallback != null)
            {
                roots.Add(fallback);
            }
        }

        return roots;
    }

    private static Transform FindUnique(List<Transform> roots, string name)
    {
        Transform found = null;
        foreach (Transform root in roots)
        {
            if (root == null)
            {
                continue;
            }

            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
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
        }

        return found;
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

    private static bool IsStrictDescendantOf(Transform candidate, Transform ancestor)
    {
        Transform current = candidate == null ? null : candidate.parent;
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
}
