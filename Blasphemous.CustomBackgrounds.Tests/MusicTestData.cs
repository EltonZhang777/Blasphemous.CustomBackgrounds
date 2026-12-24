using Blasphemous.CustomBackgrounds.Music.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Blasphemous.CustomBackgrounds.Tests;

internal static class MusicTestData
{
    public static byte[] PcmWav(short[] samples, int sampleRate = 8000, short channels = 1, short bits = 16)
    {
        int bytesPerSample = bits / 8;
        int dataBytes = samples.Length * channels * bytesPerSample;
        byte[] bytes = new byte[44 + dataBytes];
        WriteAscii(bytes, 0, "RIFF");
        WriteU32(bytes, 4, (uint)(36 + dataBytes));
        WriteAscii(bytes, 8, "WAVE");
        WriteAscii(bytes, 12, "fmt ");
        WriteU32(bytes, 16, 16);
        WriteU16(bytes, 20, 1);
        WriteU16(bytes, 22, (ushort)channels);
        WriteU32(bytes, 24, (uint)sampleRate);
        int blockAlign = channels * bytesPerSample;
        WriteU32(bytes, 28, (uint)(sampleRate * blockAlign));
        WriteU16(bytes, 32, (ushort)blockAlign);
        WriteU16(bytes, 34, (ushort)bits);
        WriteAscii(bytes, 36, "data");
        WriteU32(bytes, 40, (uint)dataBytes);
        for (int i = 0; i < samples.Length && i < 512; i++)
        {
            if (bits == 16)
            {
                bytes[44 + i * 2] = (byte)(samples[i] & 0xFF);
                bytes[45 + i * 2] = (byte)((samples[i] >> 8) & 0xFF);
            }
            else
            {
                bytes[44 + i] = (byte)(samples[i] & 0xFF);
            }
        }

        return bytes;
    }

    // Valid 128 kbps, 44.1 kHz MPEG-1 Layer III headers with complete frame lengths.
    public static byte[] Mp3(int frames, bool id3v1 = false, int bitrateIndex = 9, int sampleRateIndex = 0, bool mpeg2 = false)
    {
        int versionBits = mpeg2 ? 2 : 3;
        int[] bitrates = mpeg2
            ? new[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 }
            : new[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
        int bitrate = bitrates[bitrateIndex];
        int sampleRate = mpeg2 ? 22050 : 44100;
        int frameLength = ((mpeg2 ? 72 : 144) * bitrate * 1000 / sampleRate);
        byte[] bytes = new byte[frames * frameLength + (id3v1 ? 128 : 0)];
        for (int i = 0; i < frames; i++)
        {
            int offset = i * frameLength;
            bytes[offset] = 0xFF;
            bytes[offset + 1] = (byte)(0xE0 | (versionBits << 3) | (1 << 1) | 1);
            bytes[offset + 2] = (byte)((bitrateIndex << 4) | (sampleRateIndex << 2));
            bytes[offset + 3] = 0x00;
            bytes[offset + 4] = (byte)(i + 1);
        }

        if (id3v1)
        {
            int offset = frames * frameLength;
            WriteAscii(bytes, offset, "TAG");
        }

        return bytes;
    }

    public static byte[] WithId3v2(byte[] mp3, int payloadLength = 8)
    {
        byte[] bytes = new byte[10 + payloadLength + mp3.Length];
        WriteAscii(bytes, 0, "ID3");
        bytes[3] = 4;
        bytes[4] = 0;
        bytes[5] = 0;
        bytes[6] = 0;
        bytes[7] = 0;
        bytes[8] = 0;
        bytes[9] = (byte)payloadLength;
        Buffer.BlockCopy(mp3, 0, bytes, 10 + payloadLength, mp3.Length);
        return bytes;
    }

    public static void WriteAscii(byte[] bytes, int offset, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            bytes[offset + i] = (byte)text[i];
        }
    }

    public static void WriteU16(byte[] bytes, int offset, ushort value)
    {
        bytes[offset] = (byte)(value & 0xFF);
        bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
    }

    public static void WriteU32(byte[] bytes, int offset, uint value)
    {
        bytes[offset] = (byte)(value & 0xFF);
        bytes[offset + 1] = (byte)((value >> 8) & 0xFF);
        bytes[offset + 2] = (byte)((value >> 16) & 0xFF);
        bytes[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}

internal sealed class ControlledClock : IMusicClock
{
    public double NowSeconds { get; set; }

    public void Advance(double seconds)
    {
        NowSeconds += seconds;
    }
}

internal sealed class RecordingLog : IMusicLog
{
    public List<MusicDiagnostic> Diagnostics { get; } = new List<MusicDiagnostic>();

    public void Report(MusicDiagnostic diagnostic)
    {
        Diagnostics.Add(diagnostic);
    }
}

internal sealed class RecordingObserver : IMusicObserver
{
    public List<MusicObservation> Observations { get; } = new List<MusicObservation>();

    public void Observe(MusicObservation observation)
    {
        Observations.Add(observation);
    }
}

internal sealed class FakePreparation : IMusicAssetPreparation
{
    public int CancelCount { get; private set; }

    public void Cancel()
    {
        CancelCount++;
    }
}

internal sealed class FakeLoad
{
    public FakeLoad(MusicLoadRequest request, Action<MusicLoadAttemptToken, MusicAssetResult> callback)
    {
        Request = request;
        Callback = callback;
        Token = new MusicLoadAttemptToken(request.BackgroundId, request.Generation);
        Preparation = new FakePreparation();
    }

    public MusicLoadRequest Request { get; private set; }
    public Action<MusicLoadAttemptToken, MusicAssetResult> Callback { get; private set; }
    public MusicLoadAttemptToken Token { get; private set; }
    public FakePreparation Preparation { get; private set; }
    public bool Completed { get; set; }
    public PreparedMusicAsset? DeliveredAsset { get; private set; }
    public List<PreparedMusicAsset> Produced { get; } = new List<PreparedMusicAsset>();

    public void CompleteSuccess(double durationSeconds = 5.0, double workerMs = 12.5)
    {
        MusicMediaInfo info = new MusicMediaInfo { Format = Request.Registration.Format, DurationSeconds = durationSeconds, SampleRate = 8000, Channels = 1, BitsPerSample = 16, FrameCount = 40 };
        PreparedMusicAsset asset = new PreparedMusicAsset(new byte[] { 1, 2, 3, 4 }, info);
        DeliveredAsset = asset;
        Produced.Add(asset);
        Completed = true;
        Callback(Token, MusicAssetResult.Success(asset, workerMs));
    }

    public MusicAssetResult CompleteFailureWithAsset(string reason = "injected validation failure")
    {
        MusicMediaInfo info = new MusicMediaInfo { Format = Request.Registration.Format, DurationSeconds = 1.0 };
        PreparedMusicAsset asset = new PreparedMusicAsset(new byte[] { 9 }, info);
        DeliveredAsset = asset;
        Produced.Add(asset);
        Completed = true;
        MusicAssetResult result = MusicAssetResult.Failure(reason, 4.0, asset);
        Callback(Token, result);
        return result;
    }

    public void CompleteFailure(string reason = "injected worker failure", double workerMs = 3.5)
    {
        Completed = true;
        Callback(Token, MusicAssetResult.Failure(reason, workerMs));
    }
}

internal sealed class FakeLoader : IMusicAssetLoader
{
    public List<FakeLoad> Loads { get; } = new List<FakeLoad>();

    public FakeLoad Last
    {
        get { return Loads[Loads.Count - 1]; }
    }

    public IMusicAssetPreparation BeginLoad(MusicLoadRequest request, Action<MusicLoadAttemptToken, MusicAssetResult> completed)
    {
        FakeLoad load = new FakeLoad(request, completed);
        Loads.Add(load);
        return load.Preparation;
    }
}

internal sealed class FakeHandle : IMusicPlaybackHandle
{
    public FakeHandle(FakeBackend backend, MusicPlaybackStartRequest request, double duration)
    {
        Backend = backend;
        Request = request;
        Duration = duration;
        Playing = false;
        PositionSeconds = 0.0;
        PinRetained = true;
        SoundHeld = true;
        EngineOwnedChannelVolume = 1.0f;
        EngineOwnedChannelAudibility = 1.0f;
    }

    public FakeBackend Backend { get; private set; }
    public MusicPlaybackStartRequest Request { get; private set; }
    public double Duration { get; private set; }
    public bool Playing { get; set; }
    public double PositionSeconds { get; set; }
    public MusicPlaybackObservation? ForcedObservation { get; set; }
    public int ObserveCount { get; set; }
    public int StopCount { get; private set; }
    public bool Released { get; private set; }
    public bool Disposed { get; private set; }
    public bool Activated { get; private set; }
    public int StartPlaybackCount { get; private set; }
    public Queue<string> CleanupFailureStages { get; } = new Queue<string>();
    public string? FailCleanupOnEveryAttemptStage { get; set; }
    public string? LastCleanupError { get; private set; }
    public bool ChannelStopped { get; private set; }
    public bool SoundReleased { get; private set; }
    public bool SoundHeld { get; private set; }
    public bool PinRetained { get; private set; }
    public float EngineOwnedChannelVolume { get; private set; }
    public bool EngineOwnedChannelMute { get; private set; }
    public float EngineOwnedChannelAudibility { get; private set; }
    public int EngineOwnedLevelChangeCount { get; private set; }

    // Test-double state only: models values a real engine might report after its own temporary
    // processing. Changing them never writes audio and is not evidence of real mixing.
    public void SetEngineOwnedTemporaryLevel(float audibility, bool muted, float channelVolume = 1.0f)
    {
        EngineOwnedChannelVolume = channelVolume;
        EngineOwnedChannelMute = muted;
        EngineOwnedChannelAudibility = audibility;
        EngineOwnedLevelChangeCount++;
    }

    public void RestoreEngineOwnedNormalLevel()
    {
        EngineOwnedChannelVolume = 1.0f;
        EngineOwnedChannelMute = false;
        EngineOwnedChannelAudibility = 1.0f;
        EngineOwnedLevelChangeCount++;
    }

    private MusicEngineLevelObservation SnapshotEngineOwnedLevel()
    {
        return new MusicEngineLevelObservation
        {
            ChannelVolume = EngineOwnedChannelVolume,
            ChannelMute = EngineOwnedChannelMute,
            ChannelAudibility = EngineOwnedChannelAudibility,
        };
    }

    public MusicStartResult StartPlayback()
    {
        StartPlaybackCount++;
        if (Released)
        {
            return MusicStartResult.Failure("fake handle was already released.", false, null);
        }

        if (Activated)
        {
            return MusicStartResult.Failure("fake handle activation was already attempted.", false, this);
        }

        Activated = true;
        Playing = true;
        Backend.Handles.Add(this);
        double actualDuration = Backend.ActualDurationOverrideSeconds ?? Duration;
        return MusicStartResult.Success(this, actualDuration, "fake-owned-group", "test double only");
    }

    public MusicPlaybackObservation Observe()
    {
        ObserveCount++;
        if (ForcedObservation.HasValue)
        {
            return ForcedObservation.Value;
        }

        if (!Playing)
        {
            // Mirrors production: stopped observations never query level getters on a channel
            // that may already be recycled; level is sampled only while playing.
            return MusicPlaybackObservation.Stopped(PositionSeconds);
        }

        if (Backend.ObserveOverride.HasValue)
        {
            return Backend.ObserveOverride.Value;
        }

        return MusicPlaybackObservation.Playing(PositionSeconds, SnapshotEngineOwnedLevel());
    }

    public MusicCleanupResult StopAndRelease()
    {
        StopCount++;

        // Simulated partial ownership: each successful phase is not repeated, and a Failed phase
        // leaves its native/resource state (and the managed asset) physically retained for retry.
        if (!ChannelStopped)
        {
            if (ConsumeFailure("channel"))
            {
                return FailCleanup("fake partial cleanup: channel stop failed; sound, pin and asset retained", true);
            }

            ChannelStopped = true;
            Playing = false;
        }

        if (!SoundReleased)
        {
            if (ConsumeFailure("sound"))
            {
                return FailCleanup("fake partial cleanup: channel stopped, Sound.release failed; sound handle, pin and asset retained", false);
            }

            SoundReleased = true;
            SoundHeld = false;
        }

        if (PinRetained)
        {
            if (ConsumeFailure("pin"))
            {
                return FailCleanup("fake partial cleanup: Sound released, pin free failed; pin and asset retained", false);
            }

            PinRetained = false;
        }

        if (!Disposed)
        {
            if (ConsumeFailure("asset"))
            {
                return FailCleanup("fake partial cleanup: native resources released, managed asset disposal failed", false);
            }

            Disposed = Backend.OwnAssetOnSuccess;
            if (Disposed)
            {
                Request.Asset.Dispose();
            }
        }

        Released = true;
        LastCleanupError = null;
        return MusicCleanupResult.Ok();
    }

    private bool ConsumeFailure(string stage)
    {
        if (string.Equals(FailCleanupOnEveryAttemptStage, stage, StringComparison.Ordinal))
        {
            return true;
        }

        return CleanupFailureStages.Count > 0 && CleanupFailureStages.Peek() == stage && CleanupFailureStages.Dequeue() == stage;
    }

    private MusicCleanupResult FailCleanup(string error, bool couldStillBeAudible)
    {
        LastCleanupError = error;
        return MusicCleanupResult.Failed(error, couldStillBeAudible);
    }
}

internal sealed class FakeStart : IMusicPlaybackStartAttempt
{
    private int _cancelCount;
    private int _callbackInvoked;

    public FakeStart(FakeBackend backend, MusicPlaybackStartRequest request, Action<MusicPlaybackStartToken, MusicStartResult> callback)
    {
        Backend = backend;
        Request = request;
        Callback = callback;
        Token = new MusicPlaybackStartToken(request.BackgroundId, request.Generation);
    }

    public FakeBackend Backend { get; private set; }
    public MusicPlaybackStartRequest Request { get; private set; }
    public Action<MusicPlaybackStartToken, MusicStartResult> Callback { get; private set; }
    public MusicPlaybackStartToken Token { get; private set; }
    public int CancelCount => Volatile.Read(ref _cancelCount);
    public bool CallbackInvoked => Volatile.Read(ref _callbackInvoked) != 0;
    public FakeHandle? PreparedHandle { get; private set; }

    public void Cancel()
    {
        Interlocked.Increment(ref _cancelCount);
    }

    public void CompleteSuccess()
    {
        FakeHandle handle = new FakeHandle(Backend, Request, Request.Asset.MediaInfo.DurationSeconds);
        PreparedHandle = handle;
        Backend.PreparedHandles.Add(handle);
        Invoke(MusicStartResult.Success(handle, handle.Duration, "fake-owned-group", "test double only"));
    }

    public void CompleteFailure(string error = "injected engine preparation failure", bool induced = false)
    {
        Invoke(MusicStartResult.Failure(error, induced));
    }

    private void Invoke(MusicStartResult result)
    {
        if (Interlocked.Exchange(ref _callbackInvoked, 1) != 0)
        {
            if (result.Handle != null)
            {
                result.Handle.StopAndRelease();
            }

            throw new InvalidOperationException("fake async start callback may only complete once.");
        }

        Callback(Token, result);
    }
}

internal sealed class FakeBackend : IMusicPlaybackBackend
{
    public List<MusicPlaybackStartRequest> Starts { get; } = new List<MusicPlaybackStartRequest>();
    public List<FakeStart> StartOperations { get; } = new List<FakeStart>();
    public List<FakeHandle> PreparedHandles { get; } = new List<FakeHandle>();
    public List<FakeHandle> Handles { get; } = new List<FakeHandle>();
    public bool DeferStarts { get; set; }
    public bool OwnAssetOnSuccess { get; set; } = true;
    public string? FailNextError { get; set; }
    public bool FailNextInduced { get; set; }
    public MusicPlaybackObservation? ObserveOverride { get; set; }
    public double? ActualDurationOverrideSeconds { get; set; }
    public bool ThrowOnStart { get; set; }
    public bool KeepAssetOnFailure { get; set; }
    public int FailedStarts { get; private set; }

    public IMusicPlaybackStartAttempt BeginStart(MusicPlaybackStartRequest request, Action<MusicPlaybackStartToken, MusicStartResult> completed)
    {
        Starts.Add(request);
        FakeStart start = new FakeStart(this, request, completed);
        StartOperations.Add(start);
        if (ThrowOnStart)
        {
            ThrowOnStart = false;
            throw new InvalidOperationException("fake backend exploded");
        }

        if (FailNextError != null)
        {
            string error = FailNextError;
            bool induced = FailNextInduced;
            FailNextError = null;
            FailNextInduced = false;
            FailedStarts++;
            if (KeepAssetOnFailure)
            {
                request.Asset.Dispose();
            }

            start.CompleteFailure(error, induced);
            return start;
        }

        if (!DeferStarts)
        {
            start.CompleteSuccess();
        }

        return start;
    }
}

internal sealed class CoordinatorHarness
{
    public CoordinatorHarness(string root, IMusicSuppressionAdapter? suppressionAdapter = null)
    {
        Root = root;
        Coordinator = new MusicCoordinator(Loader, Backend, Clock, Log, Observer, suppressionAdapter);
    }

    public string Root { get; private set; }
    public ControlledClock Clock { get; } = new ControlledClock();
    public RecordingLog Log { get; } = new RecordingLog();
    public RecordingObserver Observer { get; } = new RecordingObserver();
    public FakeLoader Loader { get; } = new FakeLoader();
    public FakeBackend Backend { get; } = new FakeBackend();
    public MusicCoordinator Coordinator { get; private set; }

    public MusicDeclarationRegistration Register(string modId, string name, string fileName, MusicPlayback playback = MusicPlayback.Loop, bool suppress = false)
    {
        string id = modId + "/" + name;
        MusicDeclarationParseResult parsed = MusicDeclarationParseResult.Declared(fileName, playback, suppress);
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(id, modId, Path.Combine(Root, modId), parsed);
        Coordinator.Register(registration);
        return registration;
    }

    public MusicDeclarationRegistration RegisterSilent(string modId, string name)
    {
        string id = modId + "/" + name;
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(id, modId, Path.Combine(Root, modId), MusicDeclarationParseResult.Silent());
        Coordinator.Register(registration);
        return registration;
    }

    public MusicDeclarationRegistration RegisterInvalid(string modId, string name, string error)
    {
        string id = modId + "/" + name;
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(id, modId, Path.Combine(Root, modId), MusicDeclarationParseResult.Invalid(error));
        Coordinator.Register(registration);
        return registration;
    }

    public FakeHandle ActivateAndStart(string id, double duration = 5.0)
    {
        Coordinator.SetActive(id, true);
        FakeLoad load = Loader.Last;
        load.CompleteSuccess(duration);
        Coordinator.Tick();
        return Backend.Handles[Backend.Handles.Count - 1];
    }
}
