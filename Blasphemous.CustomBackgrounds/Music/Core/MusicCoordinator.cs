using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Music.Core;

internal sealed class MusicCoordinatorSnapshot
{
    public string BackgroundId { get; set; }
    public string State { get; set; }
    public long Generation { get; set; }
    public string Source { get; set; }
    public bool SuppressionRequested { get; set; }
    public bool SuppressionPermitted { get; set; }
    public bool? SuppressionApplied { get; set; }
    public string SuppressionState { get; set; }
    public string SuppressionOperation { get; set; }
    public string SuppressionOutcome { get; set; }
    public string SuppressionDetail { get; set; }
    public double? DurationSeconds { get; set; }
    public double? ElapsedSeconds { get; set; }
    public double? PositionSeconds { get; set; }
    public MusicEngineLevelObservation EngineLevel { get; set; }
    public double? WorkerMilliseconds { get; set; }
    public double? EngineMilliseconds { get; set; }
    public long? ByteLength { get; set; }
    public string Route { get; set; }
    public string Playback { get; set; }
    public bool HasPlaybackHandle { get; set; }
    public bool HasPendingPreparation { get; set; }
    public bool HasPendingStart { get; set; }
    public bool HasRetainedCleanup { get; set; }
    public int RetainedCleanupCount { get; set; }
    public bool Shutdown { get; set; }
    public string[] ActiveBackgroundIds { get; set; }
}

// The single ownership/health state machine. All public entry points are called on the main thread,
// except the two Receive* methods, which are tokened, lock-protected enqueues only.
internal sealed class MusicCoordinator
{
    private sealed class ActiveEntry
    {
        public MusicDeclarationRegistration Registration;
        public string Source;
        public bool Retired;
    }

    private sealed class InboxItem
    {
        public MusicLoadAttemptToken Token;
        public MusicAssetResult Result;
    }

    private sealed class StartInboxItem
    {
        public PendingStartContext Context;
        public MusicPlaybackStartToken Token;
        public MusicStartResult Result;
    }

    private sealed class PendingStartContext
    {
        public ActiveEntry Owner;
        public long Generation;
        public MusicAssetResult AssetResult;
        public double WorkerMilliseconds;
        public MusicPlaybackStartToken Token;
        public IMusicPlaybackStartAttempt Attempt;
    }

    private sealed class RetainedCleanup
    {
        public IMusicPlaybackHandle Handle;
        public string BackgroundId;
        public string Source;
        public long? Generation;
        public bool Induced;
        public bool FailureReported;
        public bool CouldStillBeAudible;
    }

    private readonly IMusicAssetLoader _loader;
    private readonly IMusicPlaybackBackend _backend;
    private readonly IMusicClock _clock;
    private readonly IMusicLog _log;
    private readonly IMusicObserver _observer;
    private readonly MusicSuppressionPolicy _suppression;
    private readonly Dictionary<string, MusicDeclarationRegistration> _registrations = new Dictionary<string, MusicDeclarationRegistration>(StringComparer.Ordinal);
    private readonly List<ActiveEntry> _active = new List<ActiveEntry>();
    private readonly object _inboxGate = new object();
    private readonly Queue<InboxItem> _inbox = new Queue<InboxItem>();
    private readonly object _startInboxGate = new object();
    private readonly Queue<StartInboxItem> _startInbox = new Queue<StartInboxItem>();
    private readonly object _lateCleanupGate = new object();
    private readonly List<RetainedCleanup> _lateCleanup = new List<RetainedCleanup>();
    private readonly List<RetainedCleanup> _retainedCleanup = new List<RetainedCleanup>();

    private ActiveEntry _owner;
    private MusicOwnerState _ownerState = MusicOwnerState.None;
    private long _nextGeneration;
    private long _ownerGeneration;
    private MusicLoadAttemptToken _currentToken;
    private IMusicAssetPreparation _pendingPreparation;
    private IMusicPlaybackHandle _handle;
    private PendingStartContext _pendingStartContext;
    private StartInboxItem _deferredStart;
    private double _actualDurationSeconds;
    private double _startedAtSeconds;
    private double _finishedElapsedSeconds;
    private double _lastObservedPositionSeconds;
    private MusicEngineLevelObservation _lastEngineLevel;
    private double? _lastWorkerMilliseconds;
    private double? _lastEngineMilliseconds;
    private long? _lastByteLength;
    private string _route;
    private bool? _lastGatePermitted;
    private string _lastGateBackgroundId;
    private long? _lastGateGeneration;
    private volatile bool _shutdown;

    public MusicCoordinator(IMusicAssetLoader loader, IMusicPlaybackBackend backend, IMusicClock clock, IMusicLog log = null, IMusicObserver observer = null, IMusicSuppressionAdapter suppressionAdapter = null)
    {
        _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _log = log ?? new NullMusicLog();
        _observer = observer ?? new NullMusicObserver();
        _suppression = new MusicSuppressionPolicy(suppressionAdapter);
    }

    internal void Register(MusicDeclarationRegistration registration)
    {
        if (_shutdown || registration == null || string.IsNullOrEmpty(registration.BackgroundId) || _registrations.ContainsKey(registration.BackgroundId))
        {
            return;
        }

        _registrations.Add(registration.BackgroundId, registration);
        if (registration.State == MusicDeclarationState.Invalid)
        {
            Report(new MusicDiagnostic(registration.BackgroundId, "declaration", registration.Error ?? "invalid music declaration.", false));
        }

        MusicObservation observation = ObservationForEntry(null, registration.BackgroundId, null, "declaration_registered", registration, null);
        observation.State = StateText(registration.State);
        observation.Success = registration.State != MusicDeclarationState.Invalid;
        observation.Reason = registration.State == MusicDeclarationState.Invalid ? registration.Error : null;
        observation.Detail = registration.State == MusicDeclarationState.Valid
            ? "metadata only; no file read at registration"
            : null;
        Publish(observation);
    }

    internal void SetActive(string backgroundId, bool active, string source = "display-bridge")
    {
        if (_shutdown || string.IsNullOrEmpty(backgroundId))
        {
            return;
        }

        MusicDeclarationRegistration registration;
        if (!_registrations.TryGetValue(backgroundId, out registration))
        {
            return;
        }

        int index = _active.FindIndex(entry => string.Equals(entry.Registration.BackgroundId, backgroundId, StringComparison.Ordinal));
        if (active)
        {
            if (index >= 0)
            {
                return;
            }

            ActiveEntry added = new ActiveEntry
            {
                Registration = registration,
                Source = string.IsNullOrEmpty(source) ? "display-bridge" : source,
            };
            _active.Add(added);
            if (registration.State != MusicDeclarationState.Valid)
            {
                return;
            }

            DesignateOwner(added);
            return;
        }

        if (index < 0)
        {
            return;
        }

        ActiveEntry leaving = _active[index];
        _active.RemoveAt(index);
        if (!ReferenceEquals(leaving, _owner))
        {
            return;
        }

        ReleaseCurrentOwner("owner-deactivated");
        PromoteNextEligible();
    }

    // Called by the production asset worker. It never mutates ownership state on the worker thread.
    internal void ReceiveLoadResult(MusicLoadAttemptToken token, MusicAssetResult result)
    {
        if (token == null)
        {
            DisposeResult(result);
            return;
        }

        bool disposeNow = false;
        lock (_inboxGate)
        {
            if (_shutdown)
            {
                disposeNow = true;
            }
            else
            {
                _inbox.Enqueue(new InboxItem { Token = token, Result = result });
            }
        }

        if (disposeNow)
        {
            DisposeResult(result);
        }
    }

    // Called on the engine-preparation worker after native resources (and their pin) were created.
    // This is an inbox delivery only; playback has not started and no coordinator state is touched.
    private void ReceiveStartResult(PendingStartContext context, MusicPlaybackStartToken token, MusicStartResult result)
    {
        bool cleanupNow = false;
        lock (_startInboxGate)
        {
            if (_shutdown)
            {
                cleanupNow = true;
            }
            else
            {
                _startInbox.Enqueue(new StartInboxItem { Context = context, Token = token, Result = result });
            }
        }

        if (cleanupNow)
        {
            CleanupRejectedStart(context, result);
        }
    }

    internal void Tick()
    {
        if (_shutdown)
        {
            return;
        }

        ProcessLoadInbox();
        if (_shutdown)
        {
            return;
        }

        // Retry only work that was already retained before this Tick. A cleanup failure
        // encountered while accepting/rejecting a start result is retried on a later Tick.
        RetryRetainedCleanup();
        ProcessStartInbox();
        if (_shutdown)
        {
            return;
        }

        PollOwnerHealth();
    }

    // Pause/focus notifications are intentionally inert in this slice. Game input pause must not stop music.
    internal void NotifyPause(bool paused)
    {
    }

    internal void NotifyFocus(bool focused)
    {
    }

    internal void Shutdown()
    {
        if (_shutdown)
        {
            AdoptLateCleanup();
            RetryRetainedCleanup();
            bool retryClean = _retainedCleanup.Count == 0;
            Publish(new MusicObservation
            {
                Kind = "shutdown",
                State = "stopped",
                Success = retryClean,
                Reason = "already-shutdown-cleanup-retry",
                Detail = retryClean ? null : "one or more handles still retain resources after a failed cleanup; retained for idempotent retry",
            });
            return;
        }

        // Handshake with both worker callback gates. A callback either enqueued before this
        // transition (and is drained below), or observes shutdown and cleans its own rejected
        // result; it can no longer enqueue after the drains.
        lock (_inboxGate)
        {
            _shutdown = true;
        }

        lock (_startInboxGate)
        {
        }

        ActiveEntry oldOwner = _owner;
        long generation = _ownerGeneration;
        string oldSource = oldOwner == null ? null : oldOwner.Source;
        IMusicPlaybackHandle oldHandle = _handle;
        IMusicAssetPreparation pending = _pendingPreparation;
        MusicLoadAttemptToken token = _currentToken;
        PendingStartContext pendingStartContext = _pendingStartContext;
        StartInboxItem deferredStart = _deferredStart;

        _pendingPreparation = null;
        _currentToken = null;
        _pendingStartContext = null;
        _deferredStart = null;
        _handle = null;
        _owner = null;
        _ownerState = MusicOwnerState.None;
        _lastEngineLevel = null;

        // Teardown closes the gate before any native cleanup or recovery work. The old owner and
        // generation identify exactly the suppression request that this teardown must withdraw.
        UpdateGateObservation(oldOwner, generation);

        CancelPreparation(pending, token);
        CancelStartAttempt(pendingStartContext == null ? null : pendingStartContext.Attempt, pendingStartContext == null ? null : pendingStartContext.Token);
        if (oldHandle != null)
        {
            CleanupOwnedHandle(oldHandle, oldOwner.Registration.BackgroundId, oldSource, generation, false);
        }

        // Drain results already delivered to the inboxes before retrying retained resources.
        // Callbacks that race with this shutdown clean on their own and park only a failed retry.
        DrainLoadInboxForDisposal();
        while (_startInbox.Count > 0)
        {
            StartInboxItem item = _startInbox.Dequeue();
            CleanupRejectedStart(item.Context, item.Result);
        }
        if (deferredStart != null)
        {
            HandleStartResult(deferredStart.Context, deferredStart.Token, deferredStart.Result);
        }

        // A handle retained after an earlier partial cleanup (including one from this shutdown's
        // current owner) is retried here; loop is bounded because each failure stays in the list.
        AdoptLateCleanup();
        RetryRetainedCleanup();
        bool clean = _retainedCleanup.Count == 0;

        if (oldOwner != null)
        {
            MusicObservation observation = ObservationForEntry(oldOwner, oldOwner.Registration.BackgroundId, generation, "shutdown", oldOwner.Registration, generation);
            observation.State = "stopped";
            observation.Success = clean;
            observation.Reason = oldHandle == null ? "pending-or-completed" : "active-playback-stop-requested";
            observation.Detail = clean ? null : "one or more handles still retain resources after a failed cleanup; retained for idempotent retry";
            Publish(observation);
        }
        else
        {
            Publish(new MusicObservation { Kind = "shutdown", State = "stopped", Success = clean });
        }

        _active.Clear();
    }

    internal MusicCoordinatorSnapshot GetSnapshot()
    {
        ActiveEntry owner = _owner;
        MusicCoordinatorSnapshot snapshot = new MusicCoordinatorSnapshot
        {
            BackgroundId = owner == null ? null : owner.Registration.BackgroundId,
            State = _ownerState.ToString().ToLowerInvariant(),
            Generation = _ownerGeneration,
            Source = owner == null ? null : owner.Source,
            SuppressionRequested = owner != null && owner.Registration.SuppressVanillaMusic,
            SuppressionPermitted = IsGatePermitted(),
            SuppressionApplied = _suppression.Applied,
            SuppressionState = _suppression.State,
            SuppressionOperation = _suppression.Operation,
            SuppressionOutcome = _suppression.Outcome,
            SuppressionDetail = _suppression.Detail,
            HasPlaybackHandle = _handle != null,
            HasPendingPreparation = _pendingPreparation != null,
            HasPendingStart = _pendingStartContext != null,
            HasRetainedCleanup = _retainedCleanup.Count > 0,
            RetainedCleanupCount = _retainedCleanup.Count,
            Shutdown = _shutdown,
            WorkerMilliseconds = _lastWorkerMilliseconds,
            EngineMilliseconds = _lastEngineMilliseconds,
            ByteLength = _lastByteLength,
            Route = _route,
            Playback = owner == null || owner.Registration.State != MusicDeclarationState.Valid ? null : owner.Registration.Playback.ToString(),
        };

        if (owner != null && owner.Registration.State == MusicDeclarationState.Valid)
        {
            snapshot.DurationSeconds = _ownerState == MusicOwnerState.Playing || _ownerState == MusicOwnerState.Completed ? _actualDurationSeconds : (double?)null;
            if (_ownerState == MusicOwnerState.Playing)
            {
                double elapsed = _clock.NowSeconds - _startedAtSeconds;
                snapshot.ElapsedSeconds = elapsed < 0.0 ? 0.0 : elapsed;
                snapshot.PositionSeconds = _lastObservedPositionSeconds;
            }
            else if (_ownerState == MusicOwnerState.Completed)
            {
                snapshot.ElapsedSeconds = _finishedElapsedSeconds;
                snapshot.PositionSeconds = _lastObservedPositionSeconds;
            }

            snapshot.EngineLevel = _lastEngineLevel;
        }

        string[] ids = new string[_active.Count];
        for (int i = 0; i < _active.Count; i++)
        {
            ids[i] = _active[i].Registration.BackgroundId;
        }

        snapshot.ActiveBackgroundIds = ids;
        return snapshot;
    }

    private void DesignateOwner(ActiveEntry entry)
    {
        if (_shutdown)
        {
            return;
        }

        if (_owner != null)
        {
            ReleaseCurrentOwner("superseded-by-newer-owner");
        }

        // Only an unconfirmed channel stop can overlap a new candidate. Silent retained
        // resources (Sound/pin/asset after channel stop) keep retrying without blocking.
        if (HasPossiblyAudibleRetainedCleanup())
        {
            return;
        }

        long generation = ++_nextGeneration;
        entry.Retired = false;
        _owner = entry;
        _ownerState = MusicOwnerState.Loading;
        _ownerGeneration = generation;
        _actualDurationSeconds = 0.0;
        _startedAtSeconds = 0.0;
        _finishedElapsedSeconds = 0.0;
        _lastObservedPositionSeconds = 0.0;
        _lastEngineLevel = null;
        _route = null;

        MusicLoadAttemptToken token = new MusicLoadAttemptToken(entry.Registration.BackgroundId, generation);
        _currentToken = token;
        _pendingPreparation = null;

        MusicObservation observation = ObservationForEntry(entry, entry.Registration.BackgroundId, generation, "owner_designated", entry.Registration, generation);
        observation.State = "loading";
        observation.Detail = "fresh load from position zero; output remains silent while loading";
        Publish(observation);
        UpdateGateObservation(entry, generation);

        MusicLoadRequest request = new MusicLoadRequest(entry.Registration.BackgroundId, generation, entry.Registration);
        try
        {
            IMusicAssetPreparation preparation = _loader.BeginLoad(request, ReceiveLoadResult);
            if (IsCurrentLoad(entry, generation))
            {
                _pendingPreparation = preparation;
            }
            else if (preparation != null)
            {
                CancelPreparation(preparation, token);
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentLoad(entry, generation))
            {
                HandleLoadFailure(entry, generation, "asset", "asset loader could not start: " + ex.Message, false, null, null);
            }
        }
    }

    private void ReleaseCurrentOwner(string context)
    {
        ActiveEntry oldOwner = _owner;
        long generation = _ownerGeneration;
        IMusicPlaybackHandle oldHandle = _handle;
        IMusicAssetPreparation pending = _pendingPreparation;
        MusicLoadAttemptToken token = _currentToken;
        PendingStartContext pendingStartContext = _pendingStartContext;
        StartInboxItem deferredStart = _deferredStart;
        double elapsed = oldHandle == null ? 0.0 : Math.Max(0.0, _clock.NowSeconds - _startedAtSeconds);

        _pendingPreparation = null;
        _currentToken = null;
        _pendingStartContext = null;
        _deferredStart = null;
        _handle = null;
        _owner = null;
        _ownerState = MusicOwnerState.None;
        _ownerGeneration = 0;
        _lastEngineLevel = null;

        // Owner deactivation/supersession closes the gate immediately. Do not wait for custom
        // cleanup, which may retain native resources, and do not tie the gate to custom audibility.
        UpdateGateObservation(oldOwner, generation);

        CancelPreparation(pending, token);
        CancelStartAttempt(pendingStartContext == null ? null : pendingStartContext.Attempt, pendingStartContext == null ? null : pendingStartContext.Token);
        if (deferredStart != null)
        {
            HandleStartResult(deferredStart.Context, deferredStart.Token, deferredStart.Result);
        }
        if (oldHandle != null)
        {
            MusicCleanupResult cleanup = CleanupOwnedHandle(oldHandle, oldOwner.Registration.BackgroundId, oldOwner.Source, generation, false);
            MusicObservation stopped = ObservationForEntry(oldOwner, oldOwner.Registration.BackgroundId, generation, "playback_stopped", oldOwner.Registration, generation);
            stopped.State = "stopped";
            stopped.Success = cleanup.IsClean;
            stopped.Reason = context;
            stopped.ElapsedSeconds = elapsed;
            stopped.PositionSeconds = _lastObservedPositionSeconds;
            stopped.Detail = cleanup.IsClean ? null : cleanup.Error;
            Publish(stopped);
        }
    }

    private void CancelPreparation(IMusicAssetPreparation pending, MusicLoadAttemptToken token)
    {
        if (pending == null)
        {
            return;
        }

        try
        {
            pending.Cancel();
        }
        catch (Exception ex)
        {
            if (token != null)
            {
                Report(new MusicDiagnostic(token.BackgroundId, "cancel", "asset worker cancellation failed: " + ex.Message, false));
            }
        }
    }

    private void CancelStartAttempt(IMusicPlaybackStartAttempt pending, MusicPlaybackStartToken token)
    {
        if (pending == null)
        {
            return;
        }

        try
        {
            pending.Cancel();
        }
        catch (Exception ex)
        {
            if (token != null)
            {
                Report(new MusicDiagnostic(token.BackgroundId, "cancel", "engine preparation cancellation failed: " + ex.Message, false));
            }
        }
    }

    private bool IsCurrentLoad(ActiveEntry entry, long generation)
    {
        return !_shutdown
            && _owner != null
            && ReferenceEquals(_owner, entry)
            && _ownerState == MusicOwnerState.Loading
            && _currentToken != null
            && _currentToken.Generation == generation;
    }

    private void ProcessLoadInbox()
    {
        while (!_shutdown)
        {
            InboxItem item = null;
            lock (_inboxGate)
            {
                if (_inbox.Count == 0)
                {
                    return;
                }

                item = _inbox.Dequeue();
            }

            HandleLoadResult(item.Token, item.Result);
        }
    }

    private void ProcessStartInbox()
    {
        while (!_shutdown)
        {
            StartInboxItem deferred = _deferredStart;
            if (deferred != null)
            {
                if (!IsCurrentStart(deferred.Context))
                {
                    // Supersession/shutdown takes ownership back through the normal cleanup
                    // path; a paused preparation is never allowed to become audible.
                    _deferredStart = null;
                    HandleStartResult(deferred.Context, deferred.Token, deferred.Result);
                    continue;
                }

                if (!HasPossiblyAudibleRetainedCleanup())
                {
                    _deferredStart = null;
                    HandleStartResult(deferred.Context, deferred.Token, deferred.Result);
                    continue;
                }
            }

            StartInboxItem item = null;
            lock (_startInboxGate)
            {
                if (_startInbox.Count == 0)
                {
                    break;
                }

                item = _startInbox.Dequeue();
            }

            if (IsCurrentStart(item.Context) && HasPossiblyAudibleRetainedCleanup())
            {
                if (_deferredStart == null)
                {
                    // Keep draining the inbox while the audible barrier is active so
                    // stale/cancelled preparations are released immediately. Only the one
                    // still-current completion waits here for a later Tick.
                    _deferredStart = item;
                    continue;
                }

                // A second completion for the current slot violates the once-only callback
                // contract; reject it instead of overwriting the waiting ownership.
                CleanupRejectedStart(item.Context, item.Result);
                Publish(new MusicObservation
                {
                    Kind = "stale_start_discarded",
                    BackgroundId = item.Token == null ? null : item.Token.BackgroundId,
                    Generation = item.Token == null ? (long?)null : item.Token.Generation,
                    Success = item.Result != null && item.Result.IsSuccess,
                    State = "disposed",
                    Stage = "start",
                    Detail = "duplicate prepared native start was never made audible; it was cleaned up while the accepted current completion waited",
                });
                continue;
            }

            HandleStartResult(item.Context, item.Token, item.Result);
        }
    }

    private void DrainLoadInboxForDisposal()
    {
        while (true)
        {
            InboxItem item = null;
            lock (_inboxGate)
            {
                if (_inbox.Count == 0)
                {
                    return;
                }

                item = _inbox.Dequeue();
            }

            DisposeResult(item.Result);
        }
    }

    private void DisposeResult(MusicAssetResult result)
    {
        if (result == null)
        {
            return;
        }

        try
        {
            result.Dispose();
        }
        catch (Exception ex)
        {
            Report(new MusicDiagnostic("unknown", "cleanup", "disposing rejected asset result failed: " + ex.Message, false));
        }
    }

    private void HandleLoadResult(MusicLoadAttemptToken token, MusicAssetResult result)
    {
        if (result == null)
        {
            result = MusicAssetResult.Failure("asset worker returned no result.", 0.0);
        }

        ActiveEntry owner = _owner;
        bool matching = !_shutdown
            && owner != null
            && _ownerState == MusicOwnerState.Loading
            && _currentToken != null
            && token != null
            && token.Generation == _currentToken.Generation
            && string.Equals(token.BackgroundId, _currentToken.BackgroundId, StringComparison.Ordinal)
            && string.Equals(token.BackgroundId, owner.Registration.BackgroundId, StringComparison.Ordinal);

        if (!matching)
        {
            MusicObservation stale = new MusicObservation
            {
                Kind = "stale_result_discarded",
                BackgroundId = token == null ? null : token.BackgroundId,
                Generation = token == null ? (long?)null : token.Generation,
                Success = result.IsSuccess,
                State = "disposed",
                Detail = "result did not match the current owner load generation; asset disposed without affecting current owner",
            };
            DisposeResult(result);
            if (!_shutdown)
            {
                Publish(stale);
            }

            return;
        }

        long generation = token.Generation;
        _currentToken = null;
        _pendingPreparation = null;

        if (!result.IsSuccess)
        {
            string reason = result.Error ?? "asset preparation failed.";
            double workerMilliseconds = result.WorkerMilliseconds;
            DisposeResult(result);
            HandleLoadFailure(owner, generation, "asset", reason, false, workerMilliseconds, null);
            return;
        }

        MusicMediaInfo media;
        int byteLength;
        try
        {
            byte[] bytes = result.Asset.Data;
            media = result.Asset.MediaInfo;
            byteLength = bytes.Length;
            if (media == null || byteLength == 0)
            {
                throw new InvalidOperationException("prepared asset has no media information or bytes.");
            }
        }
        catch (Exception ex)
        {
            double failedWorkerMilliseconds = result.WorkerMilliseconds;
            DisposeResult(result);
            HandleLoadFailure(owner, generation, "asset", "prepared asset was unusable: " + ex.Message, false, failedWorkerMilliseconds, null);
            return;
        }

        _lastWorkerMilliseconds = result.WorkerMilliseconds;
        _lastByteLength = byteLength;

        MusicObservation prepared = ObservationForEntry(owner, owner.Registration.BackgroundId, generation, "asset_prepared", owner.Registration, generation);
        prepared.State = "validated";
        prepared.Success = true;
        prepared.WorkerMilliseconds = result.WorkerMilliseconds;
        prepared.ByteLength = byteLength;
        prepared.DurationSeconds = media.DurationSeconds;
        prepared.Detail = "bytes read and container validated on asset worker; native engine preparation is scheduled asynchronously off the rendered main thread";
        Publish(prepared);

        MusicPlaybackStartRequest request = new MusicPlaybackStartRequest(owner.Registration.BackgroundId, generation, result.Asset, owner.Registration.Playback);
        MusicPlaybackStartToken startToken = new MusicPlaybackStartToken(owner.Registration.BackgroundId, generation);
        PendingStartContext context = new PendingStartContext
        {
            Owner = owner,
            Generation = generation,
            AssetResult = result,
            WorkerMilliseconds = result.WorkerMilliseconds,
            Token = startToken,
        };
        try
        {
            _pendingStartContext = context;
            IMusicPlaybackStartAttempt attempt = _backend.BeginStart(request, (token, startResult) => ReceiveStartResult(context, token, startResult));
            if (IsCurrentStart(context))
            {
                context.Attempt = attempt;
                if (attempt == null)
                {
                    _pendingStartContext = null;
                    DisposeResult(result);
                    HandleLoadFailure(owner, generation, "start", "playback backend returned no preparation attempt.", false, result.WorkerMilliseconds, null);
                }
            }
            else if (attempt != null)
            {
                CancelStartAttempt(attempt, startToken);
            }
        }
        catch (Exception ex)
        {
            if (IsCurrentStart(context))
            {
                _pendingStartContext = null;
                double workerMilliseconds = result.WorkerMilliseconds;
                DisposeResult(result);
                HandleLoadFailure(owner, generation, "start", "playback backend could not begin preparation: " + ex.GetType().Name + ": " + ex.Message, false, workerMilliseconds, null);
            }
        }
    }

    private bool IsCurrentStart(PendingStartContext context)
    {
        return !_shutdown
            && context != null
            && context.Owner != null
            && ReferenceEquals(context.Owner, _owner)
            && _ownerState == MusicOwnerState.Loading
            && ReferenceEquals(_pendingStartContext, context)
            && context.Generation == _ownerGeneration
            && context.Token != null
            && context.Token.Generation == context.Generation;
    }

    private void HandleStartResult(PendingStartContext context, MusicPlaybackStartToken token, MusicStartResult started)
    {
        ActiveEntry owner = _owner;
        long generation = token == null ? 0 : token.Generation;
        bool matching = IsCurrentStart(context)
            && token != null
            && token.Generation == generation
            && token.Generation == context.Token.Generation
            && string.Equals(token.BackgroundId, owner.Registration.BackgroundId, StringComparison.Ordinal);

        if (!matching)
        {
            string staleId = token == null ? null : token.BackgroundId;
            CleanupRejectedStart(context, started);
            if (!_shutdown)
            {
                Publish(new MusicObservation
                {
                    Kind = "stale_start_discarded",
                    BackgroundId = staleId,
                    Generation = token == null ? (long?)null : token.Generation,
                    Success = started != null && started.IsSuccess,
                    State = "disposed",
                    Stage = "start",
                    Detail = "prepared native start did not match the current loading generation; it was never made audible and its resources were cleaned up without affecting the current owner",
                });
            }

            return;
        }

        _pendingStartContext = null;
        double engineMilliseconds = started == null ? 0.0 : SanitizeMilliseconds(started.PreparationMilliseconds);
        _lastEngineMilliseconds = engineMilliseconds;
        double workerMilliseconds = _lastWorkerMilliseconds ?? 0.0;

        if (started == null)
        {
            DisposeResult(context.AssetResult);
            HandleLoadFailure(owner, generation, "start", "playback backend returned no preparation result.", false, workerMilliseconds, engineMilliseconds);
            return;
        }

        if (!started.IsSuccess)
        {
            string reason = started.Error ?? "playback backend returned no result.";
            IMusicPlaybackHandle stray = started.Handle;
            if (stray != null)
            {
                CleanupOwnedHandle(stray, owner.Registration.BackgroundId, owner.Source, generation, started.Induced);
            }
            else
            {
                DisposeResult(context.AssetResult);
            }

            HandleLoadFailure(owner, generation, "start", reason, started.Induced, workerMilliseconds, engineMilliseconds);
            return;
        }

        if (double.IsNaN(started.ActualDurationSeconds) || double.IsInfinity(started.ActualDurationSeconds) || started.ActualDurationSeconds <= 0.0)
        {
            CleanupOwnedHandle(started.Handle, owner.Registration.BackgroundId, owner.Source, generation, started.Induced);
            HandleLoadFailure(owner, generation, "start", "playback backend reported a non-positive or invalid duration; the prepared handle was stopped and released.", started.Induced, workerMilliseconds, engineMilliseconds);
            return;
        }

        // Engine preparation is complete and the output is still paused/silent. Only this main-thread
        // commit makes the handle audible, at position zero for the current generation.
        MusicStartResult audible;
        try
        {
            audible = started.Handle.StartPlayback();
        }
        catch (Exception ex)
        {
            audible = MusicStartResult.Failure("playback activation threw " + ex.GetType().Name + ": " + ex.Message, false, started.Handle);
        }

        if (audible == null || !audible.IsSuccess)
        {
            string reason = audible == null ? "playback activation returned no result." : audible.Error;
            bool induced = audible != null && audible.Induced;
            IMusicPlaybackHandle retained = audible != null && audible.Handle != null ? audible.Handle : started.Handle;
            CleanupOwnedHandle(retained, owner.Registration.BackgroundId, owner.Source, generation, induced);
            HandleLoadFailure(owner, generation, "start", reason, induced, workerMilliseconds, engineMilliseconds);
            return;
        }

        double actualDuration = audible.ActualDurationSeconds;
        if (double.IsNaN(actualDuration) || double.IsInfinity(actualDuration) || actualDuration <= 0.0)
        {
            CleanupOwnedHandle(started.Handle, owner.Registration.BackgroundId, owner.Source, generation, false);
            HandleLoadFailure(owner, generation, "start", "playback activation reported a non-positive or invalid actual duration; the handle was stopped and released.", false, workerMilliseconds, engineMilliseconds);
            return;
        }

        _handle = started.Handle;
        _ownerState = MusicOwnerState.Playing;
        _actualDurationSeconds = actualDuration;
        _route = string.IsNullOrEmpty(audible.Route) ? started.Route : audible.Route;
        _startedAtSeconds = _clock.NowSeconds;
        _lastObservedPositionSeconds = 0.0;

        MusicObservation playback = ObservationForEntry(owner, owner.Registration.BackgroundId, generation, "playback_started", owner.Registration, generation);
        playback.State = "playing";
        playback.Success = true;
        playback.DurationSeconds = _actualDurationSeconds;
        playback.EngineMilliseconds = engineMilliseconds;
        playback.WorkerMilliseconds = workerMilliseconds;
        playback.ByteLength = _lastByteLength;
        playback.Route = _route;
        playback.Detail = string.IsNullOrEmpty(audible.Detail) ? started.Detail : audible.Detail;
        playback.PositionSeconds = 0.0;
        playback.ElapsedSeconds = 0.0;
        Publish(playback);
        UpdateGateObservation(owner, generation);
    }

    private static double SanitizeMilliseconds(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
        {
            return 0.0;
        }

        return value;
    }

    // Late/stale native preparations were never unpaused. On the main thread the normal owned
    // cleanup path retains partial failures. A callback that overtakes Shutdown cleans immediately
    // (or parks a rare partial failure in the thread-safe queue for the next Shutdown retry).
    private void CleanupRejectedStart(PendingStartContext context, MusicStartResult result)
    {
        IMusicPlaybackHandle handle = result == null ? null : result.Handle;
        string id = context == null ? "unknown" : context.Owner.Registration.BackgroundId;
        long? generation = context == null ? (long?)null : context.Generation;
        bool induced = result != null && result.Induced;
        MusicAssetResult asset = context == null ? null : context.AssetResult;

        if (!_shutdown)
        {
            bool clean = true;
            if (handle != null)
            {
                string source = context == null || context.Owner == null ? null : context.Owner.Source;
                clean = CleanupOwnedHandle(handle, id, source, generation, induced).IsClean;
            }

            if (clean)
            {
                DisposeResult(asset);
            }

            return;
        }

        MusicCleanupResult cleanup = handle == null ? MusicCleanupResult.Ok() : CleanupHandle(handle);
        if (cleanup.IsClean)
        {
            DisposeResult(asset);
            return;
        }

        RetainedCleanup retained = new RetainedCleanup
        {
            Handle = handle,
            BackgroundId = id,
            Generation = generation,
            Induced = induced,
            FailureReported = true,
            CouldStillBeAudible = cleanup.CouldStillBeAudible,
        };
        lock (_lateCleanupGate)
        {
            _lateCleanup.Add(retained);
        }

        Report(new MusicDiagnostic(retained.BackgroundId, "cleanup", cleanup.Error, induced));
        Publish(new MusicObservation
        {
            Kind = "cleanup_failed",
            BackgroundId = retained.BackgroundId,
            Generation = retained.Generation,
            Stage = "cleanup",
            Reason = cleanup.Error,
            Induced = induced,
            Success = false,
            State = "cleanup-failed",
        });
    }

    private void AdoptLateCleanup()
    {
        lock (_lateCleanupGate)
        {
            if (_lateCleanup.Count == 0)
            {
                return;
            }

            _retainedCleanup.AddRange(_lateCleanup);
            _lateCleanup.Clear();
        }
    }

    private MusicCleanupResult CleanupOwnedHandle(IMusicPlaybackHandle handle, string backgroundId, string source, long? generation, bool induced)
    {
        MusicCleanupResult cleanup = CleanupHandle(handle);
        if (!cleanup.IsClean)
        {
            _retainedCleanup.Add(new RetainedCleanup
            {
                Handle = handle,
                BackgroundId = backgroundId,
                Source = source,
                Generation = generation,
                Induced = induced,
                FailureReported = true,
                CouldStillBeAudible = cleanup.CouldStillBeAudible,
            });
            ReportCleanupFailure(backgroundId, source, generation, cleanup.Error, induced);
        }

        return cleanup;
    }

    private void RetryRetainedCleanup()
    {
        bool hadAudiblyBlockingCleanup = HasPossiblyAudibleRetainedCleanup();
        for (int i = 0; i < _retainedCleanup.Count;)
        {
            RetainedCleanup retained = _retainedCleanup[i];
            MusicCleanupResult cleanup = CleanupHandle(retained.Handle);
            if (!cleanup.IsClean)
            {
                // Retry is quiet: the single cleanup failure was already reported at the transition.
                retained.CouldStillBeAudible = cleanup.CouldStillBeAudible;
                i++;
                continue;
            }

            _retainedCleanup.RemoveAt(i);
            Publish(new MusicObservation
            {
                Kind = "cleanup_retry_succeeded",
                BackgroundId = retained.BackgroundId,
                Generation = retained.Generation,
                Source = retained.Source,
                Stage = "cleanup",
                Success = true,
                State = "released",
                Detail = "retained handle cleanup succeeded on an idempotent retry; no playback was restarted",
            });
        }

        if (hadAudiblyBlockingCleanup && !HasPossiblyAudibleRetainedCleanup() && !_shutdown && _owner == null)
        {
            PromoteNextEligible();
        }
    }

    private bool HasPossiblyAudibleRetainedCleanup()
    {
        for (int i = 0; i < _retainedCleanup.Count; i++)
        {
            if (_retainedCleanup[i].CouldStillBeAudible)
            {
                return true;
            }
        }

        return false;
    }

    private void HandleLoadFailure(ActiveEntry owner, long generation, string stage, string reason, bool induced, double? workerMilliseconds, double? engineMilliseconds)
    {
        owner.Retired = true;
        _currentToken = null;
        _pendingPreparation = null;
        _owner = null;
        _ownerState = MusicOwnerState.None;
        _ownerGeneration = 0;
        _lastEngineLevel = null;

        UpdateGateObservation(owner, generation);

        Report(new MusicDiagnostic(owner.Registration.BackgroundId, stage, reason ?? "music load failed.", induced));
        MusicObservation failed = ObservationForEntry(owner, owner.Registration.BackgroundId, generation, "load_failed", owner.Registration, generation);
        failed.Stage = stage;
        failed.Success = false;
        failed.Reason = reason;
        failed.Induced = induced;
        failed.WorkerMilliseconds = workerMilliseconds;
        failed.EngineMilliseconds = engineMilliseconds;
        failed.State = "retired";
        failed.Detail = "this activation is retired; the next most recent eligible active candidate, if any, starts from zero";
        Publish(failed);
        PromoteNextEligible();
    }

    private void PromoteNextEligible()
    {
        if (_shutdown || _owner != null || HasPossiblyAudibleRetainedCleanup())
        {
            return;
        }

        for (int i = _active.Count - 1; i >= 0; i--)
        {
            ActiveEntry candidate = _active[i];
            if (candidate.Registration.State == MusicDeclarationState.Valid && !candidate.Retired)
            {
                DesignateOwner(candidate);
                return;
            }
        }

        _owner = null;
        _ownerState = MusicOwnerState.None;
        _ownerGeneration = 0;
        _handle = null;
        _currentToken = null;
        _pendingPreparation = null;
        _pendingStartContext = null;
        _lastEngineLevel = null;
        Publish(new MusicObservation { Kind = "silent", State = "silent", Reason = "no-eligible-active-owner", Success = true });
    }

    private void PollOwnerHealth()
    {
        if (_owner == null || _ownerState != MusicOwnerState.Playing || _handle == null)
        {
            return;
        }

        MusicPlaybackObservation observed;
        try
        {
            observed = _handle.Observe();
        }
        catch (Exception ex)
        {
            observed = MusicPlaybackObservation.Error("playback handle threw while observing health: " + ex.Message);
        }

        ActiveEntry owner = _owner;
        long generation = _ownerGeneration;
        if (observed.Kind == MusicPlaybackObservationKind.Error)
        {
            HandleRuntimeFailure(owner, generation, observed.Reason ?? "playback reported an error.", observed.Induced);
            return;
        }

        double position = observed.PositionSeconds;
        if (double.IsNaN(position) || double.IsInfinity(position) || position < 0.0)
        {
            HandleRuntimeFailure(owner, generation, "playback reported an invalid position.", observed.Induced);
            return;
        }

        if (observed.Level != null)
        {
            _lastEngineLevel = observed.Level;
        }

        double elapsed = Math.Max(0.0, _clock.NowSeconds - _startedAtSeconds);
        double tolerance = MusicTimingPolicy.CompletionToleranceSeconds(_actualDurationSeconds);
        if (observed.Kind == MusicPlaybackObservationKind.Playing)
        {
            if (owner.Registration.Playback == MusicPlayback.Once)
            {
                if (position > _actualDurationSeconds + tolerance)
                {
                    HandleRuntimeFailure(owner, generation, "Once playback reported position " + position.ToString("0.###") + "s beyond its duration " + _actualDurationSeconds.ToString("0.###") + "s.", observed.Induced);
                    return;
                }

                if (_lastObservedPositionSeconds > tolerance && position + tolerance < _lastObservedPositionSeconds)
                {
                    HandleRuntimeFailure(owner, generation, "Once playback position moved backwards from " + _lastObservedPositionSeconds.ToString("0.###") + "s to " + position.ToString("0.###") + "s.", observed.Induced);
                    return;
                }

                if (elapsed > _actualDurationSeconds + tolerance)
                {
                    HandleRuntimeFailure(owner, generation, "Once playback was still playing after its expected duration " + _actualDurationSeconds.ToString("0.###") + "s (elapsed " + elapsed.ToString("0.###") + "s).", observed.Induced);
                    return;
                }

                if (position > _lastObservedPositionSeconds)
                {
                    _lastObservedPositionSeconds = position;
                }
            }
            else
            {
                _lastObservedPositionSeconds = position;
            }

            return;
        }

        if (observed.Kind == MusicPlaybackObservationKind.Stopped)
        {
            if (owner.Registration.Playback == MusicPlayback.Once
                && !observed.Induced
                && elapsed + tolerance >= _actualDurationSeconds
                && position + tolerance >= _actualDurationSeconds)
            {
                CompleteNaturalOnce(owner, generation, elapsed, position);
                return;
            }

            string reason = owner.Registration.Playback == MusicPlayback.Once
                ? "Once playback stopped early at " + position.ToString("0.###") + "s of " + _actualDurationSeconds.ToString("0.###") + "s (elapsed " + elapsed.ToString("0.###") + "s)."
                : "Loop playback stopped unexpectedly at " + position.ToString("0.###") + "s (elapsed " + elapsed.ToString("0.###") + "s).";
            HandleRuntimeFailure(owner, generation, reason, observed.Induced);
            return;
        }

        HandleRuntimeFailure(owner, generation, "playback reported an unknown health observation.", observed.Induced);
    }

    private void CompleteNaturalOnce(ActiveEntry owner, long generation, double elapsed, double position)
    {
        IMusicPlaybackHandle handle = _handle;
        _handle = null;
        _ownerState = MusicOwnerState.Completed;
        _finishedElapsedSeconds = elapsed;
        _lastObservedPositionSeconds = position;

        MusicCleanupResult cleanup = CleanupOwnedHandle(handle, owner.Registration.BackgroundId, owner.Source, generation, false);

        MusicObservation completed = ObservationForEntry(owner, owner.Registration.BackgroundId, generation, "natural_completed", owner.Registration, generation);
        completed.State = "completed-silent-owner-retained";
        completed.Success = true;
        completed.DurationSeconds = _actualDurationSeconds;
        completed.ElapsedSeconds = elapsed;
        completed.PositionSeconds = position;
        completed.Route = _route;
        completed.Detail = cleanup.IsClean ? "Once track ran to natural completion without looping; owner remains designated" : cleanup.Error;
        Publish(completed);
        UpdateGateObservation(owner, generation);
    }

    private void HandleRuntimeFailure(ActiveEntry owner, long generation, string reason, bool induced)
    {
        IMusicPlaybackHandle handle = _handle;
        _handle = null;
        owner.Retired = true;
        _owner = null;
        _ownerState = MusicOwnerState.None;
        _ownerGeneration = 0;
        _lastEngineLevel = null;

        // Withdraw before custom cleanup and failure telemetry so a failed playback can never
        // leave the old suppression gate open while RetainedCleanup retries independently.
        UpdateGateObservation(owner, generation);

        double elapsed = Math.Max(0.0, _clock.NowSeconds - _startedAtSeconds);
        // Stop/release is attempted immediately. Ownership is retained in _retainedCleanup if any
        // phase reports Failed, so later Ticks (and Shutdown) can retry without double-starting.
        MusicCleanupResult cleanup = handle == null
            ? MusicCleanupResult.Ok()
            : CleanupOwnedHandle(handle, owner.Registration.BackgroundId, owner.Source, generation, induced);

        Report(new MusicDiagnostic(owner.Registration.BackgroundId, "playback", reason, induced));
        MusicObservation failed = ObservationForEntry(owner, owner.Registration.BackgroundId, generation, "playback_failed", owner.Registration, generation);
        failed.Stage = "playback";
        failed.Success = false;
        failed.Reason = reason;
        failed.Induced = induced;
        failed.DurationSeconds = _actualDurationSeconds;
        failed.ElapsedSeconds = elapsed;
        failed.PositionSeconds = _lastObservedPositionSeconds;
        failed.Route = _route;
        failed.State = "retired";
        failed.Detail = cleanup.IsClean ? "audible handle stopped and released immediately; this activation is retired" : cleanup.Error;
        Publish(failed);
        PromoteNextEligible();
    }

    private MusicCleanupResult CleanupHandle(IMusicPlaybackHandle handle)
    {
        try
        {
            return handle.StopAndRelease() ?? MusicCleanupResult.Failed("playback handle returned no cleanup result.");
        }
        catch (Exception ex)
        {
            return MusicCleanupResult.Failed("playback cleanup threw " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private bool IsGatePermitted()
    {
        return !_shutdown
            && _owner != null
            && _owner.Registration.State == MusicDeclarationState.Valid
            && _owner.Registration.SuppressVanillaMusic
            && (_ownerState == MusicOwnerState.Playing || _ownerState == MusicOwnerState.Completed);
    }

    // Deduplicates gate telemetry/commands by ownership context. The gate opens only for a fully
    // valid, actually started/completed current custom owner that requested suppression. It does
    // not observe custom-channel gain, mute or ducking. With no injected adapter, production
    // remains policy-only and issues no control request.
    private void UpdateGateObservation(ActiveEntry context, long? generation)
    {
        bool permitted = IsGatePermitted();
        string gateBackgroundId = context == null ? null : context.Registration.BackgroundId;
        if (_lastGatePermitted.HasValue
            && _lastGatePermitted.Value == permitted
            && string.Equals(_lastGateBackgroundId, gateBackgroundId, StringComparison.Ordinal)
            && _lastGateGeneration == generation)
        {
            return;
        }

        _lastGatePermitted = permitted;
        _lastGateBackgroundId = gateBackgroundId;
        _lastGateGeneration = generation;
        _suppression.Observe(permitted, gateBackgroundId, generation);
        MusicObservation observation = context == null
            ? new MusicObservation { Kind = "suppression_gate", BackgroundId = null, Generation = generation }
            : ObservationForEntry(context, context.Registration.BackgroundId, generation, "suppression_gate", context.Registration, generation);
        observation.SuppressionRequested = context != null && context.Registration.SuppressVanillaMusic;
        observation.SuppressionPermitted = permitted;
        observation.SuppressionApplied = _suppression.Applied;
        observation.SuppressionOperation = _suppression.Operation;
        observation.SuppressionOutcome = _suppression.Outcome;
        observation.State = _suppression.State;
        observation.Success = _suppression.Success;
        observation.Detail = _suppression.Detail;
        Publish(observation);
    }

    private MusicObservation ObservationForEntry(ActiveEntry entry, string backgroundId, long? generation, string kind, MusicDeclarationRegistration registration, long? entryGeneration)
    {
        MusicObservation observation = new MusicObservation
        {
            Kind = kind,
            BackgroundId = backgroundId,
            Generation = generation,
            Source = entry == null ? null : entry.Source,
            SuppressionRequested = registration != null && registration.SuppressVanillaMusic,
            // Policy state belongs to lifecycle telemetry of the owning entry. A declaration
            // registered for some other background B is not the active suppression subject:
            // even while A is confirmed applied, B reports that B itself is not applied.
            SuppressionApplied = entry == null ? false : _suppression.Applied,
        };

        if (registration != null && registration.State == MusicDeclarationState.Valid)
        {
            observation.Mode = registration.Playback.ToString();
            observation.FileName = registration.NormalizedRelativePath;
            observation.Format = registration.Format.ToString().ToLowerInvariant();
        }

        return observation;
    }

    private void ReportCleanupFailure(string backgroundId, string source, long? generation, string error, bool induced)
    {
        string id = string.IsNullOrEmpty(backgroundId) ? "unknown" : backgroundId;
        Report(new MusicDiagnostic(id, "cleanup", error, induced));
        Publish(new MusicObservation
        {
            Kind = "cleanup_failed",
            BackgroundId = id,
            Generation = generation,
            Source = source,
            Stage = "cleanup",
            Reason = error,
            Induced = induced,
            Success = false,
            State = "cleanup-failed",
        });
    }

    private void Report(MusicDiagnostic diagnostic)
    {
        try
        {
            _log.Report(diagnostic);
        }
        catch
        {
            // Player-facing behavior must not be interrupted by a diagnostic sink failure.
        }
    }

    private void Publish(MusicObservation observation)
    {
        try
        {
            _observer.Observe(observation);
        }
        catch
        {
            // Telemetry is best-effort and must never alter ownership or crash the game.
        }
    }

    private static string StateText(MusicDeclarationState state)
    {
        switch (state)
        {
            case MusicDeclarationState.Valid:
                return "valid";
            case MusicDeclarationState.Invalid:
                return "invalid";
            default:
                return "silent";
        }
    }
}
