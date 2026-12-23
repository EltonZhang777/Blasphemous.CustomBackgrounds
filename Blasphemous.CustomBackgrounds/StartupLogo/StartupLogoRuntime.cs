using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Blasphemous.ModdingAPI;
using Gameplay.UI.Others.MenuLogic;
using System;
using System.Collections.Generic;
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
    private readonly Dictionary<string, BlasMod> _declaringMods = new(StringComparer.Ordinal);
    private CustomBackgrounds _owner;
    private Texture2D _ownedTexture;
    private Sprite _ownedSprite;
    private GameObject _customLayer;
    private Image _customImage;
    private StartupLogoSession _session;
    private NativeLandingView _nativeView;
    private bool _preparationReported;
    private StartupLogoStaticPreparation _preparation;
    private StartupLogoMetadata _preparingMetadata;
    private StartupLogoPreparationPump _pump;
    private bool _firstLandingObserved;
    private bool _pendingFirstLanding;
    private Landing _pendingLanding;
    private NativeLandingView _pendingNativeView;
    private string _pendingNativeFailureReason;

    private StartupLogoRuntime()
    {
    }

    internal void Initialize(CustomBackgrounds owner)
    {
        _owner = owner;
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
    /// Starts one-time background preparation as soon as registrations are available. This method only
    /// resolves a path and starts workers; file reads, CRC checks and Unity decoding never happen here.
    /// </summary>
    internal void PrepareSelectedCandidate()
    {
        if (_preparationReported)
        {
            return;
        }

        _preparationReported = true;
        StartupLogoPreparationDecision decision = _coordinator.BeginPreparation();
        if (decision.Action == StartupLogoPreparationAction.PrepareStatic)
        {
            StartStaticPreparation(decision.Metadata);
        }

        PublishDiagnostics();
    }

    internal void HandleLandingStarted(Landing landing)
    {
        try
        {
            if (_firstLandingObserved)
            {
                return;
            }

            _firstLandingObserved = true;
            PrepareSelectedCandidate();

            NativeLandingView nativeView;
            string unsafeReason;
            bool usable = NativeLandingView.TryCapture(landing, out nativeView, out unsafeReason);
            if (_coordinator.IsAwaitingFirstLanding)
            {
                // Start only observes native state and arms the first presentation boundary. The
                // persistent pump checks already completed work without blocking, then decides once
                // in its first Update, which Unity runs before rendering the landing frame.
                _pendingFirstLanding = true;
                _pendingLanding = landing;
                _pendingNativeView = nativeView;
                _pendingNativeFailureReason = unsafeReason;
                EnsurePreparationPump();
                return;
            }

            PresentFirstLanding(nativeView, usable, unsafeReason);
        }
        catch (Exception exception)
        {
            FailClosed(exception);
        }
    }

    private void CompletePendingFirstLanding()
    {
        if (!_pendingFirstLanding)
        {
            return;
        }

        Landing landing = _pendingLanding;
        NativeLandingView nativeView = _pendingNativeView;
        string unsafeReason = _pendingNativeFailureReason;
        ClearPendingFirstLanding();
        bool usable = nativeView != null
            && landing != null
            && landing.isActiveAndEnabled
            && nativeView.PromptGroup != null;
        if (!usable && string.IsNullOrEmpty(unsafeReason))
        {
            unsafeReason = "the native Landing was no longer active at the first Update presentation boundary";
        }

        try
        {
            PresentFirstLanding(nativeView, usable, unsafeReason);
        }
        catch (Exception exception)
        {
            FailClosed(exception);
        }
    }

    private void PresentFirstLanding(NativeLandingView nativeView, bool usable, string unsafeReason)
    {
        // On the deferred path this observes the actual CanvasGroup alpha at the first Update boundary,
        // independently of whether Landing.Update has already run in this frame.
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

    private void ClearPendingFirstLanding()
    {
        _pendingFirstLanding = false;
        _pendingLanding = null;
        _pendingNativeView = null;
        _pendingNativeFailureReason = null;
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

        if (nativeLanding == null || !nativeLanding.isActiveAndEnabled || nativeGroup == null || image == null)
        {
            ReleaseSession(session, false);
            return;
        }

        StartupLogoOpacityDecision decision = _coordinator.UpdateOpacity(nativeGroup.alpha);
        if (!decision.ShouldApply)
        {
            return;
        }

        Color color = image.color;
        color.a = decision.Opacity;
        image.color = color;
    }

    internal void OnSessionDestroyed(StartupLogoSession session)
    {
        ReleaseSession(session, true);
    }

    /// <summary>Releases custom ownership when the plugin is disposed; never touches plugin-shared native state.</summary>
    internal void Dispose()
    {
        try
        {
            if (_session != null)
            {
                ReleaseSession(_session, false);
            }
            else
            {
                ClearPendingFirstLanding();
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

    private void StartStaticPreparation(StartupLogoMetadata metadata)
    {
        string failureReason = null;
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
                    EnsurePreparationPump();
                    StartupLogoStaticPreparation preparation = new(fullPath);
                    _preparingMetadata = metadata;
                    _preparation = preparation;
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            failureReason = "the selected static image could not start background preparation: " + Describe(exception);
        }

        CancelPreparation();
        _coordinator.ReportPreparationFailed(
            failureReason ?? "the selected static image could not start background preparation");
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
    /// Persistent main-thread frame pump for native lifetime/opacity observation and preparation completion.
    /// On the first Update after Landing.Start it accepts only already completed work, then makes the
    /// once-only first-presentation decision before Unity renders that frame.
    /// </summary>
    internal void PumpFrame()
    {
        StartupLogoSession session = _session;
        if (session != null)
        {
            session.ObserveFrame();
        }

        PumpPreparation();
        CompletePendingFirstLanding();
    }

    /// <summary>
    /// Main-thread pump. Only a completed background validation is considered, and only while the pure
    /// coordinator still reports Preparing. A final native fallback or teardown cancels the attempt; late
    /// worker results are then ignored without decoding, becoming ready or replacing the native page.
    /// </summary>
    internal void PumpPreparation()
    {
        StartupLogoStaticPreparation pending = _preparation;
        if (pending == null)
        {
            return;
        }

        try
        {
            if (!_coordinator.IsPreparing)
            {
                CancelPreparation();
                return;
            }

            StartupLogoStaticLoadResult result;
            if (!pending.TryTake(out result))
            {
                return;
            }

            StartupLogoMetadata metadata = _preparingMetadata;
            _preparation = null;
            _preparingMetadata = null;
            if (!_coordinator.IsPreparing)
            {
                return;
            }

            if (!result.Succeeded)
            {
                _coordinator.ReportPreparationFailed(result.FailureReason);
            }
            else
            {
                string failureReason;
                if (metadata == null)
                {
                    failureReason = "the prepared candidate metadata was unavailable";
                }
                else if (!DecodeStatic(metadata, result.Bytes, result.Header, out failureReason))
                {
                    _coordinator.ReportPreparationFailed(failureReason);
                }
                else if (!_coordinator.ReportPreparationSucceeded())
                {
                    ReleaseMedia();
                    PublishDiagnostics();
                    return;
                }
            }
        }
        catch (Exception exception)
        {
            CancelPreparation();
            _coordinator.ReportPreparationFailed("the selected static image could not be prepared: " + Describe(exception));
            ReleaseMedia();
        }

        PublishDiagnostics();
    }

    private void CancelPreparation()
    {
        StartupLogoStaticPreparation pending = _preparation;
        _preparation = null;
        _preparingMetadata = null;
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

    private bool DecodeStatic(
        StartupLogoMetadata metadata,
        byte[] bytes,
        PngHeader expected,
        out string failureReason)
    {
        failureReason = null;
        Texture2D texture = null;
        Sprite sprite = null;
        try
        {
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            texture.name = "StartupLogo_" + metadata.Name + "_Texture";
            if (!ImageConversion.LoadImage(texture, bytes, false))
            {
                failureReason = "Unity's PNG decoder did not accept the complete selected image";
            }
            else if (texture.width != expected.Width || texture.height != expected.Height)
            {
                failureReason = "Unity decoded dimensions that do not match the validated PNG header";
            }
            else
            {
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.filterMode = FilterMode.Point;
                StartupLogoSpriteImport import = metadata.SpriteImportInfo;
                sprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, (float)texture.width, (float)texture.height),
                    new Vector2(import.PivotX, import.PivotY),
                    (float)import.PixelsPerUnit,
                    0u,
                    SpriteMeshType.FullRect,
                    Vector4.zero);
                sprite.name = "StartupLogo_" + metadata.Name + "_Sprite";
                _ownedTexture = texture;
                _ownedSprite = sprite;
                return true;
            }
        }
        catch (Exception exception)
        {
            failureReason = "Unity could not prepare the selected static image: " + Describe(exception);
        }

        if (sprite != null)
        {
            UnityEngine.Object.Destroy(sprite);
        }

        if (texture != null)
        {
            UnityEngine.Object.Destroy(texture);
        }

        return false;
    }

    private void Activate(NativeLandingView nativeView, StartupLogoPresentationDecision decision)
    {
        if (_ownedSprite == null || _ownedTexture == null)
        {
            throw new InvalidOperationException("the ready static sprite was unavailable");
        }

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(
            decision.Metadata.FitType,
            (float)_ownedTexture.width,
            (float)_ownedTexture.height);
        Transform layerParent = nativeView.MainImage.transform.parent;
        GameObject layer = new("StartupLogo_CustomLayer", typeof(RectTransform));
        _customLayer = layer;
        RectTransform rect = layer.GetComponent<RectTransform>();
        rect.SetParent(layerParent, false);
        rect.SetSiblingIndex(nativeView.MainImage.transform.GetSiblingIndex() + 1);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;
        rect.sizeDelta = new Vector2(layout.Width, layout.Height);
        Image image = layer.AddComponent<Image>();
        _customImage = image;
        image.sprite = _ownedSprite;
        image.type = Image.Type.Simple;
        image.preserveAspect = layout.PreserveAspect;
        image.raycastTarget = false;
        image.maskable = false;
        image.color = new Color(1f, 1f, 1f, decision.Opacity);
        StartupLogoSession session = layer.AddComponent<StartupLogoSession>();
        _session = session;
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
        _nativeView = null;
    }

    private void ReleaseSession(StartupLogoSession session, bool layerAlreadyDestroying)
    {
        if (!ReferenceEquals(_session, session))
        {
            return;
        }

        ClearPendingFirstLanding();
        try
        {
            StartupLogoCleanupDecision decision = _coordinator.NotifyNativeLandingUnloading();
            if (decision.ShouldRestoreNativeImages && _nativeView != null)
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
        Sprite sprite = _ownedSprite;
        Texture2D texture = _ownedTexture;
        _ownedSprite = null;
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

        try
        {
            if (sprite != null)
            {
                UnityEngine.Object.Destroy(sprite);
            }

            if (texture != null)
            {
                UnityEngine.Object.Destroy(texture);
            }
        }
        catch (Exception exception)
        {
            _coordinator.ReportCleanupFailure(Describe(exception));
        }
    }

    private void FailClosed(Exception exception)
    {
        ClearPendingFirstLanding();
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

    private static string Describe(Exception exception)
    {
        return exception == null ? "unknown failure" : exception.GetType().Name + ": " + exception.Message;
    }
}
