using Gameplay.UI.Others.MenuLogic;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Passive lifetime observer on the owned custom layer. It reads the actual native CanvasGroup alpha, even
/// while the native Landing is merely disabled. The retained native reference is used only to detect
/// destruction or missing targets. It has no input handling, timer, or dismissal behavior of its own.
/// </summary>
internal sealed class StartupLogoSession : MonoBehaviour
{
    private StartupLogoRuntime _runtime;
    private Landing _nativeLanding;
    private CanvasGroup _nativePromptGroup;
    private Image _customImage;

    internal void Configure(
        StartupLogoRuntime runtime,
        Landing nativeLanding,
        CanvasGroup nativePromptGroup,
        Image customImage)
    {
        _runtime = runtime;
        _nativeLanding = nativeLanding;
        _nativePromptGroup = nativePromptGroup;
        _customImage = customImage;
    }

    /// <summary>Called each frame by the persistent observer, including while the native Landing is disabled.</summary>
    internal void ObserveFrame()
    {
        if (_runtime != null)
        {
            _runtime.OnSessionUpdate(this, _nativeLanding, _nativePromptGroup, _customImage);
        }
    }

    private void OnDestroy()
    {
        StartupLogoRuntime runtime = _runtime;
        _runtime = null;
        if (runtime != null)
        {
            runtime.OnSessionDestroyed(this);
        }
    }
}
