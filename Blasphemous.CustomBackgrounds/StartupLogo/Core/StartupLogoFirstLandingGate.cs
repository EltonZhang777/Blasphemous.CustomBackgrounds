namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Timing decision for the one main-thread admission during the first native Landing.Start.</summary>
internal enum StartupLogoFirstLandingAction
{
    /// <summary>This is not the first Landing.Start; neither prefix nor postfix may admit or present anything.</summary>
    NotFirstStart,

    /// <summary>The first Start began before mod initialization. Its original body can still initialize the runtime.</summary>
    WaitForInitialization,

    /// <summary>The one admission opportunity is due now on the main thread.</summary>
    AdmitNow,
}

/// <summary>
/// Orders the single admission window against ModdingAPI initialization. In the shipped 3.0.1 host,
/// Landing.Start's original body calls Core.PreInit; the Core.PreInit Harmony postfix then initializes mods
/// and registers their services. The runtime can therefore become initialized between our Start prefix and
/// postfix. A prefix that precedes that initialization defers admission without closing it; the postfix of
/// that same first Start admits the now-completed preparation. Later Starts never reopen or repeat admission.
/// This type has no Unity, filesystem, clock or thread dependency.
/// </summary>
internal sealed class StartupLogoFirstLandingGate
{
    private bool _runtimeInitialized;
    private bool _firstStartObserved;
    private bool _originalBodyInProgress;
    private bool _admissionDispatched;

    /// <summary>Records our own ModdingAPI OnInitialize entry, not the late OnAllInitialized callback.</summary>
    internal void ObserveRuntimeInitialized()
    {
        _runtimeInitialized = true;
    }

    /// <summary>Decides from the Landing.Start prefix whether admission can run now or must await initialization.</summary>
    internal StartupLogoFirstLandingAction BeginFirstStart()
    {
        if (_firstStartObserved)
        {
            // A later Start also closes any unfinished body window: no delayed postfix can revive it.
            _originalBodyInProgress = false;
            _admissionDispatched = true;
            return StartupLogoFirstLandingAction.NotFirstStart;
        }

        _firstStartObserved = true;
        _originalBodyInProgress = true;
        if (!_runtimeInitialized)
        {
            return StartupLogoFirstLandingAction.WaitForInitialization;
        }

        _admissionDispatched = true;
        return StartupLogoFirstLandingAction.AdmitNow;
    }

    /// <summary>
    /// Completes the first Start's deferred admission decision. Returns false for every later or already
    /// abandoned Start. The first postfix must still evaluate presentation; it decodes only when admission
    /// was not already dispatched at the prefix.
    /// </summary>
    internal bool TryFinishFirstStart(out bool admitAfterNativeBody)
    {
        admitAfterNativeBody = false;
        if (!_originalBodyInProgress)
        {
            return false;
        }

        _originalBodyInProgress = false;
        if (!_admissionDispatched)
        {
            _admissionDispatched = true;
            admitAfterNativeBody = true;
        }

        return true;
    }

    /// <summary>Permanently abandons the window after a caught adapter failure in either Start callback.</summary>
    internal void AbandonFirstStart()
    {
        _originalBodyInProgress = false;
        _admissionDispatched = true;
    }
}
