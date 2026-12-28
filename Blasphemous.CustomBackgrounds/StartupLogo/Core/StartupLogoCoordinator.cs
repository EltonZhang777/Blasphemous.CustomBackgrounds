using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>One-time player selection input. Blank includes absent and whitespace-only configuration.</summary>
public sealed class StartupLogoSelection
{
    private StartupLogoSelection(string value, bool unavailable, string failureReason)
    {
        Value = value;
        IsUnavailable = unavailable;
        FailureReason = failureReason;
    }

    /// <summary>Raw selection value.</summary>
    public string Value { get; }

    /// <summary>True when the player configuration could not be read or parsed.</summary>
    public bool IsUnavailable { get; }

    /// <summary>Low-level reason supplied by the adapter for an unavailable configuration.</summary>
    public string FailureReason { get; }

    /// <summary>Converts a configured string; trimming happens only when the coordinator resolves it.</summary>
    public static StartupLogoSelection FromConfiguration(string value) => new(value, false, null);

    /// <summary>Reports an unreadable or malformed configuration without attempting to parse it in the core.</summary>
    public static StartupLogoSelection Unavailable(string reason) => new(null, true, reason);
}

/// <summary>Outcome returned to an authoring adapter when it registers one declaration.</summary>
public sealed class StartupLogoRegistrationResult
{
    internal StartupLogoRegistrationResult(
        bool accepted,
        StartupLogoMetadata metadata,
        string declaringModId,
        IList<StartupLogoDiagnostic> diagnostics)
    {
        Accepted = accepted;
        Metadata = metadata;
        DeclaringModId = declaringModId;
        Diagnostics = diagnostics;
    }

    /// <summary>Whether this declaration is now the canonical owner of its identifier.</summary>
    public bool Accepted { get; }

    /// <summary>Canonical accepted metadata, or null for a rejected declaration.</summary>
    public StartupLogoMetadata Metadata { get; }

    /// <summary>Mod that supplied the declaration.</summary>
    public string DeclaringModId { get; }

    /// <summary>Validation warnings and rejection errors produced by this attempt.</summary>
    public IList<StartupLogoDiagnostic> Diagnostics { get; }
}

/// <summary>The only media work the adapter may begin for the selected accepted candidate.</summary>
public enum StartupLogoPreparationAction
{
    /// <summary>Do no media work: the selection is blank, unresolvable, malformed or was already decided.</summary>
    None,
    /// <summary>Prepare only the selected Static candidate from its declaring mod's data folder.</summary>
    PrepareStatic,
    /// <summary>Prepare only the selected Animated candidate from its declaring mod's data folder.</summary>
    PrepareAnimated,
}

/// <summary>Preparation instruction emitted at most once for the selected candidate.</summary>
public sealed class StartupLogoPreparationDecision
{
    internal StartupLogoPreparationDecision(StartupLogoPreparationAction action, StartupLogoMetadata metadata)
    {
        Action = action;
        Metadata = metadata;
    }

    /// <summary>Which selected PNG preparation may begin, or None when no media work is permitted.</summary>
    public StartupLogoPreparationAction Action { get; }

    /// <summary>The selected candidate when <see cref="Action"/> requests preparation; otherwise null.</summary>
    public StartupLogoMetadata Metadata { get; }
}

/// <summary>Observed native Landing facts supplied at the first presentation boundary.</summary>
public sealed class StartupLogoNativeObservation
{
    /// <summary>Whether every native object needed for the layered page was found and remained usable.</summary>
    public bool IsUsable { get; set; }

    /// <summary>Adapter explanation when <see cref="IsUsable"/> is false.</summary>
    public string UnsafeReason { get; set; }

    /// <summary>Actual alpha of the native PressAKey CanvasGroup at the activation boundary.</summary>
    public float PressAKeyAlpha { get; set; }
}

/// <summary>First-Landing decision. A native decision is final for the process.</summary>
public sealed class StartupLogoPresentationDecision
{
    internal StartupLogoPresentationDecision(
        bool activate,
        StartupLogoMetadata metadata,
        float opacity,
        bool releasePreparedMedia)
    {
        ShouldActivate = activate;
        Metadata = metadata;
        Opacity = opacity;
        ShouldReleasePreparedMedia = releasePreparedMedia;
    }

    /// <summary>True only when a fully ready custom layer must be activated for this first Landing.</summary>
    public bool ShouldActivate { get; }

    /// <summary>Accepted metadata when activating; otherwise null.</summary>
    public StartupLogoMetadata Metadata { get; }

    /// <summary>Initial custom opacity, derived from the native CanvasGroup.</summary>
    public float Opacity { get; }

    /// <summary>Instructs the adapter to release any preallocated media after a final native fallback.</summary>
    public bool ShouldReleasePreparedMedia { get; }
}

/// <summary>Per-frame fade instruction derived solely from a native alpha observation.</summary>
public sealed class StartupLogoOpacityDecision
{
    internal StartupLogoOpacityDecision(bool shouldApply, float opacity)
    {
        ShouldApply = shouldApply;
        Opacity = opacity;
    }

    /// <summary>False before activation, after a native fallback and after cleanup.</summary>
    public bool ShouldApply { get; }

    /// <summary>Opacity to assign to the non-interactive custom image.</summary>
    public float Opacity { get; }
}

/// <summary>Per-frame animation instruction derived solely from elapsed time; never from opacity or native state.</summary>
public sealed class StartupLogoAnimationFrameDecision
{
    internal StartupLogoAnimationFrameDecision(bool shouldApply, int frameIndex)
    {
        ShouldApply = shouldApply;
        FrameIndex = frameIndex;
    }

    /// <summary>False before activation, after a native fallback and after cleanup.</summary>
    public bool ShouldApply { get; }

    /// <summary>Zero-based sprite frame to display, or -1 when playback is not owned by an active presentation.</summary>
    public int FrameIndex { get; }
}

/// <summary>Native Landing teardown instruction. Ownership is released at most once.</summary>
public sealed class StartupLogoCleanupDecision
{
    internal StartupLogoCleanupDecision(bool releaseCustomObjects, bool restoreNativeImages)
    {
        ShouldReleaseCustomObjects = releaseCustomObjects;
        ShouldRestoreNativeImages = restoreNativeImages;
    }

    /// <summary>Whether the adapter should destroy its custom layer, all owned frame sprites and the owned texture.</summary>
    public bool ShouldReleaseCustomObjects { get; }

    /// <summary>Whether the adapter should restore the two native Image enabled states if they survived.</summary>
    public bool ShouldRestoreNativeImages { get; }
}

/// <summary>
/// Process-scoped startup logo policy. It owns registration identity, configuration interpretation, readiness,
/// once-only presentation, fallback, fade mapping, frame timing, cleanup and structured diagnostics. Animation
/// time is supplied by the adapter; nothing here observes alpha, native fades, Unity, files, or logs.
/// </summary>
public sealed class StartupLogoCoordinator
{
    private sealed class CandidateRecord
    {
        internal CandidateRecord(StartupLogoMetadata metadata, string declaringModId)
        {
            Metadata = metadata;
            DeclaringModId = declaringModId;
        }

        internal StartupLogoMetadata Metadata { get; }

        internal string DeclaringModId { get; }
    }

    private enum PreparationState
    {
        NotStarted,
        Preparing,
        Ready,
        Failed,
    }

    private readonly Dictionary<string, CandidateRecord> _candidates = new(StringComparer.Ordinal);
    private readonly List<StartupLogoDiagnostic> _outbox = new();
    private bool _selectionLoaded;
    private StartupLogoSelection _selection;
    private bool _preparationRequested;
    private PreparationState _preparationState = PreparationState.NotStarted;
    private StartupLogoMetadata _selectedMetadata;
    private string _selectedModId;
    private bool _mediaMayExist;
    private StartupLogoAnimationPlan _preparedAnimationPlan;
    private StartupLogoAnimationPlayback _animationPlayback;
    private bool _firstLandingEvaluated;
    private bool _active;
    private bool _cleanupIssued;
    private bool _cleanupFailureReported;

    /// <summary>
    /// True only while preparation is pending and the first Landing decision has not been latched.
    /// Late results, failures after fallback and completions after cleanup observe false. The Unity
    /// adapter may admit a completed preparation result once within the first Landing.Start, before its first
    /// Update or render; this state alone does not permit main-thread decoding.
    /// </summary>
    public bool IsPreparing => _preparationState == PreparationState.Preparing && !_firstLandingEvaluated;

    /// <summary>
    /// True when preparation is pending or a complete presentation is ready but the once-only first
    /// decision has not yet been latched. Failure, fallback, cleanup and that decision all end it. This is a
    /// read-only status; the Unity adapter makes its admission and presentation decisions within the first
    /// Landing.Start and never defers them to later Starts, Update or a timer.
    /// </summary>
    public bool IsAwaitingFirstLanding
    {
        get
        {
            if (_firstLandingEvaluated)
            {
                return false;
            }

            return _preparationState == PreparationState.Preparing
                || _preparationState == PreparationState.Ready;
        }
    }

    /// <summary>
    /// True when the loaded, non-blank selection already names an accepted candidate. The adapter uses
    /// this read-only fact to prepare the selected candidate during registration without waiting for
    /// unrelated mods to register or for the late post-initialization callback.
    /// </summary>
    public bool IsSelectedCandidateRegistered
    {
        get
        {
            if (!_selectionLoaded || _selection == null || _selection.IsUnavailable)
            {
                return false;
            }

            string requestedId = _selection.Value == null ? null : _selection.Value.Trim();
            return !string.IsNullOrEmpty(requestedId) && _candidates.ContainsKey(requestedId);
        }
    }

    /// <summary>Registers a declaration. The first valid declaration for a trimmed identifier owns it permanently.</summary>
    public StartupLogoRegistrationResult Register(StartupLogoDeclaration declaration, string declaringModId)
    {
        StartupLogoMetadataValidationResult validation =
            StartupLogoMetadataValidator.Validate(declaration, declaringModId);
        List<StartupLogoDiagnostic> attemptDiagnostics = new(validation.Diagnostics);
        if (!validation.IsValid)
        {
            Enqueue(validation.Diagnostics);
            return new StartupLogoRegistrationResult(
                false,
                null,
                declaringModId,
                attemptDiagnostics.AsReadOnly());
        }

        StartupLogoMetadata metadata = validation.Metadata;
        if (_candidates.ContainsKey(metadata.Name))
        {
            CandidateRecord owner = _candidates[metadata.Name];
            StartupLogoDiagnostic duplicate = new(
                StartupLogoDiagnosticCode.DuplicateRegistration,
                StartupLogoDiagnosticSeverity.Error,
                $"Startup logo registration '{metadata.Name}' declared by '{Describe(declaringModId)}' was rejected: this identifier is already owned by '{Describe(owner.DeclaringModId)}'. The first accepted declaration is kept and the duplicate is never substituted.",
                metadata.Name,
                declaringModId);
            attemptDiagnostics.Add(duplicate);
            Enqueue(validation.Diagnostics);
            Enqueue(duplicate);
            return new StartupLogoRegistrationResult(
                false,
                null,
                declaringModId,
                attemptDiagnostics.AsReadOnly());
        }

        _candidates.Add(metadata.Name, new CandidateRecord(metadata, declaringModId));
        Enqueue(validation.Diagnostics);
        return new StartupLogoRegistrationResult(
            true,
            metadata,
            declaringModId,
            attemptDiagnostics.AsReadOnly());
    }

    /// <summary>
    /// Records an adapter-level failure to obtain or parse registration metadata. No identifier is claimed.
    /// </summary>
    public StartupLogoRegistrationResult ReportRegistrationFailure(
        string metadataFileName,
        string reason,
        string declaringModId)
    {
        string file = string.IsNullOrEmpty(metadataFileName) ? "(missing file name)" : metadataFileName;
        string detail = string.IsNullOrEmpty(reason) ? "the metadata could not be read or parsed" : reason;
        StartupLogoDiagnostic diagnostic = new(
            StartupLogoDiagnosticCode.InvalidRegistration,
            StartupLogoDiagnosticSeverity.Error,
            $"Startup logo registration from metadata '{file}' declared by '{Describe(declaringModId)}' was rejected: {detail}. No identifier is claimed.",
            null,
            declaringModId);
        Enqueue(diagnostic);
        List<StartupLogoDiagnostic> diagnostics = new() { diagnostic };
        return new StartupLogoRegistrationResult(false, null, declaringModId, diagnostics.AsReadOnly());
    }

    /// <summary>
    /// Loads the player's selection exactly once during initialization. Later calls are ignored.
    /// </summary>
    public void LoadSelection(StartupLogoSelection selection)
    {
        if (_selectionLoaded)
        {
            return;
        }

        _selectionLoaded = true;
        _selection = selection ?? StartupLogoSelection.FromConfiguration(null);
        if (_selection.IsUnavailable)
        {
            string detail = string.IsNullOrEmpty(_selection.FailureReason)
                ? "the configuration could not be read or parsed"
                : _selection.FailureReason;
            Enqueue(new StartupLogoDiagnostic(
                StartupLogoDiagnosticCode.MalformedConfiguration,
                StartupLogoDiagnosticSeverity.Error,
                $"Startup logo selection could not be loaded ({detail}). The native Landing presentation is kept; other optional startup logo features are disabled for this process.",
                null,
                null));
        }
    }

    /// <summary>
    /// Resolves the selection and permits preparation only for that candidate. Call at most once after mods register.
    /// </summary>
    public StartupLogoPreparationDecision BeginPreparation()
    {
        if (_preparationRequested || _firstLandingEvaluated)
        {
            return new StartupLogoPreparationDecision(StartupLogoPreparationAction.None, null);
        }

        _preparationRequested = true;
        if (!_selectionLoaded || _selection == null || _selection.IsUnavailable)
        {
            return new StartupLogoPreparationDecision(StartupLogoPreparationAction.None, null);
        }

        string raw = _selection.Value;
        string requestedId = raw == null ? null : raw.Trim();
        if (string.IsNullOrEmpty(requestedId))
        {
            return new StartupLogoPreparationDecision(StartupLogoPreparationAction.None, null);
        }

        CandidateRecord selected;
        if (!_candidates.TryGetValue(requestedId, out selected))
        {
            _preparationState = PreparationState.Failed;
            Enqueue(new StartupLogoDiagnostic(
                StartupLogoDiagnosticCode.SelectionUnresolved,
                StartupLogoDiagnosticSeverity.Error,
                $"Startup logo selection '{requestedId}' does not match any accepted startup logo candidate. The native Landing presentation is kept.",
                requestedId,
                null));
            return new StartupLogoPreparationDecision(StartupLogoPreparationAction.None, null);
        }

        _selectedMetadata = selected.Metadata;
        _selectedModId = selected.DeclaringModId;
        _preparationState = PreparationState.Preparing;
        _mediaMayExist = true;
        StartupLogoPreparationAction action = _selectedMetadata.SpriteType == StartupLogoSpriteType.Animated
            ? StartupLogoPreparationAction.PrepareAnimated
            : StartupLogoPreparationAction.PrepareStatic;
        return new StartupLogoPreparationDecision(action, _selectedMetadata);
    }

    /// <summary>
    /// Latches readiness after the adapter completely decoded and validated the selected Static PNG.
    /// Animated candidates require the overload carrying their complete frame plan.
    /// </summary>
    public bool ReportPreparationSucceeded()
    {
        return ReportPreparationSucceeded(null);
    }

    /// <summary>
    /// Latches readiness after the adapter decoded and validated the selected sheet, created every configured
    /// frame as a Unity Sprite, and accepted all frames in <paramref name="animationPlan"/>. A missing or
    /// mismatched Animated plan is refused and leaves preparation pending rather than partially ready.
    /// </summary>
    public bool ReportPreparationSucceeded(StartupLogoAnimationPlan animationPlan)
    {
        if (_preparationState != PreparationState.Preparing || _firstLandingEvaluated)
        {
            return false;
        }

        bool animated = _selectedMetadata != null && _selectedMetadata.SpriteType == StartupLogoSpriteType.Animated;
        if (animated)
        {
            StartupLogoAnimationImport import = _selectedMetadata.AnimationImportInfo;
            if (animationPlan == null
                || import == null
                || animationPlan.FrameWidth != import.Width
                || animationPlan.FrameHeight != import.Height
                || animationPlan.SecondsPerFrame != import.SecondsPerFrame)
            {
                return false;
            }
        }
        else if (animationPlan != null)
        {
            return false;
        }

        _preparationState = PreparationState.Ready;
        _preparedAnimationPlan = animationPlan;
        return true;
    }

    /// <summary>
    /// Permanently fails preparation once with a structured diagnostic. No retry is permitted.
    /// </summary>
    public bool ReportPreparationFailed(string reason)
    {
        if (_preparationState != PreparationState.Preparing)
        {
            return false;
        }

        _preparationState = PreparationState.Failed;
        _mediaMayExist = false;
        ClearAnimationState();
        string detail = string.IsNullOrEmpty(reason) ? "media preparation failed" : reason;
        Enqueue(new StartupLogoDiagnostic(
            StartupLogoDiagnosticCode.PreparationFailed,
            StartupLogoDiagnosticSeverity.Error,
            $"Startup logo '{_selectedMetadata.Name}' declared by '{Describe(_selectedModId)}' could not be prepared ({detail}). The native Landing presentation is kept; preparation is not retried and no placeholder is shown.",
            _selectedMetadata.Name,
            _selectedModId));
        return true;
    }

    /// <summary>
    /// Makes the once-per-process presentation decision from readiness and observed native structure.
    /// </summary>
    public StartupLogoPresentationDecision EvaluateFirstLanding(StartupLogoNativeObservation nativeObservation)
    {
        if (_firstLandingEvaluated)
        {
            return NativeFallback(false);
        }

        if (!_selectionLoaded || _selection == null || _selection.IsUnavailable)
        {
            _firstLandingEvaluated = true;
            return NativeFallback(false);
        }

        string requestedId = _selection.Value == null ? null : _selection.Value.Trim();
        if (string.IsNullOrEmpty(requestedId))
        {
            _firstLandingEvaluated = true;
            return NativeFallback(false);
        }

        if (!_preparationRequested)
        {
            StartupLogoPreparationDecision late = BeginPreparation();
            _firstLandingEvaluated = true;
            if (late.Action != StartupLogoPreparationAction.None)
            {
                _preparationState = PreparationState.Failed;
                Enqueue(new StartupLogoDiagnostic(
                    StartupLogoDiagnosticCode.NotReadyAtFirstLanding,
                    StartupLogoDiagnosticSeverity.Error,
                    $"Startup logo '{_selectedMetadata.Name}' was selected but its media was not prepared before the first native Landing presentation. The complete native page is kept and any late preparation is ignored.",
                    _selectedMetadata.Name,
                    _selectedModId));
                return NativeFallback(true);
            }
        }
        else
        {
            _firstLandingEvaluated = true;
        }

        if (_preparationState == PreparationState.Preparing)
        {
            _preparationState = PreparationState.Failed;
            Enqueue(new StartupLogoDiagnostic(
                StartupLogoDiagnosticCode.NotReadyAtFirstLanding,
                StartupLogoDiagnosticSeverity.Error,
                $"Startup logo '{_selectedMetadata.Name}' was still being prepared when the first native Landing was presented. The complete native page is kept and any late completion is ignored.",
                _selectedMetadata.Name,
                _selectedModId));
            return NativeFallback(_mediaMayExist);
        }

        if (_preparationState != PreparationState.Ready)
        {
            return NativeFallback(false);
        }

        if (nativeObservation == null
            || !nativeObservation.IsUsable
            || float.IsNaN(nativeObservation.PressAKeyAlpha)
            || float.IsInfinity(nativeObservation.PressAKeyAlpha))
        {
            string unsafeReason = nativeObservation == null
                ? "the native observation was missing"
                : !nativeObservation.IsUsable
                    ? (string.IsNullOrEmpty(nativeObservation.UnsafeReason)
                        ? "the native Landing structure was incomplete"
                        : nativeObservation.UnsafeReason)
                    : "the native PressAKey CanvasGroup reported a non-finite alpha";
            _preparationState = PreparationState.Failed;
            Enqueue(new StartupLogoDiagnostic(
                StartupLogoDiagnosticCode.UnstableNativeStructure,
                StartupLogoDiagnosticSeverity.Error,
                $"Startup logo '{_selectedMetadata.Name}' was ready, but the native Landing could not be customized safely ({unsafeReason}). The complete native presentation is kept and no custom objects are created.",
                _selectedMetadata.Name,
                _selectedModId));
            return NativeFallback(true);
        }

        _active = true;
        _mediaMayExist = false;
        if (_selectedMetadata.SpriteType == StartupLogoSpriteType.Animated)
        {
            _animationPlayback = new StartupLogoAnimationPlayback(_preparedAnimationPlan);
        }

        return new StartupLogoPresentationDecision(
            true,
            _selectedMetadata,
            ClampOpacity(nativeObservation.PressAKeyAlpha),
            false);
    }

    /// <summary>
    /// Maps the actual native PressAKey CanvasGroup alpha to the custom image opacity. There is no timer or input state here.
    /// </summary>
    public StartupLogoOpacityDecision UpdateOpacity(float observedNativeAlpha)
    {
        if (!_active)
        {
            return new StartupLogoOpacityDecision(false, 0f);
        }

        return new StartupLogoOpacityDecision(true, ClampOpacity(observedNativeAlpha));
    }

    /// <summary>
    /// Advances the active Animated presentation by an adapter-supplied elapsed duration in seconds.
    /// Only an active presentation with a complete playback clock participates. Alpha, native fade state,
    /// focus, input and wall-clock time are never inputs to this policy; only native teardown or an
    /// activation failure ends playback.
    /// </summary>
    public StartupLogoAnimationFrameDecision UpdateAnimation(float elapsedSeconds)
    {
        if (!_active || _animationPlayback == null)
        {
            return new StartupLogoAnimationFrameDecision(false, -1);
        }

        int frameIndex = _animationPlayback.Advance(elapsedSeconds);
        return frameIndex < 0
            ? new StartupLogoAnimationFrameDecision(false, -1)
            : new StartupLogoAnimationFrameDecision(true, frameIndex);
    }

    /// <summary>
    /// Reports that the adapter could not construct or attach the custom presentation after readiness.
    /// The first-Landing decision remains native and no later retry is allowed.
    /// </summary>
    public bool ReportActivationFailed(string reason)
    {
        if (!_active)
        {
            return false;
        }

        _active = false;
        _mediaMayExist = false;
        ClearAnimationState();
        string detail = string.IsNullOrEmpty(reason) ? "the custom presentation could not be constructed" : reason;
        Enqueue(new StartupLogoDiagnostic(
            StartupLogoDiagnosticCode.ActivationFailed,
            StartupLogoDiagnosticSeverity.Error,
            $"Startup logo '{_selectedMetadata.Name}' declared by '{Describe(_selectedModId)}' could not be activated ({detail}). The adapter rolls back its own objects, restores any touched native Image states and keeps the complete native presentation.",
            _selectedMetadata.Name,
            _selectedModId));
        return true;
    }

    /// <summary>
    /// Releases custom ownership when the native Landing transitions away or unloads. Repeated calls are no-ops.
    /// </summary>
    public StartupLogoCleanupDecision NotifyNativeLandingUnloading()
    {
        if (_cleanupIssued)
        {
            return new StartupLogoCleanupDecision(false, false);
        }

        _cleanupIssued = true;
        bool wasActive = _active;
        bool releaseUnusedPreparedMedia = _mediaMayExist;
        _preparationState = PreparationState.Failed;
        _active = false;
        _mediaMayExist = false;
        ClearAnimationState();
        // Teardown ends this attempt. Nothing prepared for it may be activated by a later Landing.
        _firstLandingEvaluated = true;
        return new StartupLogoCleanupDecision(wasActive || releaseUnusedPreparedMedia, wasActive);
    }

    /// <summary>Records an adapter cleanup problem as a single structured error without throwing from teardown.</summary>
    public void ReportCleanupFailure(string reason)
    {
        if (_cleanupFailureReported)
        {
            return;
        }

        _cleanupFailureReported = true;
        string detail = string.IsNullOrEmpty(reason) ? "an owned object could not be released" : reason;
        Enqueue(new StartupLogoDiagnostic(
            StartupLogoDiagnosticCode.CleanupFailure,
            StartupLogoDiagnosticSeverity.Error,
            $"Startup logo cleanup encountered a problem ({detail}). Native objects are never destroyed by startup logo cleanup.",
            _selectedMetadata == null ? null : _selectedMetadata.Name,
            _selectedModId));
    }

    /// <summary>Returns pending diagnostics in emission order and clears the outbox.</summary>
    public IList<StartupLogoDiagnostic> DrainDiagnostics()
    {
        if (_outbox.Count == 0)
        {
            return new List<StartupLogoDiagnostic>();
        }

        StartupLogoDiagnostic[] pending = _outbox.ToArray();
        _outbox.Clear();
        return pending;
    }

    private StartupLogoPresentationDecision NativeFallback(bool releasePreparedMedia)
    {
        _active = false;
        if (releasePreparedMedia)
        {
            _mediaMayExist = false;
            ClearAnimationState();
        }

        return new StartupLogoPresentationDecision(false, null, 0f, releasePreparedMedia);
    }

    private void ClearAnimationState()
    {
        if (_animationPlayback != null)
        {
            _animationPlayback.Stop();
            _animationPlayback = null;
        }

        _preparedAnimationPlan = null;
    }

    private static float ClampOpacity(float value)
    {
        if (float.IsNaN(value) || value <= 0f)
        {
            return 0f;
        }

        if (float.IsPositiveInfinity(value) || value >= 1f)
        {
            return 1f;
        }

        return value;
    }

    private void Enqueue(IEnumerable<StartupLogoDiagnostic> diagnostics)
    {
        foreach (StartupLogoDiagnostic diagnostic in diagnostics)
        {
            _outbox.Add(diagnostic);
        }
    }

    private void Enqueue(StartupLogoDiagnostic diagnostic)
    {
        _outbox.Add(diagnostic);
    }

    private static string Describe(string modId) => string.IsNullOrEmpty(modId) ? "(unknown)" : modId;
}
