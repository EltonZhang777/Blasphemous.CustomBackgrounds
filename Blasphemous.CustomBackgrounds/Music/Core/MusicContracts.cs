using System;
using System.Diagnostics;

namespace Blasphemous.CustomBackgrounds.Music.Core;

internal enum MusicPlayback
{
    Loop,
    Once,
}

internal enum MusicFileFormat
{
    Mp3,
    Wav,
}

internal enum MusicDeclarationState
{
    Silent,
    Valid,
    Invalid,
}

internal enum MusicLoadStatus
{
    Succeeded,
    Failed,
}

internal enum MusicPlaybackObservationKind
{
    Playing,
    Stopped,
    Error,
}

internal enum MusicOwnerState
{
    None,
    Loading,
    Playing,
    Completed,
}

internal interface IMusicClock
{
    double NowSeconds { get; }
}

internal sealed class MonotonicClock : IMusicClock
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();

    public double NowSeconds
    {
        get { return _watch.Elapsed.TotalSeconds; }
    }
}

internal sealed class MusicDiagnostic
{
    public MusicDiagnostic(string backgroundId, string stage, string reason, bool induced)
    {
        BackgroundId = backgroundId;
        Stage = stage;
        Reason = reason;
        Induced = induced;
    }

    public string BackgroundId { get; private set; }

    public string Stage { get; private set; }

    public string Reason { get; private set; }

    public bool Induced { get; private set; }
}

internal interface IMusicLog
{
    void Report(MusicDiagnostic diagnostic);
}

internal sealed class NullMusicLog : IMusicLog
{
    public void Report(MusicDiagnostic diagnostic)
    {
    }
}

// Stable, serializable telemetry shared by the game runtime and the companion driver.
internal sealed class MusicObservation
{
    public string Kind { get; set; }
    public string BackgroundId { get; set; }
    public string Source { get; set; }
    public string Stage { get; set; }
    public string Reason { get; set; }
    public string Mode { get; set; }
    public string FileName { get; set; }
    public string Format { get; set; }
    public bool? SuppressionRequested { get; set; }
    public bool? SuppressionPermitted { get; set; }
    public bool? SuppressionApplied { get; set; }
    // Only suppression_gate telemetry describes the adapter command and its reported outcome.
    // Requested is the declaration's raw opt-in; Permitted is the policy gate; Applied is the
    // confirmed or unknown actual state (true, false or null), never merely permission.
    public string SuppressionOperation { get; set; }
    public string SuppressionOutcome { get; set; }
    public bool Induced { get; set; }
    public long? Generation { get; set; }
    public bool? Success { get; set; }
    public double? DurationSeconds { get; set; }
    public double? ElapsedSeconds { get; set; }
    public double? PositionSeconds { get; set; }
    public double? WorkerMilliseconds { get; set; }
    public double? EngineMilliseconds { get; set; }
    public long? ByteLength { get; set; }
    public string Route { get; set; }
    public string State { get; set; }
    public string Detail { get; set; }
    // Observation-only evidence emitted by the production display bridge at real game boundaries.
    // ActiveBackgroundOrder is oldest-to-newest after the whole normalized delta was applied.
    public string DisplayPosition { get; set; }
    public string DisplayGroup { get; set; }
    public string[] DisplayBecameActive { get; set; }
    public string[] DisplayNoLongerActive { get; set; }
    public string[] ActiveBackgroundOrder { get; set; }
}

internal interface IMusicObserver
{
    void Observe(MusicObservation observation);
}

internal sealed class NullMusicObserver : IMusicObserver
{
    public void Observe(MusicObservation observation)
    {
    }
}

internal sealed class MusicDeclarationParseResult
{
    private MusicDeclarationParseResult(MusicDeclarationState state, string fileName, MusicPlayback playback, bool suppressVanillaMusic, string error)
    {
        State = state;
        FileName = fileName;
        Playback = playback;
        SuppressVanillaMusic = suppressVanillaMusic;
        Error = error;
    }

    public MusicDeclarationState State { get; private set; }

    public string FileName { get; private set; }

    public MusicPlayback Playback { get; private set; }

    public bool SuppressVanillaMusic { get; private set; }

    public string Error { get; private set; }

    public static MusicDeclarationParseResult Silent()
    {
        return new MusicDeclarationParseResult(MusicDeclarationState.Silent, null, MusicPlayback.Once, false, null);
    }

    public static MusicDeclarationParseResult Declared(string fileName, MusicPlayback playback, bool suppressVanillaMusic)
    {
        return new MusicDeclarationParseResult(MusicDeclarationState.Valid, fileName, playback, suppressVanillaMusic, null);
    }

    public static MusicDeclarationParseResult Invalid(string error)
    {
        return new MusicDeclarationParseResult(MusicDeclarationState.Invalid, null, MusicPlayback.Once, false, error);
    }
}

internal sealed class MusicDeclarationRegistration
{
    public string BackgroundId { get; set; }
    public string ModId { get; set; }
    public MusicDeclarationState State { get; set; }
    public string RawFileName { get; set; }
    public string NormalizedRelativePath { get; set; }
    public string FullPath { get; set; }
    public MusicFileFormat Format { get; set; }
    public MusicPlayback Playback { get; set; }
    public bool SuppressVanillaMusic { get; set; }
    public string Error { get; set; }
}

internal sealed class MusicLoadRequest
{
    public MusicLoadRequest(string backgroundId, long generation, MusicDeclarationRegistration registration)
    {
        BackgroundId = backgroundId;
        Generation = generation;
        Registration = registration;
    }

    public string BackgroundId { get; private set; }

    public long Generation { get; private set; }

    public MusicDeclarationRegistration Registration { get; private set; }
}

internal sealed class MusicLoadAttemptToken
{
    public MusicLoadAttemptToken(string backgroundId, long generation)
    {
        BackgroundId = backgroundId;
        Generation = generation;
    }

    public string BackgroundId { get; private set; }

    public long Generation { get; private set; }
}

internal sealed class MusicMediaInfo
{
    public MusicFileFormat Format { get; set; }
    public double DurationSeconds { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public int BitsPerSample { get; set; }
    public long FrameCount { get; set; }
}

// Owns the managed copy of the source file. There is deliberately no finalizer.
internal sealed class PreparedMusicAsset : IDisposable
{
    private byte[] _data;
    private bool _disposed;

    internal PreparedMusicAsset(byte[] data, MusicMediaInfo mediaInfo)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        MediaInfo = mediaInfo ?? throw new ArgumentNullException(nameof(mediaInfo));
    }

    public MusicMediaInfo MediaInfo { get; private set; }

    public bool IsDisposed
    {
        get { return _disposed; }
    }

    public byte[] Data
    {
        get
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(PreparedMusicAsset));
            }

            return _data;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _data = null;
    }
}

internal sealed class MusicAssetResult : IDisposable
{
    private MusicAssetResult(MusicLoadStatus status, PreparedMusicAsset asset, string error, double workerMilliseconds)
    {
        Status = status;
        Asset = asset;
        Error = error;
        WorkerMilliseconds = workerMilliseconds;
    }

    public MusicLoadStatus Status { get; private set; }

    public PreparedMusicAsset Asset { get; private set; }

    public string Error { get; private set; }

    public double WorkerMilliseconds { get; private set; }

    public bool IsSuccess
    {
        get { return Status == MusicLoadStatus.Succeeded && Asset != null; }
    }

    public static MusicAssetResult Success(PreparedMusicAsset asset, double workerMilliseconds)
    {
        return new MusicAssetResult(MusicLoadStatus.Succeeded, asset ?? throw new ArgumentNullException(nameof(asset)), null, workerMilliseconds);
    }

    public static MusicAssetResult Failure(string error, double workerMilliseconds, PreparedMusicAsset asset = null)
    {
        return new MusicAssetResult(MusicLoadStatus.Failed, asset, error ?? "asset preparation failed", workerMilliseconds);
    }

    public void Dispose()
    {
        PreparedMusicAsset asset = Asset;
        Asset = null;
        if (asset != null)
        {
            asset.Dispose();
        }
    }
}

internal interface IMusicAssetPreparation
{
    void Cancel();
}

internal interface IMusicAssetLoader
{
    IMusicAssetPreparation BeginLoad(MusicLoadRequest request, Action<MusicLoadAttemptToken, MusicAssetResult> completed);
}

internal sealed class MusicCleanupResult
{
    private MusicCleanupResult(string error, bool couldStillBeAudible)
    {
        Error = error;
        CouldStillBeAudible = couldStillBeAudible;
    }

    public string Error { get; private set; }

    // True only while stopping playback has not been confirmed. Native/managed resources that
    // remain after the channel is known stopped are still retained for cleanup, but are silent.
    public bool CouldStillBeAudible { get; private set; }

    public bool IsClean
    {
        get { return string.IsNullOrEmpty(Error); }
    }

    public static MusicCleanupResult Ok()
    {
        return new MusicCleanupResult(null, false);
    }

    // Unknown or thrown cleanup has no proof that output stopped; default conservatively.
    public static MusicCleanupResult Failed(string error, bool couldStillBeAudible = true)
    {
        return new MusicCleanupResult(error ?? "playback cleanup failed", couldStillBeAudible);
    }
}

internal struct MusicPlaybackObservation
{
    public MusicPlaybackObservationKind Kind;
    public double PositionSeconds;
    public string Reason;
    public bool Induced;
    public MusicEngineLevelObservation Level;

    public static MusicPlaybackObservation Playing(double positionSeconds, MusicEngineLevelObservation level = null)
    {
        return new MusicPlaybackObservation { Kind = MusicPlaybackObservationKind.Playing, PositionSeconds = positionSeconds, Level = level };
    }

    public static MusicPlaybackObservation Stopped(double positionSeconds, bool induced = false, MusicEngineLevelObservation level = null)
    {
        return new MusicPlaybackObservation { Kind = MusicPlaybackObservationKind.Stopped, PositionSeconds = positionSeconds, Induced = induced, Level = level };
    }

    public static MusicPlaybackObservation Error(string reason, bool induced = false)
    {
        return new MusicPlaybackObservation { Kind = MusicPlaybackObservationKind.Error, Reason = reason, Induced = induced };
    }
}

// Read-only engine-reported values sampled while observing a live custom channel. This is
// diagnostic telemetry only: ownership, health, completion and suppression never read it, and a
// test double's values are not mixing evidence.
internal sealed class MusicEngineLevelObservation
{
    public float? ChannelVolume { get; set; }
    public bool? ChannelMute { get; set; }
    public float? ChannelAudibility { get; set; }
    public string Error { get; set; }
}

// Raw read-only getter results for the configured music path and low-level master group. These
// are structured diagnostics for later real-game experiments, not proof of audible inheritance.
internal sealed class MusicEngineMixObservation
{
    public bool? RuntimeInitialized { get; set; }
    public bool? BusHandlePresent { get; set; }
    public string BusPath { get; set; }
    public float? BusVolume { get; set; }
    public float? BusFinalVolume { get; set; }
    public bool? BusMute { get; set; }
    public bool? BusPaused { get; set; }
    public bool? BusChannelGroupPresent { get; set; }
    public float? BusChannelGroupVolume { get; set; }
    public bool? BusChannelGroupMute { get; set; }
    public bool? BusChannelGroupPaused { get; set; }
    public float? BusChannelGroupAudibility { get; set; }
    public bool? MasterGroupPresent { get; set; }
    public float? MasterGroupVolume { get; set; }
    public bool? MasterGroupMute { get; set; }
    public string Error { get; set; }
}

// Pure native-poll interpretation. Missing position evidence is an error, never a synthetic
// natural completion. Only a successful stopped poll at the actual channel position can be Stopped.
internal static class MusicNativeObservationInterpreter
{
    public static MusicPlaybackObservation Interpret(bool channelQuerySucceeded, bool playing, bool positionQuerySucceeded, double observedPositionSeconds, bool inducedStop)
    {
        if (!channelQuerySucceeded)
        {
            return MusicPlaybackObservation.Error("FMOD Channel.isPlaying failed; stopped position was not observed.", inducedStop);
        }

        if (!positionQuerySucceeded || double.IsNaN(observedPositionSeconds) || double.IsInfinity(observedPositionSeconds) || observedPositionSeconds < 0.0)
        {
            return MusicPlaybackObservation.Error("FMOD Channel.getPosition failed or returned no valid position; stopped position was not observed.", inducedStop);
        }

        return playing
            ? MusicPlaybackObservation.Playing(observedPositionSeconds)
            : MusicPlaybackObservation.Stopped(observedPositionSeconds, inducedStop);
    }
}

internal interface IMusicPlaybackHandle
{
    // Called once on the main thread when a prepared native handle is accepted for the current
    // generation. This is the audible commit; preparing native resources must not start playback.
    MusicStartResult StartPlayback();

    MusicPlaybackObservation Observe();

    MusicCleanupResult StopAndRelease();
}

internal interface IMusicPlaybackStartAttempt
{
    void Cancel();
}

internal sealed class MusicPlaybackStartRequest
{
    public MusicPlaybackStartRequest(string backgroundId, long generation, PreparedMusicAsset asset, MusicPlayback playback)
    {
        BackgroundId = backgroundId;
        Generation = generation;
        Asset = asset;
        Playback = playback;
    }

    public string BackgroundId { get; private set; }

    public long Generation { get; private set; }

    public PreparedMusicAsset Asset { get; private set; }

    public MusicPlayback Playback { get; private set; }
}

internal sealed class MusicPlaybackStartToken
{
    public MusicPlaybackStartToken(string backgroundId, long generation)
    {
        BackgroundId = backgroundId;
        Generation = generation;
    }

    public string BackgroundId { get; private set; }

    public long Generation { get; private set; }
}

internal sealed class MusicStartResult
{
    public IMusicPlaybackHandle Handle { get; private set; }
    public double ActualDurationSeconds { get; private set; }
    public string Error { get; private set; }
    public bool Induced { get; private set; }
    public string Route { get; private set; }
    public string Detail { get; private set; }
    public double PreparationMilliseconds { get; private set; }

    public bool IsSuccess
    {
        get { return Handle != null && string.IsNullOrEmpty(Error); }
    }

    public static MusicStartResult Success(IMusicPlaybackHandle handle, double actualDurationSeconds, string route, string detail = null, double preparationMilliseconds = 0.0)
    {
        return new MusicStartResult
        {
            Handle = handle ?? throw new ArgumentNullException(nameof(handle)),
            ActualDurationSeconds = actualDurationSeconds,
            Route = route,
            Detail = detail,
            PreparationMilliseconds = preparationMilliseconds,
        };
    }

    // A non-null handle on failure owns any native/managed resources that a partial cleanup could
    // not release. The coordinator immediately retries it and retains it until cleanup succeeds.
    public static MusicStartResult Failure(string error, bool induced = false, IMusicPlaybackHandle retainedHandle = null, double preparationMilliseconds = 0.0)
    {
        return new MusicStartResult
        {
            Error = error ?? "playback start failed",
            Induced = induced,
            Handle = retainedHandle,
            PreparationMilliseconds = preparationMilliseconds,
        };
    }
}

// Begins native preparation on a worker. The callback is thread-safe only as an inbox delivery:
// it may arrive before or after Cancel and on any thread. Its success is a prepared, not yet
// audible handle; the coordinator calls IMusicPlaybackHandle.StartPlayback on the main thread.
// Implementations must invoke the callback exactly once and leave managed asset disposal on a
// successful result to that handle's idempotent StopAndRelease.
internal interface IMusicPlaybackBackend
{
    IMusicPlaybackStartAttempt BeginStart(MusicPlaybackStartRequest request, Action<MusicPlaybackStartToken, MusicStartResult> completed);
}

internal static class MusicTimingPolicy
{
    // Allow for the last frame boundary and millisecond rounding, without excusing a real early stop.
    public static double CompletionToleranceSeconds(double durationSeconds)
    {
        if (double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds) || durationSeconds <= 0.0)
        {
            return 0.0;
        }

        double tolerance = Math.Min(0.25, Math.Max(0.05, durationSeconds * 0.02));
        return Math.Min(tolerance, durationSeconds * 0.2);
    }
}
