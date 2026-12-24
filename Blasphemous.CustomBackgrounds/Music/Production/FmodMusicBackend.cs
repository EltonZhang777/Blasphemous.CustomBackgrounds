using Blasphemous.CustomBackgrounds.Music.Core;
using FMOD;
using FMODUnity;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Blasphemous.CustomBackgrounds.Music.Production;

// Two-phase production backend. The worker allocates the native Sound from memory and pins the
// managed bytes, but never creates an audible channel. The rendered main thread only performs
// the short Studio-bus lookup and paused playSound/unpause commit. FMOD thread-safety beyond
// this documented split has not been device-profiled; all audible control stays on the main thread.
internal sealed class FmodMusicBackend : IMusicPlaybackBackend
{
    internal const string Route = "fmod-lowlevel-playSound->studio:bus:/MUSIC/channelgroup";

    private readonly object _activeGate = new object();
    private FmodMusicHandle _active;
    private string _nextInjectedFailure;

    internal FmodMusicHandle ActiveHandle
    {
        get
        {
            lock (_activeGate)
            {
                return _active;
            }
        }
    }

    internal void SetActive(FmodMusicHandle handle)
    {
        lock (_activeGate)
        {
            _active = handle;
        }
    }

    internal string ScheduleNextStartFailure(string stage)
    {
        if (!string.Equals(stage, "create", StringComparison.Ordinal)
            && !string.Equals(stage, "play", StringComparison.Ordinal))
        {
            return "unsupported induced start failure stage '" + stage + "'; expected 'create' or 'play'.";
        }

        _nextInjectedFailure = stage;
        return null;
    }

    internal string TryInjectPrematureStop()
    {
        FmodMusicHandle active = ActiveHandle;
        if (active == null || active.IsReleased)
        {
            return "no live production playback handle is available for premature_stop.";
        }

        return active.InjectPrematureStop();
    }

    internal string TryInjectHealthError()
    {
        FmodMusicHandle active = ActiveHandle;
        if (active == null || active.IsReleased)
        {
            return "no live production playback handle is available for health_error.";
        }

        return active.InjectNextHealthError();
    }

    // Read-only engine getters for diagnostics in later real-game experiments. Nothing here sets
    // volume, mute, paused, parameters, DSP or routing; the values are raw engine state and do
    // not by themselves prove what reaches the custom channel's audible output.
    internal MusicEngineMixObservation ObserveEngineMixReadOnly()
    {
        MusicEngineMixObservation mix = new MusicEngineMixObservation();
        try
        {
            bool initialized = RuntimeManager.IsInitialized;
            mix.RuntimeInitialized = initialized;
            if (!initialized)
            {
                mix.Error = "the game's initialized FMOD runtime is unavailable.";
                return mix;
            }

            FMOD.Studio.System studio = RuntimeManager.StudioSystem;
            FMOD.Studio.Bus bus;
            RESULT result = studio.getBus("bus:/MUSIC", out bus);
            if (result != RESULT.OK)
            {
                mix.Error = "Studio getBus bus:/MUSIC failed (" + result + ").";
                return mix;
            }

            mix.BusHandlePresent = bus.handle != IntPtr.Zero;
            string path;
            result = bus.getPath(out path);
            if (result == RESULT.OK)
            {
                mix.BusPath = path;
            }
            else
            {
                mix.Error = AppendEngineError(mix.Error, "Studio Bus.getPath failed (" + result + ").");
            }

            float volume;
            float finalVolume;
            result = bus.getVolume(out volume, out finalVolume);
            if (result == RESULT.OK)
            {
                mix.BusVolume = volume;
                mix.BusFinalVolume = finalVolume;
            }
            else
            {
                mix.Error = AppendEngineError(mix.Error, "Studio Bus.getVolume failed (" + result + ").");
            }

            bool flag;
            result = bus.getMute(out flag);
            if (result == RESULT.OK)
            {
                mix.BusMute = flag;
            }
            else
            {
                mix.Error = AppendEngineError(mix.Error, "Studio Bus.getMute failed (" + result + ").");
            }

            result = bus.getPaused(out flag);
            if (result == RESULT.OK)
            {
                mix.BusPaused = flag;
            }
            else
            {
                mix.Error = AppendEngineError(mix.Error, "Studio Bus.getPaused failed (" + result + ").");
            }

            ChannelGroup musicGroup;
            result = bus.getChannelGroup(out musicGroup);
            if (result == RESULT.OK && musicGroup.handle != IntPtr.Zero)
            {
                mix.BusChannelGroupPresent = true;
                float groupVolume;
                result = musicGroup.getVolume(out groupVolume);
                if (result == RESULT.OK)
                {
                    mix.BusChannelGroupVolume = groupVolume;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "music ChannelGroup.getVolume failed (" + result + ").");
                }

                result = musicGroup.getMute(out flag);
                if (result == RESULT.OK)
                {
                    mix.BusChannelGroupMute = flag;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "music ChannelGroup.getMute failed (" + result + ").");
                }

                result = musicGroup.getPaused(out flag);
                if (result == RESULT.OK)
                {
                    mix.BusChannelGroupPaused = flag;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "music ChannelGroup.getPaused failed (" + result + ").");
                }

                float groupAudibility;
                result = musicGroup.getAudibility(out groupAudibility);
                if (result == RESULT.OK)
                {
                    mix.BusChannelGroupAudibility = groupAudibility;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "music ChannelGroup.getAudibility failed (" + result + ").");
                }
            }
            else
            {
                mix.BusChannelGroupPresent = false;
                mix.Error = AppendEngineError(mix.Error, "Studio Bus.getChannelGroup failed (" + result + ").");
            }

            ChannelGroup masterGroup;
            result = RuntimeManager.LowlevelSystem.getMasterChannelGroup(out masterGroup);
            if (result == RESULT.OK && masterGroup.handle != IntPtr.Zero)
            {
                mix.MasterGroupPresent = true;
                float masterVolume;
                result = masterGroup.getVolume(out masterVolume);
                if (result == RESULT.OK)
                {
                    mix.MasterGroupVolume = masterVolume;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "master ChannelGroup.getVolume failed (" + result + ").");
                }

                result = masterGroup.getMute(out flag);
                if (result == RESULT.OK)
                {
                    mix.MasterGroupMute = flag;
                }
                else
                {
                    mix.Error = AppendEngineError(mix.Error, "master ChannelGroup.getMute failed (" + result + ").");
                }
            }
            else
            {
                mix.MasterGroupPresent = false;
                mix.Error = AppendEngineError(mix.Error, "getMasterChannelGroup failed (" + result + ").");
            }
        }
        catch (Exception ex)
        {
            mix.Error = AppendEngineError(mix.Error, "reading engine mix diagnostics threw " + ex.GetType().Name + ": " + ex.Message);
        }

        return mix;
    }

    private static string AppendEngineError(string existing, string error)
    {
        return string.IsNullOrEmpty(existing) ? error : existing + " " + error;
    }

    public IMusicPlaybackStartAttempt BeginStart(MusicPlaybackStartRequest request, Action<MusicPlaybackStartToken, MusicStartResult> completed)
    {
        if (completed == null)
        {
            throw new ArgumentNullException(nameof(completed));
        }

        if (request == null || request.Asset == null)
        {
            return FailImmediately(request, completed, "playback start request has no prepared asset.");
        }

        if (request.Playback != MusicPlayback.Loop && request.Playback != MusicPlayback.Once)
        {
            return FailImmediately(request, completed, "unsupported playback mode.");
        }

        if (!RuntimeManager.IsInitialized)
        {
            return FailImmediately(request, completed, "the game's initialized FMOD runtime is unavailable.");
        }

        FMOD.System lowLevel = RuntimeManager.LowlevelSystem;
        string induced = _nextInjectedFailure;
        _nextInjectedFailure = null;
        FmodStartAttempt attempt = new FmodStartAttempt();
        MusicPlaybackStartToken token = new MusicPlaybackStartToken(request.BackgroundId, request.Generation);
        try
        {
            Thread worker = new Thread(delegate ()
            {
                Stopwatch watch = Stopwatch.StartNew();
                MusicStartResult result;
                try
                {
                    if (attempt.IsCancelled)
                    {
                        result = MusicStartResult.Failure("engine preparation cancelled before native allocation.", false, null, watch.Elapsed.TotalMilliseconds);
                    }
                    else
                    {
                        result = Prepare(request, induced, lowLevel, attempt, watch);
                    }
                }
                catch (Exception ex)
                {
                    result = MusicStartResult.Failure("FMOD native preparation threw " + ex.GetType().Name + ": " + ex.Message, false, null, watch.Elapsed.TotalMilliseconds);
                }

                if (attempt.TryComplete())
                {
                    try
                    {
                        completed(token, result);
                    }
                    catch
                    {
                        // The coordinator callback only enqueues. A telemetry/dispatch sink failure
                        // must not take down this worker or skip the completion bookkeeping.
                    }
                }
            });
            worker.IsBackground = true;
            worker.Name = "CustomBackgrounds.MusicPrepare";
            worker.Start();
            return attempt;
        }
        catch (Exception ex)
        {
            if (attempt.TryComplete())
            {
                SafeComplete(completed, token, MusicStartResult.Failure("could not start native preparation worker: " + ex.Message, false, null, 0.0));
            }

            return attempt;
        }
    }

    private static IMusicPlaybackStartAttempt FailImmediately(MusicPlaybackStartRequest request, Action<MusicPlaybackStartToken, MusicStartResult> completed, string error)
    {
        FmodStartAttempt attempt = new FmodStartAttempt();
        if (attempt.TryComplete())
        {
            SafeComplete(completed, new MusicPlaybackStartToken(request == null ? null : request.BackgroundId, request == null ? 0 : request.Generation), MusicStartResult.Failure(error, false, null, 0.0));
        }

        return attempt;
    }

    private static void SafeComplete(Action<MusicPlaybackStartToken, MusicStartResult> completed, MusicPlaybackStartToken token, MusicStartResult result)
    {
        try
        {
            completed(token, result);
        }
        catch
        {
        }
    }

    // Worker thread only. Only createSound/getLength/pinning touch the prepared Sound. No channel
    // exists yet, so cancellation or a later stale result can never leak audible output.
    private MusicStartResult Prepare(MusicPlaybackStartRequest request, string induced, FMOD.System lowLevel, FmodStartAttempt attempt, Stopwatch watch)
    {
        if (string.Equals(induced, "create", StringComparison.Ordinal))
        {
            return MusicStartResult.Failure("explicit verification fault: induced next create failure.", true, null, watch.Elapsed.TotalMilliseconds);
        }

        byte[] data = request.Asset.Data;
        GCHandle pin = default(GCHandle);
        FmodMusicHandle handle = null;
        try
        {
            pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            handle = new FmodMusicHandle(request, pin, string.Equals(induced, "play", StringComparison.Ordinal));
            handle.SetBackend(this);

            MODE mode = MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE._2D
                | (request.Playback == MusicPlayback.Loop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            CREATESOUNDEXINFO info = new CREATESOUNDEXINFO
            {
                cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                length = (uint)data.Length,
            };
            Sound sound;
            RESULT result = lowLevel.createSound(pin.AddrOfPinnedObject(), mode, ref info, out sound);
            handle.SetSound(sound);
            if (result != RESULT.OK || sound.handle == IntPtr.Zero)
            {
                return FailPrepared(handle, "FMOD createSound failed (" + result + ")", false, watch);
            }

            uint lengthMilliseconds;
            result = sound.getLength(out lengthMilliseconds, TIMEUNIT.MS);
            if (result != RESULT.OK || lengthMilliseconds == 0)
            {
                return FailPrepared(handle, "FMOD Sound.getLength failed or returned zero (" + result + ")", false, watch);
            }

            double durationSeconds = lengthMilliseconds / 1000.0;
            handle.SetDuration(durationSeconds);
            double elapsed = watch.Elapsed.TotalMilliseconds;
            handle.SetPreparationMilliseconds(elapsed);
            return MusicStartResult.Success(handle, durationSeconds, Route,
                "worker prepared OPENMEMORY sample from pinned managed byte[]; loop mode comes from FMOD_LOOP_NORMAL (Loop) or FMOD_LOOP_OFF (Once); main thread will attach/gate the game's studio MUSIC channel group; no gain changes",
                elapsed);
        }
        catch (Exception ex)
        {
            if (handle == null)
            {
                if (pin.IsAllocated)
                {
                    try
                    {
                        pin.Free();
                    }
                    catch (Exception freeError)
                    {
                        return MusicStartResult.Failure("FMOD native preparation threw " + ex.GetType().Name + ": " + ex.Message + "; additional pin free failure: " + freeError.Message, false, null, watch.Elapsed.TotalMilliseconds);
                    }
                }

                return MusicStartResult.Failure("FMOD native preparation threw " + ex.GetType().Name + ": " + ex.Message, false, null, watch.Elapsed.TotalMilliseconds);
            }

            return FailPrepared(handle, "FMOD native preparation threw " + ex.GetType().Name + ": " + ex.Message, false, watch);
        }
    }

    private static MusicStartResult FailPrepared(FmodMusicHandle handle, string error, bool induced, Stopwatch watch)
    {
        double elapsed = watch.Elapsed.TotalMilliseconds;
        handle.SetPreparationMilliseconds(elapsed);
        MusicCleanupResult cleanup = handle.StopAndRelease();
        if (cleanup.IsClean)
        {
            return MusicStartResult.Failure(error + ".", induced, null, elapsed);
        }

        return MusicStartResult.Failure(error + "; cleanup requires retry: " + cleanup.Error, induced, handle, elapsed);
    }

    private sealed class FmodStartAttempt : IMusicPlaybackStartAttempt
    {
        private readonly object _gate = new object();
        private bool _cancelled;
        private bool _completed;

        internal bool IsCancelled
        {
            get
            {
                lock (_gate)
                {
                    return _cancelled;
                }
            }
        }

        public void Cancel()
        {
            lock (_gate)
            {
                _cancelled = true;
            }
        }

        internal bool TryComplete()
        {
            lock (_gate)
            {
                if (_completed)
                {
                    return false;
                }

                _completed = true;
                return true;
            }
        }
    }
}

// Owns the pinned byte[], the native Sound and the optional main-thread channel. Every cleanup
// phase is idempotent and only advances after success; a Failed result leaves later phases and
// the managed asset owned here for the coordinator's retained retry. There is no finalizer.
internal sealed class FmodMusicHandle : IMusicPlaybackHandle
{
    private FmodMusicBackend _backend;
    private readonly PreparedMusicAsset _asset;
    private readonly bool _inducedPlayFailure;
    private Sound _sound;
    private Channel _channel;
    private GCHandle _pin;
    private bool _pinned;
    private bool _channelStopped;
    private bool _soundReleased;
    private bool _released;
    private bool _channelStarted;
    private bool _startInvoked;
    private bool _inducedStop;
    private bool _forcedStopPositionObserved;
    private bool _injectHealthError;
    private double _lastObservedPositionSeconds;
    private double _durationSeconds;
    private double _preparationMilliseconds;

    internal FmodMusicHandle(MusicPlaybackStartRequest request, GCHandle pin, bool inducedPlayFailure)
    {
        _asset = request.Asset;
        _pin = pin;
        _pinned = pin.IsAllocated;
        _inducedPlayFailure = inducedPlayFailure;
        _backend = null;
    }

    internal void SetBackend(FmodMusicBackend backend)
    {
        // Assigned by the worker after construction for the successful commit path only.
        // This field is read on the main thread after the callback/inbox handoff.
        _backend = backend;
    }

    internal bool IsReleased
    {
        get { return _released; }
    }

    internal bool IsByteArrayPinned
    {
        get { return _pinned; }
    }

    internal bool IsPlayingOrActivated
    {
        get { return _channelStarted && !_released; }
    }

    internal void SetSound(Sound sound)
    {
        _sound = sound;
    }

    internal void SetDuration(double durationSeconds)
    {
        _durationSeconds = durationSeconds;
    }

    internal void SetPreparationMilliseconds(double milliseconds)
    {
        _preparationMilliseconds = milliseconds;
    }

    internal string InjectPrematureStop()
    {
        if (_released || !_channelStarted || _channelStopped || _channel.handle == IntPtr.Zero)
        {
            return "the production channel is no longer controllable.";
        }

        bool positionObserved = false;
        uint positionMilliseconds = 0;
        RESULT positionResult = _channel.getPosition(out positionMilliseconds, TIMEUNIT.MS);
        if (positionResult == RESULT.OK)
        {
            positionObserved = true;
            _lastObservedPositionSeconds = positionMilliseconds / 1000.0;
        }

        RESULT result = _channel.stop();
        if (result != RESULT.OK)
        {
            return "FMOD Channel.stop failed during premature_stop injection (" + result + ").";
        }

        _inducedStop = true;
        _forcedStopPositionObserved = positionObserved;
        _channelStopped = true;
        _channel.clearHandle();
        return null;
    }

    internal string InjectNextHealthError()
    {
        if (_released || !_channelStarted || _channelStopped || _channel.handle == IntPtr.Zero)
        {
            return "the production channel is no longer active; health_error requires a live playback handle.";
        }

        _injectHealthError = true;
        return null;
    }

    // Main thread only. The native Sound was allocated on the preparation worker; this method
    // attaches it to a paused channel, then unpauses it only if the handle is still accepted.
    public MusicStartResult StartPlayback()
    {
        if (_released)
        {
            return MusicStartResult.Failure("playback handle was already released before activation.", false, null, _preparationMilliseconds);
        }

        if (_startInvoked)
        {
            return MusicStartResult.Failure("playback activation may only be invoked once for a prepared generation.", false, _released ? null : this, _preparationMilliseconds);
        }

        _startInvoked = true;
        try
        {
            if (!RuntimeManager.IsInitialized)
            {
                return MusicStartResult.Failure("the game's initialized FMOD runtime is unavailable at activation.", false, this, _preparationMilliseconds);
            }

            FMOD.Studio.Bus bus;
            RESULT result = RuntimeManager.StudioSystem.getBus("bus:/MUSIC", out bus);
            if (result != RESULT.OK)
            {
                return MusicStartResult.Failure("game music bus lookup failed (" + result + ").", false, this, _preparationMilliseconds);
            }

            ChannelGroup musicGroup;
            result = bus.getChannelGroup(out musicGroup);
            if (result != RESULT.OK || musicGroup.handle == IntPtr.Zero)
            {
                return MusicStartResult.Failure("game music bus did not provide a channel group (" + result + ").", false, this, _preparationMilliseconds);
            }

            FMOD.System lowLevel = RuntimeManager.LowlevelSystem;
            result = lowLevel.playSound(_sound, musicGroup, true, out _channel);
            if (result != RESULT.OK || _channel.handle == IntPtr.Zero)
            {
                return MusicStartResult.Failure("FMOD playSound into the MUSIC channel group failed (" + result + ").", false, this, _preparationMilliseconds);
            }

            if (_inducedPlayFailure)
            {
                // playSound created a real channel but it is still paused. Returning the handle lets
                // the coordinator exercise immediate stop/release, including partial-failure retry.
                return MusicStartResult.Failure("explicit verification fault: induced next play/start failure after paused channel creation.", true, this, _preparationMilliseconds);
            }

            result = _channel.setPaused(false);
            if (result != RESULT.OK)
            {
                return MusicStartResult.Failure("FMOD Channel.setPaused(false) failed (" + result + ").", false, this, _preparationMilliseconds);
            }

            _channelStarted = true;
            _backend.SetActive(this);
            return MusicStartResult.Success(this, _durationSeconds, FmodMusicBackend.Route,
                "real FMOD low-level channel attached to the game's studio MUSIC channel group; worker createSound gave a silent prepared Sound; only setPaused(false) on the main thread made it audible at position zero; loop flags are FMOD_LOOP_NORMAL (Loop) or FMOD_LOOP_OFF (Once); no gain changes",
                _preparationMilliseconds);
        }
        catch (Exception ex)
        {
            return MusicStartResult.Failure("FMOD activation threw " + ex.GetType().Name + ": " + ex.Message, false, this, _preparationMilliseconds);
        }
    }

    public MusicPlaybackObservation Observe()
    {
        if (_released)
        {
            return MusicPlaybackObservation.Error("FMOD playback was already released; no stopped position can be observed.", _inducedStop);
        }

        if (_inducedStop && _channelStopped)
        {
            if (_forcedStopPositionObserved)
            {
                return MusicPlaybackObservation.Stopped(_lastObservedPositionSeconds, true);
            }

            return MusicPlaybackObservation.Error("FMOD position could not be observed before the induced channel stop; natural completion cannot be inferred.", true);
        }

        try
        {
            if (_injectHealthError)
            {
                _injectHealthError = false;
                return MusicPlaybackObservation.Error("explicit verification fault: induced health observation error.", true);
            }

            if (!_channelStarted || _channel.handle == IntPtr.Zero)
            {
                return MusicPlaybackObservation.Error("FMOD channel is not active; no health or position observation is available.", _inducedStop);
            }

            bool playing;
            RESULT result = _channel.isPlaying(out playing);
            if (result == RESULT.ERR_INVALID_HANDLE)
            {
                // The channel was recycled/stopped by FMOD. Never query or stop this stale handle
                // and never infer a stopped position or duration from the invalid handle.
                _channelStopped = true;
                _channel.clearHandle();
                return MusicPlaybackObservation.Error("FMOD Channel.isPlaying reported an invalid handle; stopped position was not observed.", _inducedStop);
            }

            if (result != RESULT.OK)
            {
                return MusicPlaybackObservation.Error("FMOD Channel.isPlaying failed (" + result + "); stopped position was not observed.", _inducedStop);
            }

            uint positionMilliseconds;
            result = _channel.getPosition(out positionMilliseconds, TIMEUNIT.MS);
            if (result != RESULT.OK)
            {
                return MusicPlaybackObservation.Error("FMOD Channel.getPosition failed (" + result + "); stopped position was not observed.", _inducedStop);
            }

            double position = positionMilliseconds / 1000.0;
            _lastObservedPositionSeconds = position;
            if (playing)
            {
                return MusicPlaybackObservation.Playing(position, ObserveChannelLevelReadOnly());
            }

            _channelStopped = true;
            _channel.clearHandle();
            return MusicPlaybackObservation.Stopped(position, _inducedStop);
        }
        catch (Exception ex)
        {
            return MusicPlaybackObservation.Error("FMOD playback observation threw " + ex.GetType().Name + ": " + ex.Message, _inducedStop);
        }
    }

    // Diagnostic read-only channel getters. Never sets volume, mute, paused, DSP, loop or position.
    // Getter failures are recorded as telemetry only and never change playback health.
    private MusicEngineLevelObservation ObserveChannelLevelReadOnly()
    {
        MusicEngineLevelObservation level = new MusicEngineLevelObservation();
        try
        {
            float volume;
            RESULT result = _channel.getVolume(out volume);
            if (result == RESULT.OK)
            {
                level.ChannelVolume = volume;
            }
            else
            {
                level.Error = "FMOD Channel.getVolume failed (" + result + ").";
            }

            bool mute;
            result = _channel.getMute(out mute);
            if (result == RESULT.OK)
            {
                level.ChannelMute = mute;
            }
            else
            {
                level.Error = AppendLevelError(level.Error, "FMOD Channel.getMute failed (" + result + ").");
            }

            float audibility;
            result = _channel.getAudibility(out audibility);
            if (result == RESULT.OK)
            {
                level.ChannelAudibility = audibility;
            }
            else
            {
                level.Error = AppendLevelError(level.Error, "FMOD Channel.getAudibility failed (" + result + ").");
            }
        }
        catch (Exception ex)
        {
            level.Error = AppendLevelError(level.Error, "reading FMOD Channel diagnostics threw " + ex.GetType().Name + ": " + ex.Message);
        }

        return level;
    }

    private static string AppendLevelError(string existing, string error)
    {
        return string.IsNullOrEmpty(existing) ? error : existing + " " + error;
    }

    public MusicCleanupResult StopAndRelease()
    {
        if (_released)
        {
            return MusicCleanupResult.Ok();
        }

        if (!_channelStopped)
        {
            if (_channel.handle != IntPtr.Zero)
            {
                RESULT stopped = _channel.stop();
                if (stopped != RESULT.OK && stopped != RESULT.ERR_INVALID_HANDLE)
                {
                    return MusicCleanupResult.Failed("FMOD Channel.stop failed (" + stopped + "); Sound and byte[] pin were retained.", true);
                }

                _channel.clearHandle();
            }

            _channelStopped = true;
            _channelStarted = false;
        }

        if (!_soundReleased)
        {
            if (_sound.handle != IntPtr.Zero)
            {
                RESULT released = _sound.release();
                if (released != RESULT.OK)
                {
                    return MusicCleanupResult.Failed("FMOD Sound.release failed (" + released + "); byte[] pin and managed asset were retained.", false);
                }

                _sound.clearHandle();
            }

            _soundReleased = true;
        }

        if (_pinned)
        {
            try
            {
                _pin.Free();
                _pinned = false;
            }
            catch (Exception ex)
            {
                return MusicCleanupResult.Failed("could not free the pinned byte[] handle after Sound.release: " + ex.Message, false);
            }
        }

        try
        {
            _asset.Dispose();
        }
        catch (Exception ex)
        {
            return MusicCleanupResult.Failed("native resources were released, but managed asset disposal failed: " + ex.Message, false);
        }

        _released = true;
        return MusicCleanupResult.Ok();
    }
}
