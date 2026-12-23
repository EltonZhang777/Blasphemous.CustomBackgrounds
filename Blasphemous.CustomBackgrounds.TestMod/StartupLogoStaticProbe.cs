#nullable disable
using Gameplay.UI.Others.MenuLogic;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Read-only observation companion for named manual real-game runs. It never changes a scene object, selects
/// a logo, drives input, changes timing, or decides whether the custom presentation is correct. Every emitted
/// value is read from actual Unity state; the absence of a log line is not evidence that an event occurred.
/// </summary>
public sealed class StartupLogoStaticProbe : MonoBehaviour
{
    private string _scenario = string.Empty;
    private Landing _landing;
    private CanvasGroup _nativePrompt;
    private Image _customImage;
    private int _landingNumber;
    private bool _observingLanding;
    private float _lastNativeAlpha = float.NaN;
    private float _lastCustomAlpha = float.NaN;
    private string _lastDisabledState;
    private int _auditCountdownFrames;
    private int _auditElapsedUpdates;
    private int _auditLandingNumber;
    private string _auditReason = string.Empty;

    internal void Initialize(string scenario)
    {
        _scenario = scenario;
    }

    private void Update()
    {
        EmitDueResourceAudit();
        ObserveLanding();
    }

    private void LateUpdate()
    {
        if (_landing == null || !_landing.isActiveAndEnabled || _nativePrompt == null || _customImage == null)
        {
            return;
        }

        float nativeAlpha = _nativePrompt.alpha;
        float customAlpha = _customImage.color.a;
        if (Changed(nativeAlpha, _lastNativeAlpha) || Changed(customAlpha, _lastCustomAlpha))
        {
            Emit(
                "OPACITY_SAMPLE",
                "landingNumber=" + _landingNumber
                + " pressAKeyCanvasGroupAlpha=" + F(nativeAlpha)
                + " customImageAlpha=" + F(customAlpha)
                + " customImageEnabled=" + _customImage.enabled
                + " customObjectActive=" + _customImage.gameObject.activeInHierarchy);
            _lastNativeAlpha = nativeAlpha;
            _lastCustomAlpha = customAlpha;
        }
    }

    private void ObserveLanding()
    {
        Landing current = UnityEngine.Object.FindObjectOfType<Landing>();
        if (_landing == null)
        {
            if (_observingLanding)
            {
                // Unity reports a destroyed native Landing as null. Its children are no longer queryable.
                // Cleanup destroys are end-of-frame operations, so the resource audit waits for the next Update.
                Emit(
                    "LANDING_UNLOADED",
                    "landingNumber=" + _landingNumber
                    + " landingDestroyed=true nativeHierarchyQueryable=false"
                    + " customLayerFoundInActiveHierarchy=" + (GameObject.Find("StartupLogo_CustomLayer") != null)
                    + " nativePressImageSurvived=false resourceAuditScheduledForNextFrame=true");
                ResetLandingObservation();
                ScheduleResourceAudit("landingUnloaded");
            }

            if (current != null)
            {
                _landing = current;
                _landingNumber++;
                _observingLanding = true;
                _lastNativeAlpha = float.NaN;
                _lastCustomAlpha = float.NaN;
                _lastDisabledState = null;
                DiscoverPresented(current);
            }

            return;
        }

        if (!_landing.gameObject.activeInHierarchy || !_landing.isActiveAndEnabled)
        {
            ObserveDisabledAlive(_landing);
            return;
        }

        _lastDisabledState = null;
    }

    private void ResetLandingObservation()
    {
        _landing = null;
        _observingLanding = false;
        _nativePrompt = null;
        _customImage = null;
        _lastNativeAlpha = float.NaN;
        _lastCustomAlpha = float.NaN;
        _lastDisabledState = null;
    }

    private void ObserveDisabledAlive(Landing landing)
    {
        Transform root = landing.transform;
        Transform main = Resolve(root, "MainMenu");
        Transform press = Resolve(root, "PressAKey");
        Transform ornament = press == null ? null : Resolve(press, "Background");
        Transform textPress = Resolve(root, "TextPress");
        Transform version = Resolve(root, "Version");
        Transform copyright = Resolve(root, "Copyright");
        Image mainImage = main == null ? null : main.GetComponent<Image>();
        Image pressImage = press == null ? null : press.GetComponent<Image>();
        Image ornamentImage = ornament == null ? null : ornament.GetComponent<Image>();
        CanvasGroup group = press == null ? null : press.GetComponent<CanvasGroup>();
        Animator pressAnimator = press == null ? null : press.GetComponent<Animator>();
        Animator landingAnimator = root.GetComponent<Animator>();
        Animator descendantAnimator = root.GetComponentInChildren<Animator>(true);
        GameObject layer = GameObject.Find("StartupLogo_CustomLayer");
        string state = "landingNumber=" + _landingNumber
            + " landingDestroyed=false landingActiveInHierarchy=" + landing.gameObject.activeInHierarchy
            + " landingComponentEnabled=" + landing.enabled
            + " mainMenuPresent=" + (main != null)
            + " mainMenuImagePresent=" + (mainImage != null)
            + " mainMenuImageEnabled=" + (mainImage != null && mainImage.enabled)
            + " pressAKeyPresent=" + (press != null)
            + " pressAKeyOwnImagePresent=" + (pressImage != null)
            + " pressAKeyOwnImageEnabled=" + (pressImage != null && pressImage.enabled)
            + " pressAKeyBackgroundOrnamentPresent=" + (ornament != null)
            + " pressAKeyBackgroundOrnamentImagePresent=" + (ornamentImage != null)
            + " pressAKeyBackgroundOrnamentEnabled=" + (ornamentImage != null && ornamentImage.enabled)
            + " pressAKeyCanvasGroupPresent=" + (group != null)
            + " pressAKeyCanvasGroupInteractable=" + (group != null && group.interactable)
            + " pressAKeyCanvasGroupBlocksRaycasts=" + (group != null && group.blocksRaycasts)
            + " pressAKeyAnimatorPresent=" + (pressAnimator != null)
            + " landingAnimatorPresent=" + (landingAnimator != null)
            + " descendantAnimatorPresentUnderLanding=" + (descendantAnimator != null)
            + " textPressPresent=" + (textPress != null)
            + " versionPresent=" + (version != null)
            + " copyrightPresent=" + (copyright != null)
            + " pressAKeyHasParent=" + (press != null && press.parent != null)
            + " pressAKeyAncestorChainReachesLanding=" + IsDescendantOf(press, root)
            + " customLayerFoundInActiveHierarchy=" + (layer != null)
            + " customLayerImagePresent=" + (layer != null && layer.GetComponent<Image>() != null);
        if (string.Equals(state, _lastDisabledState, StringComparison.Ordinal))
        {
            return;
        }

        _lastDisabledState = state;
        Emit("LANDING_DISABLED_NATIVE_STATE", state);
        // The state may still be transitional on the first disabled frame. Re-audit one frame after each
        // observed change, including the final restored state, so deferred Destroy operations have settled.
        ScheduleResourceAudit("landingDisabledAliveStateChanged");
    }

    private void ScheduleResourceAudit(string reason)
    {
        _auditReason = reason;
        _auditLandingNumber = _landingNumber;
        _auditCountdownFrames = 1;
        _auditElapsedUpdates = 0;
    }

    private void EmitDueResourceAudit()
    {
        if (_auditCountdownFrames <= 0)
        {
            return;
        }

        _auditCountdownFrames--;
        _auditElapsedUpdates++;
        if (_auditCountdownFrames > 0)
        {
            return;
        }

        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        Texture2D[] textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        GameObject[] gameObjects = Resources.FindObjectsOfTypeAll<GameObject>();
        List<string> ownedSprites = new();
        foreach (Sprite sprite in sprites)
        {
            if (sprite != null && OwnedName(sprite.name))
            {
                ownedSprites.Add(sprite.name);
            }
        }

        List<string> ownedTextures = new();
        foreach (Texture2D texture in textures)
        {
            if (texture != null && OwnedName(texture.name))
            {
                ownedTextures.Add(texture.name);
            }
        }

        int customLayers = 0;
        foreach (GameObject candidate in gameObjects)
        {
            if (candidate != null && string.Equals(candidate.name, "StartupLogo_CustomLayer", StringComparison.Ordinal))
            {
                customLayers++;
            }
        }

        Emit(
            "RESOURCE_AUDIT",
            "landingNumber=" + _auditLandingNumber
            + " auditReason=" + _auditReason
            + " updatesAfterSchedule=" + _auditElapsedUpdates
            + " ownedSpriteCount=" + ownedSprites.Count
            + " ownedSprites=" + NamesOrNone(ownedSprites)
            + " ownedTextureCount=" + ownedTextures.Count
            + " ownedTextures=" + NamesOrNone(ownedTextures)
            + " customLayerObjectsFound=" + customLayers);
    }

    private void DiscoverPresented(Landing landing)
    {
        Transform root = landing.transform;
        Transform main = Resolve(root, "MainMenu");
        Transform press = Resolve(root, "PressAKey");
        Transform ornament = press == null ? null : Resolve(press, "Background");
        Transform textPress = Resolve(root, "TextPress");
        Transform version = Resolve(root, "Version");
        Transform copyright = Resolve(root, "Copyright");
        Image mainImage = main == null ? null : main.GetComponent<Image>();
        Image pressImage = press == null ? null : press.GetComponent<Image>();
        Image ornamentImage = ornament == null ? null : ornament.GetComponent<Image>();
        CanvasGroup group = press == null ? null : press.GetComponent<CanvasGroup>();
        Animator pressAnimator = press == null ? null : press.GetComponent<Animator>();
        Animator landingAnimator = root.GetComponent<Animator>();
        Animator descendantAnimator = root.GetComponentInChildren<Animator>(true);
        _nativePrompt = group;

        GameObject customLayer = GameObject.Find("StartupLogo_CustomLayer");
        _customImage = customLayer == null ? null : customLayer.GetComponent<Image>();
        RectTransform customRect = customLayer == null ? null : customLayer.GetComponent<RectTransform>();
        bool customPresented = customLayer != null && _customImage != null && customRect != null;
        string layerState = "landingNumber=" + _landingNumber
            + " mainMenuImageActiveAndEnabled=" + (mainImage != null && mainImage.enabled && mainImage.gameObject.activeInHierarchy)
            + " mainMenuImageEnabled=" + (mainImage != null && mainImage.enabled)
            + " pressAKeyOwnImagePresent=" + (pressImage != null)
            + " pressAKeyImageEnabled=" + (pressImage != null && pressImage.enabled)
            + " pressAKeyBackgroundOrnamentPresent=" + (ornament != null)
            + " pressAKeyBackgroundImagePresent=" + (ornamentImage != null)
            + " pressAKeyBackgroundImageEnabled=" + (ornamentImage != null && ornamentImage.enabled)
            + " pressAKeyCanvasGroupPresent=" + (_nativePrompt != null)
            + " pressAKeyCanvasGroupInteractable=" + (_nativePrompt != null && _nativePrompt.interactable)
            + " pressAKeyCanvasGroupBlocksRaycasts=" + (_nativePrompt != null && _nativePrompt.blocksRaycasts)
            + " pressAKeyAnimatorPresent=" + (pressAnimator != null)
            + " landingAnimatorPresent=" + (landingAnimator != null)
            + " descendantAnimatorPresentUnderLanding=" + (descendantAnimator != null)
            + " pressAKeyAncestorChainReachesLanding=" + IsDescendantOf(press, root)
            + " textPressPresent=" + (textPress != null) + " versionPresent=" + (version != null)
            + " copyrightPresent=" + (copyright != null)
            + " allRequiredNativeObjectsPresent="
            + (mainImage != null && pressImage != null && ornamentImage != null && group != null
                && textPress != null && version != null && copyright != null)
            + " customLayerPresent=" + (customLayer != null)
            + " customPresentationPresent=" + customPresented
            + " nativeOnlyNoCustomPresentation=" + !customPresented;
        if (customPresented && main != null)
        {
            layerState += " customParentIsMainMenuParent=" + (customRect.parent == main.parent)
                + " mainMenuSiblingIndex=" + main.GetSiblingIndex()
                + " customSiblingIndex=" + customRect.GetSiblingIndex()
                + " pressAKeySiblingIndex=" + RelativeSiblingIndex(press, main)
                + " textPressSiblingIndex=" + RelativeSiblingIndex(textPress, main)
                + " versionSiblingIndex=" + RelativeSiblingIndex(version, main)
                + " copyrightSiblingIndex=" + RelativeSiblingIndex(copyright, main)
                + " customWidth=" + F(customRect.sizeDelta.x) + " customHeight=" + F(customRect.sizeDelta.y)
                + " customPreserveAspect=" + _customImage.preserveAspect
                + " customRaycastTarget=" + _customImage.raycastTarget
                + " customSpritePresent=" + (_customImage.sprite != null)
                + " customSpriteWidth=" + (_customImage.sprite == null ? "0" : F(_customImage.sprite.rect.width))
                + " customSpriteHeight=" + (_customImage.sprite == null ? "0" : F(_customImage.sprite.rect.height))
                + " customColorRgb=" + F(_customImage.color.r) + "," + F(_customImage.color.g) + "," + F(_customImage.color.b)
                + " customImageAlpha=" + F(_customImage.color.a);
        }

        Emit("FIRST_LANDING_PRESENTED", layerState);
        if (_nativePrompt != null)
        {
            _lastNativeAlpha = _nativePrompt.alpha;
            Emit(
                "OPACITY_SAMPLE",
                "landingNumber=" + _landingNumber + " pressAKeyCanvasGroupAlpha=" + F(_lastNativeAlpha)
                + " customImageAlpha=" + (_customImage == null ? "none" : F(_customImage.color.a)));
            if (_customImage != null)
            {
                _lastCustomAlpha = _customImage.color.a;
            }
        }
    }

    private void Emit(string eventName, string data)
    {
        Debug.Log("[StartupLogoProbe] event=" + eventName + " scenario=" + _scenario + " " + data);
    }

    private static bool OwnedName(string objectName)
    {
        return objectName != null && objectName.StartsWith("StartupLogo_", StringComparison.Ordinal);
    }

    private static string NamesOrNone(List<string> names)
    {
        return names.Count == 0 ? "none" : string.Join(",", names.ToArray());
    }

    private static string RelativeSiblingIndex(Transform item, Transform main)
    {
        return item != null && main != null && item.parent == main.parent
            ? item.GetSiblingIndex().ToString(CultureInfo.InvariantCulture)
            : "notDirectSibling";
    }

    private static bool Changed(float current, float previous)
    {
        return float.IsNaN(previous) || Math.Abs(current - previous) > 0.0005f;
    }

    private static string F(float value)
    {
        return value.ToString("0.#####", CultureInfo.InvariantCulture);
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

    private static Transform Resolve(Transform scope, string name)
    {
        foreach (Transform candidate in scope.GetComponentsInChildren<Transform>(true))
        {
            if (string.Equals(candidate.name, name, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }
}
