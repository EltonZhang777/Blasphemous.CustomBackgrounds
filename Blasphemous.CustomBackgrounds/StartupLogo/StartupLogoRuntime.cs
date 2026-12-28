using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Blasphemous.ModdingAPI;
using Gameplay.UI.Others.MenuLogic;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Unity and ModdingAPI adapter for the startup logo page. Policy lives exclusively in the pure coordinator.
/// </summary>
internal sealed class StartupLogoRuntime
{
    internal static readonly StartupLogoRuntime Instance = new();

    private readonly StartupLogoCoordinator _coordinator = new();
    private readonly StartupLogoMainThreadAdmission _mainThreadAdmission = new();
    private readonly StartupLogoFirstLandingGate _landingStartGate = new();
    private readonly List<string> _pendingTraces = new();
    private readonly Dictionary<string, BlasMod> _declaringMods = new(StringComparer.Ordinal);
    private CustomBackgrounds _owner;
    private Texture2D _ownedTexture;
    private readonly List<Sprite> _ownedSprites = new();
    private GameObject _customLayer;
    private Image _customImage;
    private StartupLogoSession _session;
    private NativeLandingView _nativeView;
    private bool _preparationReported;
    private StartupLogoMediaPreparation _preparation;
    private StartupLogoMetadata _preparingMetadata;
    private StartupLogoPreparationAction _preparationAction;
    private StartupLogoPreparationPump _pump;
    private bool _skipInitialAnimationAdvance;

    private StartupLogoRuntime()
    {
    }

    internal void Initialize(CustomBackgrounds owner)
    {
        _landingStartGate.ObserveRuntimeInitialized();
        _owner = owner;
        foreach (string pendingTrace in _pendingTraces)
        {
            ModLog.Info("[StartupLogo] " + pendingTrace, _owner);
        }

        _pendingTraces.Clear();
        StartupLogoSelection selection;
        try
        {
            Config loaded = owner.ConfigHandler.Load<Config>();
            if (loaded == null)
            {
                owner.config = null;
                selection = StartupLogoSelection.Unavailable("the configuration deserialized to null");
            }
            else
            {
                owner.config = loaded;
                selection = StartupLogoSelection.FromConfiguration(loaded.startupLogo);
            }
        }
        catch (Exception exception)
        {
            // Never replace a present but unreadable/malformed file with a default config on dispose.
            owner.config = null;
            selection = StartupLogoSelection.Unavailable(Describe(exception));
        }

        _coordinator.LoadSelection(selection);
        if (_coordinator.IsSelectedCandidateRegistered)
        {
            // Registrations from earlier mods are already available; begin their selected media work now.
            PrepareSelectedCandidate();
        }

        PublishDiagnostics();
    }

    internal StartupLogoRegistrationResult Register(BlasMod declaringMod, StartupLogoDeclaration declaration)
    {
        string declaringModId = declaringMod == null ? null : declaringMod.Id;
        StartupLogoRegistrationResult result = _coordinator.Register(declaration, declaringModId);
        if (result.Accepted)
        {
            _declaringMods[result.Metadata.Name] = declaringMod;
            if (_coordinator.IsSelectedCandidateRegistered)
            {
                // The selected declaration is known now. Do not wait for post-initialization or Landing.Start.
                PrepareSelectedCandidate();
            }
        }

        PublishDiagnostics();
        return result;
    }

    internal StartupLogoRegistrationResult RejectRegistration(
        string metadataFileName,
        string reason,
        string declaringModId)
    {
        StartupLogoRegistrationResult result =
            _coordinator.ReportRegistrationFailure(metadataFileName, reason, declaringModId);
        PublishDiagnostics();
        return result;
    }

    /// <summary>
    /// Prepares the selected candidate once, as soon as registrations are available. This method resolves
    /// the path and performs the bounded read and pure PNG/Animated validation inline for that candidate.
    /// It never touches Unity textures or sprites; those remain exclusive to the one admitted first-Landing boundary.
    /// </summary>
    internal void PrepareSelectedCandidate()
    {
        if (_preparationReported)
        {
            return;
        }

        _preparationReported = true;
        StartupLogoPreparationDecision decision = _coordinator.BeginPreparation();
        if (decision.Action == StartupLogoPreparationAction.PrepareStatic
            || decision.Action == StartupLogoPreparationAction.PrepareAnimated)
        {
            _preparationAction = decision.Action;
            StartMediaPreparation(decision.Metadata);
        }

        PublishDiagnostics();
    }

    /// <summary>
    /// Harmony prefix for Landing.Start. If the runtime is already initialized, it consumes the prepared
    /// validation result without waiting and performs the one admitted Unity decode and Sprite creation on the
    /// main thread. If the prefix precedes mod initialization, it spends no admission and lets the matching
    /// postfix decide after the original body. Later Starts are ignored, and Update never decodes or changes a fallback.
    /// </summary>
    internal void HandleLandingStarting()
    {
        try
        {
            StartupLogoFirstLandingAction action = _landingStartGate.BeginFirstStart();
            if (action == StartupLogoFirstLandingAction.WaitForInitialization)
            {
                // In ModdingAPI 3.0.1 the original Landing.Start body calls Core.PreInit, whose postfix
                // initializes and registers mods. Do not spend or close the admission window before that.
                Trace("[LandingStartDeferred] The first native Landing.Start began before mod initialization; admission waits for the postfix of this same Start.");
                return;
            }

            if (action != StartupLogoFirstLandingAction.AdmitNow)
            {
                return;
            }

            AdmitCompletedPreparationAtFirstLanding();
            PublishDiagnostics();
        }
        catch (Exception exception)
        {
            _landingStartGate.AbandonFirstStart();
            FailClosed(exception);
        }
    }

    /// <summary>
    /// Harmony postfix for Landing.Start. If the prefix ran before ModdingAPI initialization, the original body
    /// initialized and registered mods synchronously; only that deferred first Start admits the already completed
    /// preparation here, on the same main-thread call and before any Update or render. Otherwise it only captures
    /// and evaluates resources already constructed in the prefix. It never waits for background work or later callbacks.
    /// </summary>
    internal void HandleLandingStarted(Landing landing)
    {
        try
        {
            if (!_landingStartGate.TryFinishFirstStart(out bool admitAfterNativeBody))
            {
                return;
            }

            if (admitAfterNativeBody)
            {
                AdmitCompletedPreparationAtFirstLanding();
                PublishDiagnostics();
            }

            NativeLandingView nativeView;
            string unsafeReason;
            bool usable = NativeLandingView.TryCapture(landing, out nativeView, out unsafeReason);
            PresentFirstLanding(nativeView, usable, unsafeReason);
        }
        catch (Exception exception)
        {
            _landingStartGate.AbandonFirstStart();
            FailClosed(exception);
        }
    }

    /// <summary>
    /// Main-thread media admission during the first Landing.Start, before its first Update or render. The bounded
    /// file read and structural validation already ran inline without Unity objects. Runtime invokes this at the
    /// prefix when already initialized, or at the matching postfix when ModdingAPI initialized inside the original
    /// body. TryTake only hands over that result: no completed validated read means no decode. The one-way admission
    /// is consumed before any Unity work starts, and Ready requires every Static sprite or Animated frame resource.
    /// </summary>
    private void AdmitCompletedPreparationAtFirstLanding()
    {
        if (!_coordinator.IsPreparing)
        {
            _mainThreadAdmission.CloseAdmission();
            return;
        }

        StartupLogoMediaPreparation pending = _preparation;
        StartupLogoMediaLoadResult result = null;
        bool completed = pending != null && pending.TryTake(out result);
        bool validatedReadAvailable = completed && result != null && result.Succeeded;
        StartupLogoMainThreadWork work = _mainThreadAdmission.AdmitForFirstLanding(
            _preparationAction,
            validatedReadAvailable);
        if (work == StartupLogoMainThreadWork.None)
        {
            CancelPreparation();
            if (completed && _coordinator.IsPreparing)
            {
                _coordinator.ReportPreparationFailed(validatedReadAvailable
                    ? "the completed startup logo media did not match the admitted preparation action"
                    : result == null
                        ? "the selected startup logo media completed without a validated result"
                        : result.FailureReason);
            }

            return;
        }

        StartupLogoMetadata metadata = _preparingMetadata;
        _preparation = null;
        _preparingMetadata = null;
        _preparationAction = StartupLogoPreparationAction.None;
        string failureReason = null;
        bool decoded = false;
        if (metadata == null)
        {
            failureReason = "the prepared candidate metadata was unavailable";
        }
        else if (work == StartupLogoMainThreadWork.DecodeAnimated)
        {
            if (metadata.SpriteType != StartupLogoSpriteType.Animated)
            {
                failureReason = "the admitted Animated decode did not match the prepared candidate type";
            }
            else if (result.AnimationPlan == null)
            {
                failureReason = "the prepared Animated spritesheet had no complete frame plan";
            }
            else
            {
                decoded = DecodeAnimated(metadata, result.Bytes, result.Header, result.AnimationPlan, out failureReason);
                if (decoded && !_coordinator.ReportPreparationSucceeded(result.AnimationPlan))
                {
                    failureReason = "the prepared Animated frame plan did not match the selected candidate";
                }
            }
        }
        else if (metadata.SpriteType != StartupLogoSpriteType.Static)
        {
            failureReason = "the admitted Static decode did not match the prepared candidate type";
        }
        else
        {
            decoded = DecodeStatic(metadata, result.Bytes, result.Header, out failureReason);
            if (decoded && !_coordinator.ReportPreparationSucceeded())
            {
                failureReason = "the prepared Static sprite could not be latched as ready";
            }
        }

        if (!decoded || !string.IsNullOrEmpty(failureReason))
        {
            _coordinator.ReportPreparationFailed(failureReason);
            ReleaseMedia();
        }
        else
        {
            Trace("[MainThreadMediaReady] Startup logo '" + metadata.Name + "' was decoded and its complete owned resources were created on the main thread within the first Landing.Start call (" + work + ").");
        }
    }

    private void PresentFirstLanding(NativeLandingView nativeView, bool usable, string unsafeReason)
    {
        // The native body has now run. Ready means every owned Static sprite or Animated frame resource exists
        // before the first Update or render; this observes the actual CanvasGroup alpha for activation.
        StartupLogoNativeObservation observation = new()
        {
            IsUsable = usable,
            UnsafeReason = unsafeReason,
            PressAKeyAlpha = usable && nativeView != null ? nativeView.PromptGroup.alpha : 0f,
        };
        StartupLogoPresentationDecision decision = _coordinator.EvaluateFirstLanding(observation);
        if (!decision.ShouldActivate)
        {
            if (decision.ShouldReleasePreparedMedia)
            {
                ReleaseMedia();
            }

            PublishDiagnostics();
            return;
        }

        _nativeView = nativeView;
        try
        {
            Activate(nativeView, decision);
        }
        catch (Exception exception)
        {
            _coordinator.ReportActivationFailed(Describe(exception));
            RollBackActivation();
        }

        PublishDiagnostics();
    }

    internal void OnSessionUpdate(
        StartupLogoSession session,
        Landing nativeLanding,
        CanvasGroup nativeGroup,
        Image image)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        // A merely disabled Landing remains a valid alpha source through native fade-out. Unity's
        // overloaded null checks release only after actual destruction or a missing target.
        if (nativeLanding == null || nativeGroup == null || image == null)
        {
            ReleaseSession(session, false);
            return;
        }

        // Sustained observation runs from LateUpdate, after Unity's native Animator evaluation has written
        // this frame's CanvasGroup alpha and while the custom Image's color change still precedes rendering.
        StartupLogoOpacityDecision opacity = _coordinator.UpdateOpacity(nativeGroup.alpha);
        if (opacity.ShouldApply)
        {
            Color color = image.color;
            color.a = opacity.Opacity;
            image.color = color;
        }

        // Frame zero is already assigned before Landing.Start returns. Consume the first post-Animator pump
        // observation of this new session without advancing the clock: that observation belongs to the
        // activation frame, which renders frame zero before elapsed-time advancement begins on later frames.
        if (_skipInitialAnimationAdvance)
        {
            _skipInitialAnimationAdvance = false;
            return;
        }

        // Animation time is independent of the native fade. It is advanced every visible frame, including
        // both fades and fully transparent observations, and ends only when the native session is released.
        StartupLogoAnimationFrameDecision animation = _coordinator.UpdateAnimation(Time.unscaledDeltaTime);
        if (!animation.ShouldApply)
        {
            return;
        }

        int frameIndex = animation.FrameIndex;
        if (frameIndex < 0 || frameIndex >= _ownedSprites.Count)
        {
            _coordinator.ReportActivationFailed("the active Animated presentation had no owned sprite for frame " + frameIndex);
            // ReportActivationFailed clears coordinator ownership. This session already hid the native
            // images successfully, so its teardown must still restore them.
            ReleaseSession(session, false, true);
            return;
        }

        image.sprite = _ownedSprites[frameIndex];
    }

    internal void OnSessionDestroyed(StartupLogoSession session)
    {
        ReleaseSession(session, true);
    }

    /// <summary>Releases custom ownership when the plugin is disposed; never touches plugin-shared native state.</summary>
    internal void Dispose()
    {
        _landingStartGate.AbandonFirstStart();
        _mainThreadAdmission.CloseAdmission();
        try
        {
            if (_session != null)
            {
                ReleaseSession(_session, false);
            }
            else
            {
                _coordinator.NotifyNativeLandingUnloading();
                ReleaseMedia();
                _nativeView = null;
            }
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure(Describe(exception));
        }

        CancelPreparation();
        DestroyPreparationPump();
        PublishDiagnostics();
    }

    private void StartMediaPreparation(StartupLogoMetadata metadata)
    {
        string failureReason = null;
        StartupLogoMediaPreparation preparation = null;
        try
        {
            BlasMod declaringMod;
            if (!_declaringMods.TryGetValue(metadata.Name, out declaringMod) || declaringMod == null)
            {
                failureReason = "the declaring mod was no longer available";
            }
            else
            {
                string fullPath;
                if (TryResolveSelectedFile(declaringMod, metadata.FileName, out fullPath, out failureReason))
                {
                    StartupLogoAnimationImport animationImport = metadata.SpriteType == StartupLogoSpriteType.Animated
                        ? metadata.AnimationImportInfo
                        : null;
                    preparation = new StartupLogoMediaPreparation(fullPath, animationImport);
                    EnsurePreparationPump();
                    _preparingMetadata = metadata;
                    _preparation = preparation;
                    preparation = null;
                    Trace("[InlinePreparationComplete] Startup logo '" + metadata.Name + "' was read and structurally validated during mod initialization (" + _preparationAction + "); main-thread decoding is still pending.");
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            failureReason = "the selected startup logo media could not be prepared: " + Describe(exception);
        }

        if (preparation != null)
        {
            preparation.Cancel();
        }

        CancelPreparation();
        _coordinator.ReportPreparationFailed(
            failureReason ?? "the selected startup logo media could not be prepared");
    }

    private void EnsurePreparationPump()
    {
        if (_pump != null)
        {
            return;
        }

        GameObject pumpObject = new("StartupLogo_PreparationPump");
        try
        {
            UnityEngine.Object.DontDestroyOnLoad(pumpObject);
            StartupLogoPreparationPump pump = pumpObject.AddComponent<StartupLogoPreparationPump>();
            pump.Configure(this);
            _pump = pump;
        }
        catch
        {
            UnityEngine.Object.Destroy(pumpObject);
            throw;
        }
    }

    private static bool TryResolveSelectedFile(
        BlasMod declaringMod,
        string fileName,
        out string fullPath,
        out string failureReason)
    {
        fullPath = null;
        failureReason = null;
        string dataRoot = Path.GetFullPath(Path.Combine(
            Path.Combine(Path.Combine(declaringMod.FileHandler.ModdingFolder, "data"), declaringMod.Name),
            string.Empty));
        string rootPrefix = dataRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        string resolvedPath = Path.GetFullPath(Path.Combine(dataRoot, fileName));
        if (!resolvedPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = "the selected fileName resolves outside the declaring mod's data folder";
            return false;
        }

        fullPath = resolvedPath;
        return true;
    }

    /// <summary>
    /// Persistent main-thread observation pump for an already activated presentation. Its LateUpdate runs
    /// after native Animator evaluation and before rendering. It follows the real post-Animator native alpha
    /// and advances existing Animated frames. It never waits for preparation, consumes prepared results,
    /// decodes PNGs, or creates sprites; those decisions ended within the first Landing.Start, before the
    /// first Update or render.
    /// </summary>
    internal void PumpFrame()
    {
        StartupLogoSession session = _session;
        if (session != null)
        {
            session.ObserveFrame();
        }
    }

    private void CancelPreparation()
    {
        _mainThreadAdmission.CloseAdmission();
        StartupLogoMediaPreparation pending = _preparation;
        _preparation = null;
        _preparingMetadata = null;
        _preparationAction = StartupLogoPreparationAction.None;
        if (pending != null)
        {
            pending.Cancel();
        }
    }

    private void DestroyPreparationPump()
    {
        StartupLogoPreparationPump pump = _pump;
        _pump = null;
        if (pump == null)
        {
            return;
        }

        try
        {
            pump.Configure(null);
            UnityEngine.Object.Destroy(pump.gameObject);
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure(Describe(exception));
        }
    }

    private bool TryDecodeTexture(
        StartupLogoMetadata metadata,
        byte[] bytes,
        PngHeader expected,
        out Texture2D texture,
        out string failureReason)
    {
        texture = null;
        failureReason = null;
        Texture2D candidate = null;
        try
        {
            candidate = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            candidate.name = "StartupLogo_" + metadata.Name + "_Texture";
            if (!ImageConversion.LoadImage(candidate, bytes, false))
            {
                failureReason = "Unity's PNG decoder did not accept the complete selected image";
            }
            else if (candidate.width != expected.Width || candidate.height != expected.Height)
            {
                failureReason = "Unity decoded dimensions that do not match the validated PNG header";
            }
            else
            {
                candidate.wrapMode = TextureWrapMode.Clamp;
                candidate.filterMode = FilterMode.Point;
                texture = candidate;
                candidate = null;
                return true;
            }
        }
        catch (Exception exception)
        {
            failureReason = "Unity's PNG decoder could not prepare the selected image: " + Describe(exception);
        }

        if (candidate != null)
        {
            DestroyFailedPreparationTexture(candidate);
        }

        return false;
    }

    private bool DecodeStatic(
        StartupLogoMetadata metadata,
        byte[] bytes,
        PngHeader expected,
        out string failureReason)
    {
        failureReason = null;
        if (!TryDecodeTexture(metadata, bytes, expected, out Texture2D texture, out failureReason))
        {
            return false;
        }

        Sprite sprite = null;
        try
        {
            StartupLogoSpriteImport import = metadata.SpriteImportInfo;
            if (import == null)
            {
                failureReason = "the validated Static sprite import settings were unavailable";
            }
            else
            {
                sprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, (float)texture.width, (float)texture.height),
                    new Vector2(import.PivotX, import.PivotY),
                    (float)import.PixelsPerUnit,
                    0u,
                    SpriteMeshType.FullRect,
                    Vector4.zero);
                if (sprite == null)
                {
                    failureReason = "Unity did not create a usable Sprite for the complete selected image";
                }
                else
                {
                    sprite.name = "StartupLogo_" + metadata.Name + "_Sprite";
                    _ownedSprites.Add(sprite);
                    _ownedTexture = texture;
                    return true;
                }
            }
        }
        catch (Exception exception)
        {
            failureReason = "Unity could not prepare the selected static image: " + Describe(exception);
        }

        if (sprite != null)
        {
            DestroyFailedPreparationSprite(sprite);
        }

        DestroyFailedPreparationTexture(texture);
        return false;
    }

    private bool DecodeAnimated(
        StartupLogoMetadata metadata,
        byte[] bytes,
        PngHeader expected,
        StartupLogoAnimationPlan plan,
        out string failureReason)
    {
        failureReason = null;
        if (!TryDecodeTexture(metadata, bytes, expected, out Texture2D texture, out failureReason))
        {
            return false;
        }

        List<Sprite> created = new();
        StartupLogoAnimationPreparation preparation = new(plan);
        try
        {
            for (int frameIndex = 0; frameIndex < plan.FrameCount; frameIndex++)
            {
                StartupLogoAnimationFrameRect frame = plan.GetFrameRect(frameIndex);
                Sprite sprite = Sprite.Create(
                    texture,
                    new Rect((float)frame.X, (float)frame.Y, (float)frame.Width, (float)frame.Height),
                    new Vector2(0.5f, 0f),
                    100f,
                    0u,
                    SpriteMeshType.FullRect,
                    Vector4.zero);
                if (sprite == null)
                {
                    failureReason = $"Animated frame {frameIndex} could not be created as a usable Unity Sprite";
                    break;
                }

                created.Add(sprite);
                string acceptReason = null;
                if (sprite.texture != texture
                    || !preparation.TryAcceptFrame(frameIndex, out acceptReason))
                {
                    failureReason = string.IsNullOrEmpty(acceptReason)
                        ? $"Animated frame {frameIndex} did not reference the owned decoded texture"
                        : $"Animated frame {frameIndex} was not accepted: {acceptReason}";
                    break;
                }

                sprite.name = "StartupLogo_" + metadata.Name + "_Frame_" + frameIndex.ToString("D4", CultureInfo.InvariantCulture);
            }
        }
        catch (Exception exception)
        {
            failureReason = $"Unity could not create all Animated frames after {preparation.PreparedFrameCount} of {plan.FrameCount} were accepted: {Describe(exception)}";
        }

        if (failureReason == null && !preparation.IsReady)
        {
            failureReason = $"only {preparation.PreparedFrameCount} of {plan.FrameCount} Animated frames were accepted";
        }

        if (failureReason != null)
        {
            string detail = $"only {preparation.PreparedFrameCount} of {plan.FrameCount} frames could be prepared; {failureReason}";
            foreach (Sprite createdSprite in created)
            {
                DestroyFailedPreparationSprite(createdSprite);
            }

            DestroyFailedPreparationTexture(texture);
            failureReason = detail;
            return false;
        }

        _ownedSprites.AddRange(created);
        _ownedTexture = texture;
        return true;
    }

    private void DestroyFailedPreparationSprite(Sprite sprite)
    {
        try
        {
            UnityEngine.Object.Destroy(sprite);
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure("a frame Sprite from failed preparation could not be released: " + Describe(exception));
        }
    }

    private void DestroyFailedPreparationTexture(Texture2D texture)
    {
        try
        {
            UnityEngine.Object.Destroy(texture);
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure("a Texture2D from failed preparation could not be released: " + Describe(exception));
        }
    }

    private void Activate(NativeLandingView nativeView, StartupLogoPresentationDecision decision)
    {
        if (_ownedTexture == null || _ownedSprites.Count == 0)
        {
            throw new InvalidOperationException("the ready startup logo sprite or frame set was unavailable");
        }

        Sprite firstSprite = _ownedSprites[0];
        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(
            decision.Metadata.FitType,
            firstSprite.rect.width,
            firstSprite.rect.height);
        Transform layerParent = nativeView.LayerParent;
        GameObject layer = new("StartupLogo_CustomLayer", typeof(RectTransform));
        _customLayer = layer;
        RectTransform rect = layer.GetComponent<RectTransform>();
        rect.SetParent(layerParent, false);
        rect.SetSiblingIndex(nativeView.LayerSiblingIndex);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;
        rect.sizeDelta = new Vector2(layout.Width, layout.Height);
        Image image = layer.AddComponent<Image>();
        _customImage = image;
        image.sprite = firstSprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = layout.PreserveAspect;
        image.raycastTarget = false;
        image.maskable = false;
        image.color = new Color(1f, 1f, 1f, decision.Opacity);
        StartupLogoSession session = layer.AddComponent<StartupLogoSession>();
        _session = session;
        _skipInitialAnimationAdvance = true;
        session.Configure(this, nativeView.NativeLanding, nativeView.PromptGroup, image);
        nativeView.HidePromptGraphics();
    }

    private void RollBackActivation()
    {
        if (_nativeView != null)
        {
            try
            {
                _nativeView.RestorePromptGraphics();
            }
            catch (Exception exception)
            {
                _coordinator.ReportCleanupFailure(Describe(exception));
            }
        }

        DestroyCustomLayer();
        ReleaseMedia();
        _session = null;
        _skipInitialAnimationAdvance = false;
        _nativeView = null;
    }

    private void ReleaseSession(StartupLogoSession session, bool layerAlreadyDestroying, bool restoreActivatedNativeImages = false)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        try
        {
            StartupLogoCleanupDecision decision = _coordinator.NotifyNativeLandingUnloading();
            if ((decision.ShouldRestoreNativeImages || restoreActivatedNativeImages) && _nativeView != null)
            {
                try
                {
                    _nativeView.RestorePromptGraphics();
                }
                catch (Exception exception)
                {
                    // Keep releasing owned resources even when a native object is already being torn down.
                    _coordinator.ReportCleanupFailure(Describe(exception));
                }
            }

            if (!layerAlreadyDestroying)
            {
                DestroyCustomLayer();
            }
            else
            {
                _customLayer = null;
            }

            ReleaseMedia();
            _session = null;
            _skipInitialAnimationAdvance = false;
            _nativeView = null;
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure(Describe(exception));
        }

        PublishDiagnostics();
    }

    private void DestroyCustomLayer()
    {
        GameObject layer = _customLayer;
        _customLayer = null;
        _customImage = null;
        if (layer != null)
        {
            try
            {
                Image image = layer.GetComponent<Image>();
                if (image != null)
                {
                    image.sprite = null;
                }

                UnityEngine.Object.Destroy(layer);
            }
            catch (Exception exception)
            {
                _coordinator.ReportCleanupFailure(Describe(exception));
            }
        }
    }

    private void ReleaseMedia()
    {
        CancelPreparation();
        Sprite[] sprites = _ownedSprites.ToArray();
        _ownedSprites.Clear();
        Texture2D texture = _ownedTexture;
        _ownedTexture = null;
        Image image = _customImage;
        _customImage = null;
        if (image != null)
        {
            try
            {
                image.sprite = null;
            }
            catch (Exception exception)
            {
                _coordinator.ReportCleanupFailure(Describe(exception));
            }
        }

        foreach (Sprite sprite in sprites)
        {
            if (sprite == null)
            {
                continue;
            }

            try
            {
                UnityEngine.Object.Destroy(sprite);
            }
            catch (Exception exception)
            {
                _coordinator.ReportCleanupFailure("an owned startup logo Sprite could not be released: " + Describe(exception));
            }
        }

        if (texture != null)
        {
            try
            {
                UnityEngine.Object.Destroy(texture);
            }
            catch (Exception exception)
            {
                _coordinator.ReportCleanupFailure("an owned startup logo Texture2D could not be released: " + Describe(exception));
            }
        }
    }

    private void FailClosed(Exception exception)
    {
        _mainThreadAdmission.CloseAdmission();
        CancelPreparation();
        _coordinator.ReportPreparationFailed(Describe(exception));
        StartupLogoNativeObservation observation = new()
        {
            IsUsable = false,
            UnsafeReason = "the startup logo adapter failed before presentation: " + Describe(exception),
        };
        _coordinator.EvaluateFirstLanding(observation);
        ReleaseMedia();
        PublishDiagnostics();
    }

    private void PublishDiagnostics()
    {
        IList<StartupLogoDiagnostic> diagnostics = _coordinator.DrainDiagnostics();
        if (_owner == null)
        {
            // Registration can precede this mod's initialization. Preserve diagnostics until an owner is attached.
            if (diagnostics.Count > 0)
            {
                DeferredDiagnostics.AddRange(diagnostics);
            }

            return;
        }

        if (DeferredDiagnostics.Count > 0)
        {
            foreach (StartupLogoDiagnostic earlier in DeferredDiagnostics)
            {
                WriteDiagnostic(earlier);
            }

            DeferredDiagnostics.Clear();
        }

        foreach (StartupLogoDiagnostic diagnostic in diagnostics)
        {
            WriteDiagnostic(diagnostic);
        }
    }

    private readonly List<StartupLogoDiagnostic> DeferredDiagnostics = new();

    private void WriteDiagnostic(StartupLogoDiagnostic diagnostic)
    {
        string line = "[StartupLogo] [" + diagnostic.Code + "] " + diagnostic.Message;
        if (_owner == null)
        {
            DeferredDiagnostics.Add(diagnostic);
        }
        else if (diagnostic.Severity == StartupLogoDiagnosticSeverity.Warning)
        {
            ModLog.Warn(line, _owner);
        }
        else
        {
            ModLog.Error(line, _owner);
        }
    }

    private void Trace(string message)
    {
        if (_owner == null)
        {
            _pendingTraces.Add(message);
            return;
        }

        ModLog.Info("[StartupLogo] " + message, _owner);
    }

    private static string Describe(Exception exception)
    {
        return exception == null ? "unknown failure" : exception.GetType().Name + ": " + exception.Message;
    }
}
