using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Music.Core;
using Blasphemous.ModdingAPI;
using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Music.Production;

internal sealed class ModLogMusicDiagnostics : IMusicLog
{
    public void Report(MusicDiagnostic diagnostic)
    {
        ModLog.Error(
            "Background music [" + diagnostic.BackgroundId + "] " + diagnostic.Stage + " failed"
            + (diagnostic.Induced ? " (explicitly induced verification fault)" : "")
            + ": " + diagnostic.Reason);
    }
}

internal sealed class ForwardingMusicObserver : IMusicObserver
{
    public void Observe(MusicObservation observation)
    {
        MusicVerificationBridge.Publish(observation);
    }
}

internal sealed class MusicProductionDiagnostics
{
    public bool BackendHasActiveHandle { get; set; }
    public bool HandleReleased { get; set; }
    public bool ByteArrayPinned { get; set; }
    public int ControlledFixtureCount { get; set; }
    public bool Disposed { get; set; }
}

// Main-thread production composition. The pure coordinator remains the sole ownership/health authority;
// this class only routes metadata registrations, real display/controlled activation requests and ticks.
internal sealed class GameMusicRuntime : IDisposable
{
    private readonly ThreadedMusicAssetLoader _loader;
    private readonly FmodMusicBackend _backend;
    private readonly MusicCoordinator _coordinator;
    private readonly Dictionary<string, MusicDeclarationRegistration> _registrations =
        new Dictionary<string, MusicDeclarationRegistration>(StringComparer.Ordinal);
    private readonly List<string> _controlled = new List<string>();
    private string _displayedId;
    private bool _disposed;

    internal GameMusicRuntime()
    {
        _loader = new ThreadedMusicAssetLoader();
        _backend = new FmodMusicBackend();
        _coordinator = new MusicCoordinator(
            _loader,
            _backend,
            new MonotonicClock(),
            new ModLogMusicDiagnostics(),
            new ForwardingMusicObserver());
    }

    internal void RegisterBackground(BaseBackground background)
    {
        if (background == null || background.info == null || background.musicRegistration != null)
        {
            return;
        }

        string modId = background.parentModId;
        string id = modId + "/" + background.info.name;
        MusicDeclarationParseResult parsed = background.info.music == null
            ? MusicDeclarationParseResult.Silent()
            : background.info.music.Parsed;
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(
            id,
            modId,
            background.musicDataDirectory,
            parsed);
        background.musicRegistration = registration;
        _registrations[id] = registration;
        _coordinator.Register(registration);
    }

    internal void Tick()
    {
        if (_disposed)
        {
            return;
        }

        _coordinator.Tick();
    }

    // Called only from the observed main-menu state/selection bridge. Selection alone is not display activity.
    internal void SetDisplayed(string backgroundId)
    {
        if (_disposed)
        {
            return;
        }

        if (string.Equals(_displayedId, backgroundId, StringComparison.Ordinal))
        {
            return;
        }

        if (backgroundId != null && _registrations.ContainsKey(backgroundId))
        {
            // A real display owner always supersedes synthetic verification fixtures.
            StopAllControlledCore("controlled-stopped-before-real-display");
            string previous = _displayedId;
            _displayedId = backgroundId;
            if (previous != null)
            {
                _coordinator.SetActive(previous, false, "display-bridge");
            }

            _coordinator.SetActive(backgroundId, true, "display-bridge");
            return;
        }

        string leaving = _displayedId;
        _displayedId = null;
        if (leaving != null)
        {
            _coordinator.SetActive(leaving, false, "display-bridge");
        }
    }

    internal bool TryControlledStart(string backgroundId, out string error)
    {
        error = null;
        if (_disposed)
        {
            error = "the production music runtime is shut down.";
            return false;
        }

        MusicDeclarationRegistration registration;
        if (backgroundId == null || !_registrations.TryGetValue(backgroundId, out registration))
        {
            error = "the fixture has no registered music identity.";
            return false;
        }

        if (registration.State != MusicDeclarationState.Valid)
        {
            error = "the fixture music declaration is " + registration.State.ToString().ToLowerInvariant()
                + (string.IsNullOrEmpty(registration.Error) ? "." : ": " + registration.Error);
            return false;
        }

        if (_displayedId != null)
        {
            error = "real display activity currently owns the music slot; controlled fixtures cannot replace it.";
            return false;
        }

        if (_controlled.Contains(backgroundId))
        {
            error = "the fixture is already active as a controlled verification owner.";
            return false;
        }

        _controlled.Add(backgroundId);
        _coordinator.SetActive(backgroundId, true, "controlled-action");
        return true;
    }

    internal bool TryControlledStop(string backgroundId, out string error)
    {
        error = null;
        if (_disposed)
        {
            error = "the production music runtime is shut down.";
            return false;
        }

        if (backgroundId == null)
        {
            return StopAllControlledCore("controlled-action");
        }

        if (!_controlled.Remove(backgroundId))
        {
            error = "the fixture is not an active controlled verification owner.";
            return false;
        }

        _coordinator.SetActive(backgroundId, false, "controlled-action");
        return true;
    }

    internal bool TryControlledReplace(string backgroundId, out string error)
    {
        error = null;
        if (_disposed)
        {
            error = "the production music runtime is shut down.";
            return false;
        }

        MusicDeclarationRegistration registration;
        if (backgroundId == null || !_registrations.TryGetValue(backgroundId, out registration) || registration.State != MusicDeclarationState.Valid)
        {
            error = "the replacement fixture has no valid registered music declaration.";
            return false;
        }

        if (_displayedId != null)
        {
            error = "real display activity currently owns the music slot; controlled fixtures cannot replace it.";
            return false;
        }

        StopAllControlledCore("controlled-action");
        _controlled.Add(backgroundId);
        _coordinator.SetActive(backgroundId, true, "controlled-action");
        return true;
    }

    internal string TryInjectPrematureStop()
    {
        return _disposed ? "the production music runtime is shut down." : _backend.TryInjectPrematureStop();
    }

    internal string TryInjectHealthError()
    {
        return _disposed ? "the production music runtime is shut down." : _backend.TryInjectHealthError();
    }

    internal string ScheduleNextStartFailure(string stage)
    {
        return _disposed ? "the production music runtime is shut down." : _backend.ScheduleNextStartFailure(stage);
    }

    internal MusicCoordinatorSnapshot CoordinatorSnapshot()
    {
        return _coordinator.GetSnapshot();
    }

    internal MusicProductionDiagnostics Diagnostics()
    {
        FmodMusicHandle active = _backend.ActiveHandle;
        return new MusicProductionDiagnostics
        {
            BackendHasActiveHandle = active != null && !active.IsReleased,
            HandleReleased = active != null && active.IsReleased,
            ByteArrayPinned = active != null && active.IsByteArrayPinned,
            ControlledFixtureCount = _controlled.Count,
            Disposed = _disposed,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _controlled.Clear();
        _displayedId = null;
        _coordinator.Shutdown();
    }

    public void Shutdown()
    {
        Dispose();
    }

    private bool StopAllControlledCore(string source)
    {
        if (_controlled.Count == 0)
        {
            return true;
        }

        string[] ids = _controlled.ToArray();
        _controlled.Clear();
        for (int i = ids.Length - 1; i >= 0; i--)
        {
            _coordinator.SetActive(ids[i], false, source);
        }

        return true;
    }
}
