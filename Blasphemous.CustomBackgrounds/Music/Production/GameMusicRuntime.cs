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
    public string AdvertisedRoute { get; set; }
    public MusicEngineMixObservation EngineMix { get; set; }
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
    private readonly DisplayActivityLedger _displayLedger = new DisplayActivityLedger();
    private long _nextDisplayInterval;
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

    internal int DisplayGroupCount => _displayLedger.ActiveGroupCount;

    // Called only by the production display bridge after observing a real game lifecycle boundary.
    // The ledger is pure bookkeeping; the coordinator remains the sole owner/playback authority.
    internal void ApplyDisplayedGroup(string group, string position, IEnumerable<string> backgroundIds)
    {
        if (_disposed)
        {
            return;
        }

        DispatchDisplayDelta(_displayLedger.ApplyGroup(group, position, FilterRegistered(backgroundIds)));
    }

    internal string OpenDisplayedInterval(string position, IEnumerable<string> backgroundIds)
    {
        if (_disposed)
        {
            return null;
        }

        _nextDisplayInterval++;
        string group = position + "#" + _nextDisplayInterval.ToString(System.Globalization.CultureInfo.InvariantCulture);
        DispatchDisplayDelta(_displayLedger.OpenExclusive(group, position, FilterRegistered(backgroundIds)));
        return group;
    }

    internal void CloseDisplayedInterval(string group)
    {
        if (_disposed || string.IsNullOrEmpty(group))
        {
            return;
        }

        DispatchDisplayDelta(_displayLedger.CloseGroup(group));
    }

    internal void RemoveDisplayedPosition(string position)
    {
        if (_disposed || string.IsNullOrEmpty(position))
        {
            return;
        }

        DispatchDisplayDelta(_displayLedger.RemovePosition(position));
    }

    internal void ClearDisplayedActivities()
    {
        if (_disposed)
        {
            return;
        }

        DispatchDisplayDelta(_displayLedger.Reset());
    }

    private List<string> FilterRegistered(IEnumerable<string> backgroundIds)
    {
        List<string> registered = new List<string>();
        if (backgroundIds == null)
        {
            return registered;
        }

        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in backgroundIds)
        {
            if (!string.IsNullOrEmpty(id) && _registrations.ContainsKey(id) && seen.Add(id))
            {
                registered.Add(id);
            }
        }

        return registered;
    }

    private void DispatchDisplayDelta(DisplayActivityDelta delta)
    {
        if (delta == null || delta.IsEmpty)
        {
            return;
        }

        MusicVerificationBridge.PublishDisplayBoundary(delta, _displayLedger.ActiveOrder);

        // A real display owner always supersedes controlled verification fixtures. Additions are
        // delivered first; only actual removals can rely on coordinator promotion.
        DisplayActivityDispatch.Apply(
            delta,
            () => StopAllControlledCore("controlled-stopped-before-real-display"),
            id => _coordinator.SetActive(id, true, "display-bridge"),
            id => _coordinator.SetActive(id, false, "display-bridge"));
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

        if (_displayLedger.ActiveGroupCount > 0)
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

        if (_displayLedger.ActiveGroupCount > 0)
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
            AdvertisedRoute = FmodMusicBackend.Route,
            EngineMix = _backend.ObserveEngineMixReadOnly(),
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
        _displayLedger.Reset();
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
