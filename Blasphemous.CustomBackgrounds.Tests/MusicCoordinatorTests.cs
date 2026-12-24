using System;
using System.IO;
using System.Linq;
using Blasphemous.CustomBackgrounds.Music.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class MusicCoordinatorTests
{
    private static CoordinatorHarness NewHarness()
    {
        return new CoordinatorHarness(Path.Combine(Path.GetTempPath(), "music-slot-no-io-" + Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void Registration_IsMetadataOnly_InvalidLoggedOnceWithIdentity()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration valid = h.Register("author.mod", "valid", "sub\\bg.MP3", MusicPlayback.Once);
        Assert.Equal(MusicDeclarationState.Valid, valid.State);
        Assert.Equal("author.mod/valid", valid.BackgroundId);
        Assert.Equal("sub/bg.MP3", valid.NormalizedRelativePath);
        Assert.Equal(Path.Combine(h.Root, "author.mod", "sub", "bg.MP3"), valid.FullPath);
        Assert.Empty(h.Loader.Loads);
        Assert.Empty(h.Backend.Starts);
        Assert.Empty(h.Log.Diagnostics);

        MusicDeclarationRegistration invalid = h.Register("author.mod", "bad", "../escape.wav");
        Assert.Equal(MusicDeclarationState.Invalid, invalid.State);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal("author.mod/bad", diagnostic.BackgroundId);
        Assert.Equal("declaration", diagnostic.Stage);
        Assert.Contains("escapes", diagnostic.Reason);
        Assert.False(diagnostic.Induced);
        h.Coordinator.Register(invalid);
        h.Coordinator.SetActive(invalid.BackgroundId, true);
        h.Coordinator.SetActive(invalid.BackgroundId, false);
        h.Coordinator.Tick();
        Assert.Single(h.Log.Diagnostics);
        Assert.Empty(h.Loader.Loads);
        Assert.Empty(h.Backend.Starts);
    }

    [Fact]
    public void Loop_StartsFreshAtZero_RepeatedActiveAndTicksDoNotRestart_LeaveStopsImmediately()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(MusicPlayback.Loop, h.Loader.Last.Request.Registration.Playback);
        Assert.Empty(h.Backend.Starts);
        MusicLoadRequest request = h.Loader.Last.Request;
        Assert.Equal(1, request.Generation);
        h.Loader.Last.CompleteSuccess(5.0);
        Assert.Empty(h.Backend.Starts);
        h.Coordinator.Tick();

        FakeHandle handle = Assert.Single(h.Backend.Handles);
        Assert.Same(h.Loader.Last.DeliveredAsset, h.Backend.Starts[0].Asset);
        Assert.Equal(0.0, handle.PositionSeconds);
        Assert.Single(h.Loader.Loads);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(0.0, h.Coordinator.GetSnapshot().ElapsedSeconds);

        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Clock.Advance(0.016);
        handle.PositionSeconds = 0.016;
        h.Coordinator.Tick();
        h.Clock.Advance(6.0);
        handle.PositionSeconds = 1.0; // loop wrap is not a stop or a new load
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts);
        Assert.Equal(0, handle.StopCount);
        Assert.Equal(3, handle.ObserveCount); // initial start tick and both subsequent ticks ran health polls
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Empty(h.Log.Diagnostics);

        h.Coordinator.SetActive(a.BackgroundId, false);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.True(h.Loader.Last.DeliveredAsset!.IsDisposed);
        MusicCoordinatorSnapshot stopped = h.Coordinator.GetSnapshot();
        Assert.Equal("none", stopped.State);
        Assert.Null(stopped.BackgroundId);
        Assert.False(stopped.HasPlaybackHandle);
        Assert.Empty(stopped.ActiveBackgroundIds);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "playback_stopped" && o.Reason == "owner-deactivated" && o.BackgroundId == a.BackgroundId);
        h.Coordinator.Tick();
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Backend.Starts);
    }

    [Fact]
    public void NewOwner_StopsOldImmediately_CancelsOldPending_AndLoadingGapIsSilent()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        FakeHandle old = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(1.2);
        old.PositionSeconds = 1.2;

        h.Coordinator.SetActive(b.BackgroundId, true);
        Assert.Equal(1, old.StopCount);
        Assert.True(old.Released);
        Assert.True(h.Backend.Starts[0].Asset.IsDisposed);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(0, h.Loader.Last.Preparation.CancelCount);
        MusicCoordinatorSnapshot gap = h.Coordinator.GetSnapshot();
        Assert.Equal(b.BackgroundId, gap.BackgroundId);
        Assert.Equal("loading", gap.State);
        Assert.False(gap.HasPlaybackHandle);
        Assert.True(gap.HasPendingPreparation);
        Assert.Equal(2, gap.Generation);
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts); // no bridging of the old track while the new one loads
        Assert.Empty(h.Backend.Handles.Skip(1)); // only the old handle exists during the loading gap
        h.Loader.Last.CompleteSuccess(3.0);
        h.Coordinator.Tick();
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(0.0, h.Backend.Handles.Last().PositionSeconds);
        Assert.Equal(3.0, h.Backend.Handles.Last().Duration);
        Assert.Equal(2, h.Backend.Handles.Last().Request.Generation);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
    }

    [Fact]
    public void ReplacingPendingLoad_CancelsPreparation_AndStaleCompletionIsDisposedWithoutStart()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.wav", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad oldLoad = h.Loader.Last;
        h.Coordinator.SetActive(b.BackgroundId, true);
        Assert.Equal(1, oldLoad.Preparation.CancelCount);
        Assert.Equal(2, h.Loader.Loads.Count);
        oldLoad.CompleteSuccess(2.0);
        h.Coordinator.Tick();
        Assert.True(oldLoad.DeliveredAsset!.IsDisposed);
        Assert.Empty(h.Backend.Starts);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        Assert.Equal(b.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "stale_result_discarded" && o.BackgroundId == a.BackgroundId && o.Generation == 1);
        Assert.Empty(h.Log.Diagnostics);
        h.Loader.Last.CompleteSuccess(1.0);
        h.Coordinator.Tick();
        FakeHandle only = Assert.Single(h.Backend.Handles);
        Assert.Equal(b.BackgroundId, only.Request.BackgroundId);
        Assert.Equal(2, only.Request.Generation);
    }

    [Fact]
    public void NonOwnerDeparture_DoesNotAffectPlayingOwner_ThenOwnerLeavesAndPromotesRecentValidFromZero()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration olderA = h.Register("m", "older", "older.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration silent = h.RegisterSilent("m", "silent");
        MusicDeclarationRegistration ownerB = h.Register("m", "owner", "owner.wav", MusicPlayback.Loop);
        MusicDeclarationRegistration invalid = h.RegisterInvalid("m", "invalid", "unsupported test declaration");
        FakeHandle firstA = h.ActivateAndStart(olderA.BackgroundId, 8.0);
        h.Coordinator.SetActive(silent.BackgroundId, true); // silent is deliberately not an owner
        Assert.Equal(0, firstA.StopCount);
        Assert.Single(h.Backend.Starts);
        h.Coordinator.SetActive(ownerB.BackgroundId, true);
        Assert.Equal(1, firstA.StopCount);
        h.Coordinator.SetActive(invalid.BackgroundId, true); // invalid does not supersede a valid owner
        h.Loader.Last.CompleteSuccess(4.0);
        h.Coordinator.Tick();
        FakeHandle ownerHandle = h.Backend.Handles.Last();
        Assert.Equal(ownerB.BackgroundId, ownerHandle.Request.BackgroundId);
        h.Clock.Advance(1.4);
        ownerHandle.PositionSeconds = 1.4;
        h.Coordinator.Tick();

        h.Coordinator.SetActive(olderA.BackgroundId, false);
        h.Coordinator.Tick();
        Assert.Equal(0, ownerHandle.StopCount);
        Assert.Same(ownerHandle, h.Backend.Handles.Last());
        Assert.Equal(ownerB.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        h.Coordinator.SetActive(olderA.BackgroundId, true);
        Assert.Equal(1, ownerHandle.StopCount); // re-activating an older displayed layer makes it newest
        MusicCoordinatorSnapshot loadingA = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", loadingA.State);
        Assert.Equal(olderA.BackgroundId, loadingA.BackgroundId);
        Assert.Null(loadingA.ElapsedSeconds);

        h.Coordinator.SetActive(silent.BackgroundId, false);
        h.Coordinator.SetActive(invalid.BackgroundId, false);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        Assert.Equal(olderA.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        FakeLoad reactivatedA = h.Loader.Last;
        Assert.Equal(olderA.BackgroundId, reactivatedA.Request.BackgroundId);
        Assert.True(reactivatedA.Request.Generation > 2);
        reactivatedA.CompleteSuccess(8.0);
        h.Coordinator.Tick();
        FakeHandle freshA = h.Backend.Handles.Last();
        Assert.Equal(olderA.BackgroundId, freshA.Request.BackgroundId);
        Assert.Equal(0.0, freshA.PositionSeconds);
        Assert.NotSame(firstA, freshA);
        Assert.NotSame(firstA.Request.Asset, freshA.Request.Asset);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        h.Clock.Advance(2.0);
        freshA.PositionSeconds = 2.0;
        h.Coordinator.Tick();

        // Only B remains active after A leaves: promote it through a new load from zero.
        h.Coordinator.SetActive(olderA.BackgroundId, false);
        Assert.Equal(1, freshA.StopCount);
        FakeLoad promotedB = h.Loader.Last;
        Assert.Equal(ownerB.BackgroundId, promotedB.Request.BackgroundId);
        Assert.True(promotedB.Request.Generation > reactivatedA.Request.Generation);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        promotedB.CompleteSuccess(4.0);
        h.Coordinator.Tick();
        FakeHandle freshB = h.Backend.Handles.Last();
        Assert.Equal(ownerB.BackgroundId, freshB.Request.BackgroundId);
        Assert.NotSame(ownerHandle, freshB);
        Assert.Equal(0.0, freshB.PositionSeconds);
        Assert.Equal(0.0, h.Coordinator.GetSnapshot().ElapsedSeconds);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
    }

    [Fact]
    public void OwnerDepartedWhileLoading_CancelsPending_AndPromotesNextCandidateFresh()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        FakeHandle old = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Coordinator.SetActive(b.BackgroundId, true);
        FakeLoad pendingB = h.Loader.Last;
        Assert.Equal(1, old.StopCount);
        h.Coordinator.SetActive(b.BackgroundId, false);
        Assert.Equal(1, pendingB.Preparation.CancelCount);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.True(h.Loader.Last.Request.Generation > pendingB.Request.Generation);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        pendingB.CompleteSuccess(3.0);
        h.Coordinator.Tick();
        Assert.True(pendingB.DeliveredAsset!.IsDisposed);
        Assert.Empty(h.Backend.Starts.Where(x => x.BackgroundId == b.BackgroundId));
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle freshA = h.Backend.Handles.Last();
        Assert.Equal(a.BackgroundId, freshA.Request.BackgroundId);
        Assert.Equal(0.0, freshA.PositionSeconds);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
    }

    [Fact]
    public void Reentry_AfterLeave_IsFreshGenerationAndZeroPosition()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle first = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(3.5);
        first.PositionSeconds = 3.5;
        h.Coordinator.Tick();
        h.Coordinator.SetActive(a.BackgroundId, false);
        Assert.Equal(1, first.StopCount);
        Assert.True(first.Request.Asset.IsDisposed);
        int loadsBefore = h.Loader.Loads.Count;
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad again = h.Loader.Last;
        Assert.Equal(loadsBefore + 1, h.Loader.Loads.Count);
        Assert.Equal(2, again.Request.Generation);
        again.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle fresh = h.Backend.Handles.Last();
        Assert.Equal(0.0, fresh.PositionSeconds);
        Assert.Equal(0.0, h.Coordinator.GetSnapshot().ElapsedSeconds);
        Assert.NotSame(first.Request.Asset, fresh.Request.Asset);
        Assert.False(fresh.Request.Asset.IsDisposed);
        Assert.Equal(1, first.StopCount);
    }

    [Fact]
    public void StaleFailure_AndSameGenerationWrongBackgroundToken_AreIgnoredAndDisposed()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.wav", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad loadA = h.Loader.Last;
        h.Coordinator.SetActive(b.BackgroundId, true);
        loadA.CompleteFailure("old cancellation failure");
        h.Coordinator.Tick();
        Assert.Empty(h.Log.Diagnostics);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        Assert.Equal(b.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);

        FakeLoad loadB = h.Loader.Last;
        MusicAssetResult wrongIdResult = MusicAssetResult.Failure("wrong id should also dispose bytes", 1.0, new PreparedMusicAsset(new byte[] { 1, 2 }, new MusicMediaInfo { DurationSeconds = 1.0 }));
        PreparedMusicAsset wrongAsset = wrongIdResult.Asset;
        loadB.Callback(new MusicLoadAttemptToken("other/background", loadB.Request.Generation), wrongIdResult);
        h.Coordinator.Tick();
        Assert.True(wrongAsset.IsDisposed);
        Assert.Empty(h.Log.Diagnostics);
        Assert.Empty(h.Backend.Starts);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        loadB.CompleteSuccess(2.0);
        h.Coordinator.Tick();
        Assert.Equal(b.BackgroundId, Assert.Single(h.Backend.Handles).Request.BackgroundId);
    }

    [Fact]
    public void LateSuccessAndFailureResults_AreDisposedOnce_AndCannotAffectNewGeneration()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad oldLoad = h.Loader.Last;
        h.Coordinator.SetActive(b.BackgroundId, true);
        MusicAssetResult failedWithBytes = oldLoad.CompleteFailureWithAsset("cancelled validation failure");
        PreparedMusicAsset lateAsset = failedWithBytes.Asset;
        h.Coordinator.Tick();
        Assert.True(lateAsset.IsDisposed);
        Assert.Empty(h.Log.Diagnostics);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);

        MusicAssetResult lateSuccess = MusicAssetResult.Success(new PreparedMusicAsset(new byte[] { 5, 6 }, new MusicMediaInfo { DurationSeconds = 2.0 }), 7.0);
        PreparedMusicAsset lateSuccessAsset = lateSuccess.Asset;
        oldLoad.Callback(oldLoad.Token, lateSuccess);
        h.Coordinator.Tick();
        Assert.True(lateSuccessAsset.IsDisposed);
        Assert.Empty(h.Backend.Starts);
        Assert.Equal(2, h.Observer.Observations.Count(o => o.Kind == "stale_result_discarded"));
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        h.Loader.Last.CompleteSuccess(2.0);
        h.Coordinator.Tick();
        FakeHandle started = Assert.Single(h.Backend.Handles);
        Assert.False(started.Request.Asset.IsDisposed);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Fact]
    public void LoadFailure_RetiresOnlyFailedInterval_FallsBackOnce_AndNeverRetriesRetiredWhileActive()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.wav", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Loader.Last.CompleteFailure("corrupt bytes reported by worker");
        h.Coordinator.Tick();
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(b.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("asset", diagnostic.Stage);
        Assert.Equal("corrupt bytes reported by worker", diagnostic.Reason);
        Assert.False(diagnostic.Induced);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Equal(3, h.Loader.Last.Request.Generation);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        Assert.Equal(3, h.Loader.Loads.Count); // A once, B once, and one fresh fallback load for A
        h.Clock.Advance(10.0);
        h.Coordinator.Tick();
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Empty(h.Backend.Starts);
        h.Loader.Last.CompleteFailure("fallback also fails");
        h.Coordinator.Tick();
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Equal(a.BackgroundId, h.Log.Diagnostics[1].BackgroundId);
        MusicCoordinatorSnapshot none = h.Coordinator.GetSnapshot();
        Assert.Equal("none", none.State);
        Assert.Null(none.BackgroundId);
        Assert.Equal(2, none.ActiveBackgroundIds.Length); // both records may remain active, but both intervals are retired
        h.Clock.Advance(10.0);
        h.Coordinator.Tick();
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Empty(h.Backend.Starts);
        Assert.Equal(2, h.Log.Diagnostics.Count);
    }

    [Fact]
    public void BackendFailure_DisposesAsset_RetiresInterval_AndFallsBackFreshAtMostOnce()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Backend.FailNextError = "FMOD createSound failed";
        h.Backend.FailNextInduced = true;
        FakeLoad failedB = h.Loader.Last;
        failedB.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(b.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("start", diagnostic.Stage);
        Assert.Equal("FMOD createSound failed", diagnostic.Reason);
        Assert.True(diagnostic.Induced);
        Assert.True(failedB.DeliveredAsset!.IsDisposed);
        Assert.Equal(1, h.Backend.FailedStarts);
        Assert.Empty(h.Backend.Handles);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.NotSame(failedB, h.Loader.Last);
        Assert.True(h.Coordinator.GetSnapshot().HasPendingPreparation);
        Assert.True(h.Coordinator.GetSnapshot().EngineMilliseconds >= 0.0);
        MusicObservation failedObservation = Assert.Single(h.Observer.Observations, o => o.Kind == "load_failed");
        Assert.Equal(b.BackgroundId, failedObservation.BackgroundId);
        Assert.Equal("start", failedObservation.Stage);
        Assert.True(failedObservation.Induced);
        Assert.False(failedObservation.Success);

        h.Loader.Last.CompleteSuccess(4.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);
        Assert.Equal(a.BackgroundId, handle.Request.BackgroundId);
        Assert.Equal(0.0, handle.PositionSeconds);
        h.Clock.Advance(1.0);
        handle.PositionSeconds = 1.0;
        h.Coordinator.Tick();
        Assert.Equal(2, h.Backend.Starts.Count); // one failed B, one healthy A; no B retry
        Assert.Single(h.Log.Diagnostics);
    }

    [Fact]
    public void BackendThrow_IsContainedAsSoftFailure_NotEscapingFrame()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Backend.ThrowOnStart = true;
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick(); // must not throw through the game frame
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("start", diagnostic.Stage);
        Assert.Contains("InvalidOperationException", diagnostic.Reason);
        Assert.True(h.Loader.Last.DeliveredAsset!.IsDisposed);
        Assert.Null(h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        h.Coordinator.Tick();
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Loader.Loads);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidBackendDuration_IsCleanedUpAndRetired(double reportedDuration)
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Backend.ActualDurationOverrideSeconds = reportedDuration;
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle stray = Assert.Single(h.Backend.Handles);
        Assert.Equal(1, stray.StopCount);
        Assert.True(stray.Released);
        Assert.True(stray.Disposed);
        Assert.True(h.Loader.Last.DeliveredAsset!.IsDisposed);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("start", diagnostic.Stage);
        Assert.Contains("duration", diagnostic.Reason);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        h.Coordinator.Tick();
        Assert.Equal(1, stray.StopCount);
        Assert.Single(h.Loader.Loads);
    }

    [Fact]
    public void LoopUnexpectedStop_RetiresInterval_CleansUp_AndFallsBackOnlyOnce()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle bHandle = h.Backend.Handles.Last();
        h.Clock.Advance(1.0);
        bHandle.PositionSeconds = 1.0;
        h.Coordinator.Tick();
        Assert.Equal(0, bHandle.StopCount);
        Assert.Empty(h.Log.Diagnostics);

        h.Backend.ObserveOverride = MusicPlaybackObservation.Stopped(1.1, true);
        h.Coordinator.Tick();
        Assert.Equal(1, bHandle.StopCount);
        Assert.True(bHandle.Released);
        Assert.True(bHandle.Disposed);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(b.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("playback", diagnostic.Stage);
        Assert.Contains("Loop playback stopped unexpectedly", diagnostic.Reason);
        Assert.True(diagnostic.Induced);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.True(h.Loader.Last.Request.Generation > bHandle.Request.Generation);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        h.Backend.ObserveOverride = null;

        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle aHandle = h.Backend.Handles.Last();
        Assert.Equal(a.BackgroundId, aHandle.Request.BackgroundId);
        Assert.Equal(0.0, aHandle.PositionSeconds);
        int startsAfterFallback = h.Backend.Starts.Count;
        h.Clock.Advance(1.0);
        aHandle.PositionSeconds = 1.0;
        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Equal(startsAfterFallback, h.Backend.Starts.Count);
        Assert.Equal(1, bHandle.StopCount);
        Assert.Single(h.Log.Diagnostics);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
    }

    [Theory]
    [InlineData("last-error")]
    [InlineData("position-error")]
    [InlineData("position-negative")]
    [InlineData("position-nan")]
    [InlineData("position-infinity")]
    [InlineData("once-position-too-far")]
    [InlineData("once-position-regression")]
    [InlineData("once-still-playing-after-duration")]
    [InlineData("once-stopped-early-position")]
    [InlineData("once-stopped-early-clock")]
    public void HealthFailure_RetiresAndReleasesImmediately(string mode)
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", mode.StartsWith("once", StringComparison.Ordinal) ? MusicPlayback.Once : MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(0.5);
        handle.PositionSeconds = 0.5;
        h.Coordinator.Tick();
        if (mode == "once-position-regression")
        {
            h.Clock.Advance(0.2);
            handle.PositionSeconds = 0.8;
            h.Coordinator.Tick();
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(0.6);
        }
        else if (mode == "last-error")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Error("device lost", true);
        }
        else if (mode == "position-error")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Error("bad timestamp");
        }
        else if (mode == "position-negative")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(-0.5);
        }
        else if (mode == "position-nan")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(double.NaN);
        }
        else if (mode == "position-infinity")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(double.PositiveInfinity);
        }
        else if (mode == "once-position-too-far")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(5.3);
        }
        else if (mode == "once-still-playing-after-duration")
        {
            h.Clock.Advance(5.0);
            h.Backend.ObserveOverride = MusicPlaybackObservation.Playing(4.8);
        }
        else if (mode == "once-stopped-early-position")
        {
            h.Clock.Advance(4.5);
            h.Backend.ObserveOverride = MusicPlaybackObservation.Stopped(3.0);
        }
        else if (mode == "once-stopped-early-clock")
        {
            h.Backend.ObserveOverride = MusicPlaybackObservation.Stopped(5.0);
        }

        h.Coordinator.Tick();
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.True(handle.Disposed);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("playback", diagnostic.Stage);
        MusicObservation failed = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_failed");
        Assert.False(failed.Success);
        Assert.Equal(diagnostic.Reason, failed.Reason);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        Assert.Null(h.Coordinator.GetSnapshot().BackgroundId);
        int starts = h.Backend.Starts.Count;
        h.Clock.Advance(10.0);
        h.Coordinator.Tick();
        Assert.Equal(starts, h.Backend.Starts.Count);
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Log.Diagnostics);
    }

    [Theory]
    [InlineData(5.0, 5.0)]
    [InlineData(4.91, 5.0)]
    [InlineData(5.05, 4.95)]
    [InlineData(4.93, 4.93)]
    public void Once_NaturalCompletionWithinTolerance_IsSilentRetainedOwner_NotFailureOrFallback(double elapsed, double position)
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad onceLoad = h.Loader.Last;
        onceLoad.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);
        h.Clock.Advance(elapsed);
        handle.Playing = false;
        handle.PositionSeconds = position;
        h.Coordinator.Tick();
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.True(onceLoad.DeliveredAsset!.IsDisposed);
        Assert.Empty(h.Log.Diagnostics);
        MusicObservation natural = Assert.Single(h.Observer.Observations, o => o.Kind == "natural_completed");
        Assert.Equal(a.BackgroundId, natural.BackgroundId);
        Assert.Equal("completed-silent-owner-retained", natural.State);
        Assert.Equal(elapsed, natural.ElapsedSeconds);
        Assert.Equal(position, natural.PositionSeconds);
        MusicCoordinatorSnapshot done = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", done.State);
        Assert.Equal(a.BackgroundId, done.BackgroundId);
        Assert.False(done.HasPlaybackHandle);
        Assert.False(done.HasPendingPreparation);
        Assert.Equal(5.0, done.DurationSeconds);
        Assert.Equal(elapsed, done.ElapsedSeconds);
        Assert.Equal(position, done.PositionSeconds);
        h.Clock.Advance(20.0);
        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Single(h.Observer.Observations, o => o.Kind == "natural_completed");
        Assert.Empty(h.Log.Diagnostics);
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
    }

    [Fact]
    public void Once_InducedStopInsideCompletionTolerance_IsStillAnInducedRuntimeFailure()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad load = h.Loader.Last;
        load.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);

        // Both timing gates would pass for an organic stop here. Explicit inducement must not be
        // laundered into natural completion merely because the injected stop happened near the end.
        h.Clock.Advance(4.98);
        handle.ForcedObservation = MusicPlaybackObservation.Stopped(4.98, induced: true);
        h.Coordinator.Tick();

        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.True(load.DeliveredAsset!.IsDisposed);
        Assert.Empty(h.Observer.Observations.Where(o => o.Kind == "natural_completed"));
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("playback", diagnostic.Stage);
        Assert.True(diagnostic.Induced);
        MusicObservation failed = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_failed");
        Assert.True(failed.Induced);
        Assert.False(failed.Success);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Single(h.Log.Diagnostics);
    }

    [Fact]
    public void Once_ClockAloneDoesNotComplete_ObservedStopIsRequired()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(5.0);
        handle.PositionSeconds = 5.0;
        h.Coordinator.Tick();
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(0, handle.StopCount);
        Assert.True(handle.ReleasedOrOwnedStill());
        Assert.Empty(h.Log.Diagnostics);
        Assert.Empty(h.Observer.Observations.Where(o => o.Kind == "natural_completed"));
    }

    [Fact]
    public void NaturalOnce_DoesNotFallbackUntilOwnerLeaves_ThenFallsBackToOlderCandidateAtZero()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration older = h.Register("m", "older", "older.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration once = h.Register("m", "once", "once.wav", MusicPlayback.Once);
        h.Coordinator.SetActive(older.BackgroundId, true);
        FakeLoad cancelledOlder = h.Loader.Last;
        h.Coordinator.SetActive(once.BackgroundId, true);
        Assert.Equal(1, cancelledOlder.Preparation.CancelCount);
        cancelledOlder.CompleteSuccess(4.0); // stale completion must be disposed, not played
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        Assert.True(cancelledOlder.DeliveredAsset!.IsDisposed);
        FakeHandle onceHandle = Assert.Single(h.Backend.Handles);
        Assert.Equal(once.BackgroundId, onceHandle.Request.BackgroundId);
        h.Clock.Advance(5.1);
        onceHandle.Playing = false;
        onceHandle.PositionSeconds = 5.1;
        h.Coordinator.Tick();
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Empty(h.Log.Diagnostics);

        h.Coordinator.SetActive(once.BackgroundId, false);
        Assert.Equal("loading", h.Coordinator.GetSnapshot().State);
        Assert.Equal(older.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Equal(3, h.Loader.Loads.Count);
        h.Loader.Last.CompleteSuccess(4.0);
        h.Coordinator.Tick();
        FakeHandle promoted = h.Backend.Handles.Last();
        Assert.Equal(older.BackgroundId, promoted.Request.BackgroundId);
        Assert.Equal(0.0, promoted.PositionSeconds);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(1, onceHandle.StopCount);
    }

    [Fact]
    public void PauseAndFocusNotifications_NeverStopOrRestartOrReload()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(1.25);
        handle.PositionSeconds = 1.25;
        h.Coordinator.NotifyPause(true);
        h.Coordinator.NotifyFocus(false);
        h.Coordinator.Tick();
        h.Coordinator.NotifyPause(false);
        h.Coordinator.NotifyFocus(true);
        h.Coordinator.NotifyPause(true);
        h.Coordinator.NotifyPause(true);
        h.Coordinator.Tick();
        Assert.Same(handle, Assert.Single(h.Backend.Handles));
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(0, handle.StopCount);
        Assert.Equal(1.25, h.Coordinator.GetSnapshot().PositionSeconds);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Fact]
    public void PolicyGate_RequestTrue_IsPermissionOnly_NeverApplied_ClosedOnStopOrFailure()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);
        Assert.True(requested.SuppressVanillaMusic);
        h.Coordinator.SetActive(requested.BackgroundId, true);
        MusicObservation loadingGate = h.Observer.Observations.Last(o => o.Kind == "suppression_gate");
        Assert.False(loadingGate.SuppressionPermitted);
        Assert.False(loadingGate.SuppressionApplied);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        MusicObservation openGate = h.Observer.Observations.Last(o => o.Kind == "suppression_gate");
        Assert.Equal(requested.BackgroundId, openGate.BackgroundId);
        Assert.True(openGate.SuppressionRequested);
        Assert.True(openGate.SuppressionPermitted);
        Assert.False(openGate.SuppressionApplied);
        Assert.Equal("permitted-policy-only", openGate.State);
        h.Coordinator.SetActive(requested.BackgroundId, false);
        MusicObservation closedGate = h.Observer.Observations.Last(o => o.Kind == "suppression_gate");
        Assert.Equal(requested.BackgroundId, closedGate.BackgroundId);
        Assert.True(closedGate.SuppressionRequested);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Equal(1, handle.StopCount);
        Assert.All(h.Observer.Observations, o => Assert.NotEqual(true, o.SuppressionApplied));
    }

    [Fact]
    public void PolicyGate_FailureBeforeStartAndOmittedFalse_HoldNoPermission_StayAppliedFalse()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);
        MusicDeclarationRegistration coexist = h.Register("m", "coexist", "co.wav", MusicPlayback.Loop);
        h.Coordinator.SetActive(requested.BackgroundId, true);
        h.Backend.FailNextError = "injected start failure";
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        // The next eligible candidate is rolled back to the same requested entry? No: failure retires it.
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        h.Coordinator.SetActive(requested.BackgroundId, false);
        h.Coordinator.SetActive(coexist.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        MusicObservation gate = h.Observer.Observations.Last(o => o.Kind == "suppression_gate" && o.BackgroundId == coexist.BackgroundId);
        Assert.False(gate.SuppressionRequested);
        Assert.False(gate.SuppressionPermitted);
        Assert.False(gate.SuppressionApplied);
        Assert.All(h.Observer.Observations, o => Assert.NotEqual(true, o.SuppressionApplied));
        h.Coordinator.SetActive(coexist.BackgroundId, false);
    }

    [Fact]
    public void Shutdown_ActiveOwner_IsImmediateIdempotent_AndPreventsAllLaterWork()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(0.7);
        handle.PositionSeconds = 0.7;
        h.Coordinator.Tick();
        h.Coordinator.Shutdown();
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.True(handle.Disposed);
        MusicCoordinatorSnapshot snap = h.Coordinator.GetSnapshot();
        Assert.True(snap.Shutdown);
        Assert.Equal("none", snap.State);
        Assert.False(snap.HasPlaybackHandle);
        Assert.False(snap.HasPendingPreparation);
        Assert.Empty(snap.ActiveBackgroundIds);
        h.Coordinator.Shutdown();
        h.Coordinator.Tick();
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Coordinator.NotifyPause(true);
        h.Coordinator.Tick();
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Empty(h.Log.Diagnostics);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == true);
    }

    [Fact]
    public void Shutdown_PendingOwner_CancelsPreparation_DisposesQueuedAndLateResults_WithoutStart()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        FakeLoad load = h.Loader.Last;
        load.CompleteSuccess(3.0); // queued on worker/main inbox, not yet ticked
        PreparedMusicAsset queued = load.DeliveredAsset!;
        Assert.False(queued.IsDisposed);
        h.Coordinator.Shutdown();
        Assert.Equal(1, load.Preparation.CancelCount);
        Assert.True(queued.IsDisposed);
        MusicAssetResult late = MusicAssetResult.Success(new PreparedMusicAsset(new byte[] { 1, 2 }, new MusicMediaInfo { DurationSeconds = 1.0 }), 1.0);
        PreparedMusicAsset lateAsset = late.Asset;
        load.Callback(load.Token, late);
        Assert.True(lateAsset.IsDisposed);
        h.Coordinator.Tick();
        h.Coordinator.Shutdown();
        Assert.Empty(h.Backend.Starts);
        Assert.True(h.Coordinator.GetSnapshot().Shutdown);
        Assert.Empty(h.Log.Diagnostics);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
    }

    [Fact]
    public void Shutdown_CompletedOnce_HasNoHandleToStop_AndStillMarksShutdown()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Once);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 1.0);
        h.Clock.Advance(1.0);
        handle.Playing = false;
        handle.PositionSeconds = 1.0;
        h.Coordinator.Tick();
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        h.Coordinator.Shutdown();
        Assert.Equal(1, handle.StopCount);
        Assert.True(h.Coordinator.GetSnapshot().Shutdown);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "shutdown" && o.Reason == "pending-or-completed");
        Assert.Empty(h.Log.Diagnostics);
    }

    [Fact]
    public void CleanupFailure_RetainsPhysicalResources_AndRetriesSilentlyUntilEveryPhaseSucceeds()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        handle.CleanupFailureStages.Enqueue("channel");
        handle.CleanupFailureStages.Enqueue("sound");
        handle.CleanupFailureStages.Enqueue("pin");
        handle.CleanupFailureStages.Enqueue("asset");
        h.Coordinator.SetActive(a.BackgroundId, false);

        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("cleanup", diagnostic.Stage);
        Assert.Contains("channel stop failed", diagnostic.Reason);
        Assert.Equal(1, handle.StopCount);
        Assert.False(handle.Released);
        Assert.False(handle.ChannelStopped);
        Assert.True(handle.SoundHeld);
        Assert.True(handle.PinRetained);
        Assert.False(handle.Disposed);
        Assert.False(handle.Request.Asset.IsDisposed);
        MusicObservation cleanup = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.Equal(a.BackgroundId, cleanup.BackgroundId);
        Assert.Equal("cleanup", cleanup.Stage);
        MusicCoordinatorSnapshot retained = h.Coordinator.GetSnapshot();
        Assert.Equal(1, retained.RetainedCleanupCount);
        Assert.True(retained.HasRetainedCleanup);
        Assert.False(retained.HasPlaybackHandle);

        h.Coordinator.Tick();
        Assert.Equal(2, handle.StopCount);
        Assert.True(handle.ChannelStopped);
        Assert.False(handle.Playing);
        Assert.False(handle.SoundReleased);
        Assert.True(handle.SoundHeld);
        Assert.True(handle.PinRetained);
        Assert.False(handle.Released);
        Assert.False(handle.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);

        h.Coordinator.Tick();
        Assert.Equal(3, handle.StopCount);
        Assert.True(handle.SoundReleased);
        Assert.False(handle.SoundHeld);
        Assert.True(handle.PinRetained);
        Assert.False(handle.Disposed);
        Assert.False(handle.Released);
        Assert.False(handle.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);

        h.Coordinator.Tick();
        Assert.Equal(4, handle.StopCount);
        Assert.False(handle.PinRetained);
        Assert.False(handle.Disposed);
        Assert.False(handle.Released);
        Assert.False(handle.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);

        h.Coordinator.Tick();
        Assert.Equal(5, handle.StopCount);
        Assert.True(handle.Disposed);
        Assert.True(handle.Released);
        Assert.True(handle.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot clean = h.Coordinator.GetSnapshot();
        Assert.Equal(0, clean.RetainedCleanupCount);
        Assert.False(clean.HasRetainedCleanup);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        MusicObservation retry = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(a.BackgroundId, retry.BackgroundId);
        Assert.Equal("released", retry.State);

        h.Coordinator.Tick();
        h.Coordinator.Shutdown();
        Assert.Equal(5, handle.StopCount);
        Assert.Single(h.Log.Diagnostics);
    }

    [Fact]
    public void Shutdown_RetriesPreviouslyRetainedCleanup_AndIsIdempotentAfterPartialFailure()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        handle.CleanupFailureStages.Enqueue("sound");
        handle.CleanupFailureStages.Enqueue("pin");
        h.Coordinator.SetActive(a.BackgroundId, false);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.ChannelStopped);
        Assert.False(handle.SoundReleased);
        Assert.True(handle.SoundHeld);
        Assert.True(handle.PinRetained);
        Assert.False(handle.Disposed);
        Assert.False(handle.Released);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("cleanup", diagnostic.Stage);
        Assert.Contains("Sound.release failed", diagnostic.Reason);

        h.Coordinator.Shutdown();
        Assert.Equal(2, handle.StopCount);
        Assert.True(handle.SoundReleased);
        Assert.False(handle.SoundHeld);
        Assert.True(handle.PinRetained);
        Assert.False(handle.Disposed);
        Assert.False(handle.Released);
        Assert.False(handle.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot first = h.Coordinator.GetSnapshot();
        Assert.True(first.Shutdown);
        Assert.Equal(1, first.RetainedCleanupCount);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == false);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");

        h.Coordinator.Shutdown();
        Assert.Equal(3, handle.StopCount);
        Assert.False(handle.PinRetained);
        Assert.True(handle.Disposed);
        Assert.True(handle.Released);
        Assert.True(handle.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot second = h.Coordinator.GetSnapshot();
        Assert.True(second.Shutdown);
        Assert.Equal(0, second.RetainedCleanupCount);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == true);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        h.Coordinator.Shutdown();
        Assert.Equal(3, handle.StopCount);
    }

    [Fact]
    public void DeferredNativePreparation_RemainsSilentUntilMainThreadTickAcceptsAndStartsOnce()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();

        FakeStart operation = Assert.Single(h.Backend.StartOperations);
        Assert.False(operation.CallbackInvoked);
        Assert.Null(operation.PreparedHandle);
        MusicCoordinatorSnapshot preparing = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", preparing.State);
        Assert.True(preparing.HasPendingStart);
        Assert.False(preparing.HasPlaybackHandle);
        Assert.Empty(h.Backend.Handles);
        Assert.Empty(h.Backend.PreparedHandles);
        Assert.Contains(h.Observer.Observations, o => o.Kind == "asset_prepared" && o.Generation == 1);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.Empty(h.Log.Diagnostics);

        operation.CompleteSuccess();
        FakeHandle prepared = Assert.IsType<FakeHandle>(operation.PreparedHandle);
        Assert.True(operation.CallbackInvoked);
        Assert.False(prepared.Activated);
        Assert.False(prepared.Playing);
        Assert.Equal(0, prepared.StartPlaybackCount);
        Assert.False(prepared.Released);
        Assert.False(prepared.Disposed);
        MusicCoordinatorSnapshot delivered = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", delivered.State);
        Assert.True(delivered.HasPendingStart);
        Assert.False(delivered.HasPlaybackHandle);
        Assert.Empty(h.Backend.Handles);
        Assert.Contains(prepared, h.Backend.PreparedHandles);

        h.Coordinator.Tick();
        FakeHandle audible = Assert.Single(h.Backend.Handles);
        Assert.Same(prepared, audible);
        Assert.True(prepared.Activated);
        Assert.True(prepared.Playing);
        Assert.Equal(1, prepared.StartPlaybackCount);
        Assert.Equal(1, prepared.ObserveCount);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.False(playing.HasPendingStart);
        Assert.True(playing.HasPlaybackHandle);
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.Equal(1, started.Generation);
        Assert.Equal(0.0, started.PositionSeconds);
        Assert.Equal("fake-owned-group", started.Route);

        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Backend.StartOperations);
        Assert.Equal(1, prepared.StartPlaybackCount);
        Assert.Single(h.Backend.Handles);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Fact]
    public void StaleAsyncSuccess_ForSupersededOwner_NeverBecomesAudible_AndRetainsCleanupWithoutDisturbingNewOwner()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Once);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeStart oldOperation = Assert.Single(h.Backend.StartOperations);

        h.Coordinator.SetActive(b.BackgroundId, true);
        Assert.Equal(1, oldOperation.CancelCount);
        Assert.False(oldOperation.CallbackInvoked);
        h.Loader.Last.CompleteSuccess(7.0);
        h.Coordinator.Tick();
        FakeStart currentOperation = h.Backend.StartOperations[1];
        Assert.NotSame(oldOperation, currentOperation);
        Assert.Equal(b.BackgroundId, currentOperation.Request.BackgroundId);

        oldOperation.CompleteSuccess();
        FakeHandle stale = Assert.IsType<FakeHandle>(oldOperation.PreparedHandle);
        Assert.False(stale.Activated);
        Assert.False(stale.Playing);
        stale.CleanupFailureStages.Enqueue("channel");
        h.Coordinator.Tick();

        Assert.Equal(0, stale.StartPlaybackCount);
        Assert.False(stale.Activated);
        Assert.False(stale.Playing);
        Assert.False(stale.Released);
        Assert.False(stale.Request.Asset.IsDisposed);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("cleanup", diagnostic.Stage);
        MusicObservation discarded = Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded");
        Assert.Equal(a.BackgroundId, discarded.BackgroundId);
        Assert.Equal(1, discarded.Generation);
        MusicCoordinatorSnapshot waiting = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", waiting.State);
        Assert.Equal(b.BackgroundId, waiting.BackgroundId);
        Assert.Equal(2, waiting.Generation);
        Assert.True(waiting.HasPendingStart);
        Assert.Equal(1, waiting.RetainedCleanupCount);
        Assert.Empty(h.Backend.Handles);
        Assert.Null(currentOperation.PreparedHandle);
        Assert.Equal(2, h.Backend.Starts.Count);

        h.Coordinator.Tick();
        Assert.Equal(0, stale.StartPlaybackCount);
        Assert.False(stale.Activated);
        Assert.False(stale.Playing);
        Assert.True(stale.Released);
        Assert.True(stale.Disposed);
        Assert.True(stale.Request.Asset.IsDisposed);
        Assert.False(stale.PinRetained);
        MusicCoordinatorSnapshot retried = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", retried.State);
        Assert.Equal(b.BackgroundId, retried.BackgroundId);
        Assert.Equal(2, retried.Generation);
        Assert.True(retried.HasPendingStart);
        Assert.Equal(0, retried.RetainedCleanupCount);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.Empty(h.Backend.Handles);
        Assert.Null(currentOperation.PreparedHandle);

        currentOperation.CompleteSuccess();
        h.Coordinator.Tick();
        FakeHandle audible = Assert.Single(h.Backend.Handles);
        Assert.Same(currentOperation.PreparedHandle, audible);
        Assert.Equal(1, audible.StartPlaybackCount);
        Assert.Equal(0, stale.StartPlaybackCount);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(b.BackgroundId, playing.BackgroundId);
        Assert.Equal(2, playing.Generation);
        Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == b.BackgroundId);
        Assert.Single(h.Log.Diagnostics);
    }

    [Fact]
    public void StaleAsyncFailure_AfterReplacement_IsDiscardedWithoutRetiringOrFallingBackNewOwner()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeStart oldOperation = Assert.Single(h.Backend.StartOperations);
        PreparedMusicAsset oldAsset = oldOperation.Request.Asset;

        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(7.0);
        oldOperation.CompleteFailure("old worker's engine preparation failed");
        h.Coordinator.Tick();

        Assert.True(oldAsset.IsDisposed);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Loader.Loads.Count);
        MusicCoordinatorSnapshot waiting = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", waiting.State);
        Assert.Equal(b.BackgroundId, waiting.BackgroundId);
        Assert.Equal(2, waiting.Generation);
        Assert.True(waiting.HasPendingStart);
        Assert.False(waiting.HasPlaybackHandle);
        Assert.Equal(0, waiting.RetainedCleanupCount);
        Assert.Empty(h.Backend.Handles);
        Assert.Empty(h.Log.Diagnostics);
        MusicObservation discarded = Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded");
        Assert.Equal(a.BackgroundId, discarded.BackgroundId);
        Assert.False(discarded.Success);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_failed" || o.Kind == "owner_retired");

        h.Backend.StartOperations[1].CompleteSuccess();
        h.Coordinator.Tick();
        FakeHandle audible = Assert.Single(h.Backend.Handles);
        Assert.True(audible.Playing);
        Assert.Equal(1, audible.StartPlaybackCount);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(b.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Fact]
    public void Shutdown_WithDeferredPreparedResultInInbox_CancelsNeverUnpauses_AndRetriesPartialCleanup()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeStart operation = Assert.Single(h.Backend.StartOperations);
        operation.CompleteSuccess();
        FakeHandle prepared = Assert.IsType<FakeHandle>(operation.PreparedHandle);
        prepared.CleanupFailureStages.Enqueue("sound");
        Assert.True(h.Coordinator.GetSnapshot().HasPendingStart);

        h.Coordinator.Shutdown();
        Assert.Equal(1, operation.CancelCount);
        Assert.Equal(0, prepared.StartPlaybackCount);
        Assert.False(prepared.Activated);
        Assert.False(prepared.Playing);
        Assert.True(prepared.ChannelStopped);
        Assert.True(prepared.SoundReleased);
        Assert.False(prepared.PinRetained);
        Assert.True(prepared.Disposed);
        Assert.True(prepared.Released);
        Assert.True(prepared.Request.Asset.IsDisposed);
        Assert.Empty(h.Backend.Handles);
        MusicCoordinatorSnapshot snapshot = h.Coordinator.GetSnapshot();
        Assert.True(snapshot.Shutdown);
        Assert.False(snapshot.HasPendingStart);
        Assert.Equal(0, snapshot.RetainedCleanupCount);
        MusicDiagnostic diagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(a.BackgroundId, diagnostic.BackgroundId);
        Assert.Equal("cleanup", diagnostic.Stage);
        Assert.Contains("Sound.release failed", diagnostic.Reason);
        MusicObservation failed = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.Equal(a.BackgroundId, failed.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.Contains(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == true);
    }

    [Fact]
    public void Shutdown_BeforeLatePreparedCallback_ReceivesStaleResultAndCleansItWithoutPlayback()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeStart operation = Assert.Single(h.Backend.StartOperations);

        h.Coordinator.Shutdown();
        Assert.Equal(1, operation.CancelCount);
        Assert.False(operation.CallbackInvoked);
        Assert.Null(operation.PreparedHandle);
        operation.CompleteSuccess();
        FakeHandle prepared = Assert.IsType<FakeHandle>(operation.PreparedHandle);

        Assert.True(operation.CallbackInvoked);
        Assert.Equal(0, prepared.StartPlaybackCount);
        Assert.False(prepared.Activated);
        Assert.False(prepared.Playing);
        Assert.True(prepared.Released);
        Assert.True(prepared.Disposed);
        Assert.True(prepared.Request.Asset.IsDisposed);
        Assert.Empty(h.Backend.Handles);
        Assert.Empty(h.Log.Diagnostics);
        MusicCoordinatorSnapshot snapshot = h.Coordinator.GetSnapshot();
        Assert.True(snapshot.Shutdown);
        Assert.False(snapshot.HasPendingStart);
        Assert.Equal(0, snapshot.RetainedCleanupCount);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started" || o.Kind == "playback_failed");
    }

    [Fact]
    public void CleanupBarrier_ChannelFailureBlocksPromotion_ThenConfirmedStopAllowsFallbackWhileCleanupRetries()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration older = h.Register("m", "older", "older.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration failed = h.Register("m", "failed", "failed.mp3", MusicPlayback.Loop, true);
        FakeHandle olderHandle = h.ActivateAndStart(older.BackgroundId, 6.0);
        FakeHandle failedHandle = h.ActivateAndStart(failed.BackgroundId, 5.0);
        Assert.True(olderHandle.Released);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);

        failedHandle.CleanupFailureStages.Enqueue("channel");
        failedHandle.CleanupFailureStages.Enqueue("sound");
        failedHandle.ForcedObservation = MusicPlaybackObservation.Error("injected decoder failure.");
        h.Coordinator.Tick();

        MusicCoordinatorSnapshot blocked = h.Coordinator.GetSnapshot();
        Assert.Equal("none", blocked.State);
        Assert.Null(blocked.BackgroundId);
        Assert.False(blocked.SuppressionPermitted);
        Assert.True(blocked.HasRetainedCleanup);
        Assert.Equal(1, blocked.RetainedCleanupCount);
        Assert.False(blocked.HasPendingPreparation);
        Assert.False(blocked.HasPendingStart);
        Assert.False(blocked.HasPlaybackHandle);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        Assert.Equal(1, failedHandle.StopCount);
        Assert.True(failedHandle.Playing);
        Assert.False(failedHandle.ChannelStopped);
        Assert.True(failedHandle.SoundHeld);
        Assert.True(failedHandle.PinRetained);
        Assert.False(failedHandle.Released);
        Assert.False(failedHandle.Request.Asset.IsDisposed);
        MusicDiagnostic cleanupDiagnostic = Assert.Single(h.Log.Diagnostics, d => d.Stage == "cleanup");
        MusicDiagnostic playbackDiagnostic = Assert.Single(h.Log.Diagnostics, d => d.Stage == "playback");
        Assert.Equal(failed.BackgroundId, cleanupDiagnostic.BackgroundId);
        Assert.Equal(failed.BackgroundId, playbackDiagnostic.BackgroundId);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == failed.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "playback_failed" && o.BackgroundId == failed.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "owner_designated" && o.BackgroundId == older.BackgroundId && o.Generation > 1);

        h.Coordinator.Tick();
        Assert.Equal(2, failedHandle.StopCount);
        Assert.True(failedHandle.ChannelStopped);
        Assert.False(failedHandle.Playing);
        Assert.False(failedHandle.SoundReleased);
        Assert.True(failedHandle.SoundHeld);
        Assert.False(failedHandle.Released);
        Assert.False(failedHandle.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot waitingForSilentRelease = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", waitingForSilentRelease.State);
        Assert.Equal(older.BackgroundId, waitingForSilentRelease.BackgroundId);
        Assert.Equal(3, waitingForSilentRelease.Generation);
        Assert.True(waitingForSilentRelease.HasPendingPreparation);
        Assert.Equal(1, waitingForSilentRelease.RetainedCleanupCount);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");

        h.Loader.Last.CompleteSuccess(6.0);
        h.Coordinator.Tick();
        Assert.Equal(3, failedHandle.StopCount);
        Assert.True(failedHandle.SoundReleased);
        Assert.False(failedHandle.PinRetained);
        Assert.True(failedHandle.Disposed);
        Assert.True(failedHandle.Released);
        Assert.True(failedHandle.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot promoted = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", promoted.State);
        Assert.Equal(older.BackgroundId, promoted.BackgroundId);
        Assert.Equal(3, promoted.Generation);
        Assert.Equal(0, promoted.RetainedCleanupCount);
        Assert.False(promoted.HasPendingPreparation);
        Assert.False(promoted.HasPendingStart);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Equal(3, h.Backend.Handles.Count);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        MusicObservation retried = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(failed.BackgroundId, retried.BackgroundId);
        Assert.Equal(2, retried.Generation);

        FakeHandle promotedHandle = Assert.Single(h.Backend.Handles, handle => !ReferenceEquals(handle, olderHandle) && !ReferenceEquals(handle, failedHandle));
        Assert.Equal(1, promotedHandle.StartPlaybackCount);
        Assert.True(promotedHandle.Activated);
        Assert.True(promotedHandle.Playing);
        Assert.Equal(older.BackgroundId, promotedHandle.Request.BackgroundId);
        Assert.Equal(6.0, promotedHandle.Request.Asset.MediaInfo.DurationSeconds);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(older.BackgroundId, playing.BackgroundId);
        Assert.Equal(3, playing.Generation);
        Assert.True(playing.SuppressionPermitted);
        Assert.False(playing.HasRetainedCleanup);
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == older.BackgroundId && o.Generation == 3);
        Assert.Equal(0.0, started.PositionSeconds);
        Assert.Equal(6.0, started.DurationSeconds);
        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Equal(1, promotedHandle.StartPlaybackCount);
        Assert.Equal(2, h.Log.Diagnostics.Count);
    }

    [Fact]
    public void CleanupBarrier_PersistentFailure_RemainsRetainedBlocksFallbackAndNeverFloodsLogs()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration fallback = h.Register("m", "fallback", "fallback.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration failed = h.Register("m", "failed", "failed.mp3", MusicPlayback.Loop, true);
        h.ActivateAndStart(fallback.BackgroundId, 6.0);
        FakeHandle failedHandle = h.ActivateAndStart(failed.BackgroundId, 5.0);
        failedHandle.FailCleanupOnEveryAttemptStage = "channel";
        failedHandle.ForcedObservation = MusicPlaybackObservation.Error("injected persistent channel failure.");
        h.Coordinator.Tick();

        for (int i = 0; i < 32; i++)
        {
            h.Coordinator.Tick();
            MusicCoordinatorSnapshot snapshot = h.Coordinator.GetSnapshot();
            Assert.Equal("none", snapshot.State);
            Assert.Null(snapshot.BackgroundId);
            Assert.False(snapshot.SuppressionPermitted);
            Assert.Equal(1, snapshot.RetainedCleanupCount);
            Assert.False(snapshot.HasPendingPreparation);
            Assert.False(snapshot.HasPendingStart);
        }

        Assert.Equal(33, failedHandle.StopCount);
        Assert.False(failedHandle.ChannelStopped);
        Assert.True(failedHandle.Playing);
        Assert.True(failedHandle.SoundHeld);
        Assert.True(failedHandle.PinRetained);
        Assert.False(failedHandle.Released);
        Assert.False(failedHandle.Disposed);
        Assert.False(failedHandle.Request.Asset.IsDisposed);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Single(h.Log.Diagnostics, d => d.Stage == "cleanup");
        Assert.Single(h.Log.Diagnostics, d => d.Stage == "playback");
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "owner_designated" && o.BackgroundId == fallback.BackgroundId && o.Generation > 1);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == fallback.BackgroundId && o.Generation > 1);

        h.Coordinator.Shutdown();
        Assert.Equal(34, failedHandle.StopCount);
        MusicCoordinatorSnapshot stopped = h.Coordinator.GetSnapshot();
        Assert.True(stopped.Shutdown);
        Assert.Equal(1, stopped.RetainedCleanupCount);
        Assert.Equal("none", stopped.State);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Single(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == false);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");

        h.Coordinator.Shutdown();
        Assert.Equal(35, failedHandle.StopCount);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal(2, h.Log.Diagnostics.Count);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.False(failedHandle.Released);
    }

    [Fact]
    public void CleanupBarrier_SupersedingOwnerBlocksOnlyUntilChannelStops_NotSilentNativeReleaseRetries()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop, true);
        FakeHandle aHandle = h.ActivateAndStart(a.BackgroundId, 4.0);
        aHandle.CleanupFailureStages.Enqueue("sound");
        aHandle.CleanupFailureStages.Enqueue("pin");
        aHandle.CleanupFailureStages.Enqueue("asset");

        h.Coordinator.SetActive(b.BackgroundId, true);
        MusicCoordinatorSnapshot loading = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", loading.State);
        Assert.Equal(b.BackgroundId, loading.BackgroundId);
        Assert.Equal(2, loading.Generation);
        Assert.True(loading.HasPendingPreparation);
        Assert.Equal(1, loading.RetainedCleanupCount);
        Assert.Equal(new[] { a.BackgroundId, b.BackgroundId }, loading.ActiveBackgroundIds);
        Assert.Equal(1, aHandle.StopCount);
        Assert.True(aHandle.ChannelStopped);
        Assert.False(aHandle.Playing);
        Assert.False(aHandle.Released);
        Assert.True(aHandle.SoundHeld);
        Assert.True(aHandle.PinRetained);
        Assert.False(aHandle.Request.Asset.IsDisposed);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(b.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Single(h.Backend.Starts);
        MusicDiagnostic cleanupDiagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal("cleanup", cleanupDiagnostic.Stage);
        Assert.Equal(a.BackgroundId, cleanupDiagnostic.BackgroundId);
        Assert.Contains("Sound.release failed", cleanupDiagnostic.Reason);
        MusicObservation stopped = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_stopped" && o.BackgroundId == a.BackgroundId);
        Assert.False(stopped.Success);
        Assert.Single(h.Observer.Observations, o => o.Kind == "owner_designated" && o.BackgroundId == b.BackgroundId && o.Generation == 2);

        h.Loader.Last.CompleteSuccess(7.0);
        h.Coordinator.Tick();
        Assert.Equal(2, aHandle.StopCount);
        Assert.True(aHandle.SoundReleased);
        Assert.False(aHandle.SoundHeld);
        Assert.True(aHandle.PinRetained);
        Assert.False(aHandle.Disposed);
        Assert.False(aHandle.Released);
        Assert.False(aHandle.Request.Asset.IsDisposed);
        FakeHandle bHandle = Assert.Single(h.Backend.Handles, handle => !ReferenceEquals(handle, aHandle));
        Assert.True(bHandle.Activated);
        Assert.True(bHandle.Playing);
        Assert.Equal(1, bHandle.StartPlaybackCount);
        Assert.Equal(7.0, bHandle.Request.Asset.MediaInfo.DurationSeconds);
        Assert.Equal(b.BackgroundId, bHandle.Request.BackgroundId);
        Assert.Equal(1, aHandle.StartPlaybackCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(b.BackgroundId, playing.BackgroundId);
        Assert.Equal(2, playing.Generation);
        Assert.True(playing.SuppressionPermitted);
        Assert.Equal(1, playing.RetainedCleanupCount);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == a.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == b.BackgroundId);
        Assert.Equal(2, started.Generation);
        Assert.Equal(0.0, started.PositionSeconds);

        h.Coordinator.Tick();
        Assert.Equal(3, aHandle.StopCount);
        Assert.True(aHandle.SoundReleased);
        Assert.False(aHandle.PinRetained);
        Assert.False(aHandle.Disposed);
        Assert.False(aHandle.Released);
        Assert.False(aHandle.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(b.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Equal(1, bHandle.StartPlaybackCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");

        h.Coordinator.Tick();
        Assert.Equal(4, aHandle.StopCount);
        Assert.False(aHandle.PinRetained);
        Assert.True(aHandle.Disposed);
        Assert.True(aHandle.Released);
        Assert.True(aHandle.Request.Asset.IsDisposed);
        Assert.Equal(0, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal(1, bHandle.StartPlaybackCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        MusicObservation retry = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(a.BackgroundId, retry.BackgroundId);
        Assert.Equal(1, retry.Generation);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Single(h.Log.Diagnostics);
        h.Coordinator.Tick();
        Assert.Equal(1, bHandle.StartPlaybackCount);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
    }

    [Fact]
    public void CleanupBarrier_PendingPreparedStart_StaysPausedThroughFailedRetryThenActivatesOnce()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeStart oldOperation = Assert.Single(h.Backend.StartOperations);
        h.Coordinator.SetActive(b.BackgroundId, true);
        Assert.Equal(1, oldOperation.CancelCount);
        h.Loader.Last.CompleteSuccess(7.0);
        h.Coordinator.Tick();
        FakeStart currentOperation = h.Backend.StartOperations[1];

        oldOperation.CompleteSuccess();
        FakeHandle stale = Assert.IsType<FakeHandle>(oldOperation.PreparedHandle);
        stale.CleanupFailureStages.Enqueue("channel");
        stale.CleanupFailureStages.Enqueue("sound");
        h.Coordinator.Tick();
        Assert.Equal(1, stale.StopCount);
        Assert.False(stale.ChannelStopped);
        Assert.False(stale.Released);
        Assert.True(stale.SoundHeld);
        Assert.False(stale.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Single(h.Log.Diagnostics);

        currentOperation.CompleteSuccess();
        FakeHandle preparedB = Assert.IsType<FakeHandle>(currentOperation.PreparedHandle);
        Assert.True(currentOperation.CallbackInvoked);
        Assert.False(preparedB.Activated);
        Assert.False(preparedB.Playing);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.Empty(h.Backend.Handles);
        h.Coordinator.Tick();

        Assert.Equal(2, stale.StopCount);
        Assert.True(stale.ChannelStopped);
        Assert.False(stale.Released);
        Assert.False(stale.SoundReleased);
        Assert.True(stale.SoundHeld);
        Assert.True(stale.PinRetained);
        Assert.False(stale.Request.Asset.IsDisposed);
        Assert.Same(preparedB, Assert.Single(h.Backend.Handles));
        Assert.True(preparedB.Activated);
        Assert.True(preparedB.Playing);
        Assert.Equal(1, preparedB.StartPlaybackCount);
        Assert.Equal(0, stale.StartPlaybackCount);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(b.BackgroundId, playing.BackgroundId);
        Assert.Equal(2, playing.Generation);
        Assert.False(playing.HasPendingStart);
        Assert.True(playing.HasPlaybackHandle);
        Assert.Equal(1, playing.RetainedCleanupCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == b.BackgroundId);
        Assert.Equal(2, started.Generation);
        Assert.Equal(0.0, started.PositionSeconds);

        h.Coordinator.Tick();
        Assert.Equal(3, stale.StopCount);
        Assert.True(stale.Released);
        Assert.True(stale.Disposed);
        Assert.True(stale.Request.Asset.IsDisposed);
        Assert.Same(preparedB, Assert.Single(h.Backend.Handles));
        Assert.True(preparedB.Activated);
        Assert.True(preparedB.Playing);
        Assert.Equal(1, preparedB.StartPlaybackCount);
        Assert.Equal(0, stale.StartPlaybackCount);
        MusicCoordinatorSnapshot cleaned = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", cleaned.State);
        Assert.Equal(b.BackgroundId, cleaned.BackgroundId);
        Assert.Equal(2, cleaned.Generation);
        Assert.False(cleaned.HasPendingStart);
        Assert.True(cleaned.HasPlaybackHandle);
        Assert.Equal(0, cleaned.RetainedCleanupCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == b.BackgroundId);
        h.Coordinator.Tick();
        Assert.Equal(1, preparedB.StartPlaybackCount);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Loader.Loads.Count);
    }

    [Theory]
    [InlineData("sound")]
    [InlineData("pin")]
    [InlineData("asset")]
    public void CompletedOnce_PersistentSilentReleaseFailure_RetainsOwnershipWithoutBlockingOlderFallback(string stage)
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration older = h.Register("m", "older", "older.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration once = h.Register("m", "once", "once.wav", MusicPlayback.Once, true);
        FakeHandle olderHandle = h.ActivateAndStart(older.BackgroundId, 6.0);
        FakeHandle onceHandle = h.ActivateAndStart(once.BackgroundId, 5.0);
        Assert.True(olderHandle.Released);
        Assert.Contains(onceHandle, h.Backend.Handles);

        h.Clock.Advance(5.1);
        onceHandle.Playing = false;
        onceHandle.PositionSeconds = 5.0;
        onceHandle.FailCleanupOnEveryAttemptStage = stage;
        h.Coordinator.Tick();

        MusicCoordinatorSnapshot completed = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", completed.State);
        Assert.Equal(once.BackgroundId, completed.BackgroundId);
        Assert.Equal(2, completed.Generation);
        Assert.True(completed.SuppressionPermitted);
        Assert.Equal(1, completed.RetainedCleanupCount);
        Assert.Equal(1, onceHandle.StopCount);
        Assert.True(onceHandle.ChannelStopped);
        Assert.False(onceHandle.Released);
        Assert.False(onceHandle.Disposed);
        Assert.False(onceHandle.Request.Asset.IsDisposed);
        if (stage == "sound")
        {
            Assert.False(onceHandle.SoundReleased);
            Assert.True(onceHandle.SoundHeld);
            Assert.True(onceHandle.PinRetained);
        }
        else if (stage == "pin")
        {
            Assert.True(onceHandle.SoundReleased);
            Assert.False(onceHandle.SoundHeld);
            Assert.True(onceHandle.PinRetained);
        }
        else
        {
            Assert.True(onceHandle.SoundReleased);
            Assert.False(onceHandle.SoundHeld);
            Assert.False(onceHandle.PinRetained);
        }
        MusicObservation natural = Assert.Single(h.Observer.Observations, o => o.Kind == "natural_completed");
        Assert.Equal(once.BackgroundId, natural.BackgroundId);
        Assert.Equal(2, natural.Generation);
        MusicDiagnostic cleanupDiagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal("cleanup", cleanupDiagnostic.Stage);
        Assert.Equal(once.BackgroundId, cleanupDiagnostic.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == once.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(2, h.Backend.Handles.Count);

        // The completed Once remains the silent resident owner while its release retries quietly.
        h.Coordinator.Tick();
        Assert.Equal(2, onceHandle.StopCount);
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        Assert.Equal(once.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Single(h.Log.Diagnostics);

        h.Coordinator.SetActive(once.BackgroundId, false);
        MusicCoordinatorSnapshot loading = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", loading.State);
        Assert.Equal(older.BackgroundId, loading.BackgroundId);
        Assert.Equal(3, loading.Generation);
        Assert.False(loading.SuppressionPermitted);
        Assert.Equal(1, loading.RetainedCleanupCount);
        Assert.True(loading.HasPendingPreparation);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(older.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Equal(3, h.Loader.Last.Request.Generation);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.False(onceHandle.Released);

        h.Loader.Last.CompleteSuccess(6.0);
        h.Coordinator.Tick();
        FakeHandle fallbackHandle = Assert.Single(h.Backend.Handles, handle => !ReferenceEquals(handle, olderHandle) && !ReferenceEquals(handle, onceHandle));
        Assert.True(fallbackHandle.Activated);
        Assert.True(fallbackHandle.Playing);
        Assert.Equal(1, fallbackHandle.StartPlaybackCount);
        Assert.Equal(older.BackgroundId, fallbackHandle.Request.BackgroundId);
        Assert.Equal(6.0, fallbackHandle.Request.Asset.MediaInfo.DurationSeconds);
        Assert.Equal(0.0, fallbackHandle.PositionSeconds);
        Assert.Equal(3, onceHandle.StopCount);
        Assert.Equal(1, onceHandle.StartPlaybackCount);
        Assert.False(onceHandle.Released);
        Assert.False(onceHandle.Disposed);
        Assert.False(onceHandle.Request.Asset.IsDisposed);
        Assert.Equal(1, olderHandle.StartPlaybackCount);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(older.BackgroundId, playing.BackgroundId);
        Assert.Equal(3, playing.Generation);
        Assert.True(playing.SuppressionPermitted);
        Assert.True(playing.HasPlaybackHandle);
        Assert.Equal(1, playing.RetainedCleanupCount);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Equal(3, h.Backend.Handles.Count);
        Assert.Single(h.Log.Diagnostics, d => d.Stage == "cleanup" && d.BackgroundId == once.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == once.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started" && o.BackgroundId == older.BackgroundId && o.Generation == 3);
        Assert.Equal(3, started.Generation);
        Assert.Equal(0.0, started.PositionSeconds);

        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Equal(5, onceHandle.StopCount);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal(1, fallbackHandle.StartPlaybackCount);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");

        onceHandle.FailCleanupOnEveryAttemptStage = null;
        h.Coordinator.Tick();
        Assert.True(onceHandle.Released);
        Assert.True(onceHandle.Disposed);
        Assert.True(onceHandle.Request.Asset.IsDisposed);
        Assert.Equal(6, onceHandle.StopCount);
        Assert.Equal(0, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);
        Assert.Equal(1, fallbackHandle.StartPlaybackCount);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Single(h.Log.Diagnostics);
        MusicObservation retry = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(once.BackgroundId, retry.BackgroundId);
        Assert.Equal(2, retry.Generation);
    }

    [Fact]
    public void CleanupBarrier_DrainsStaleResultsImmediately_AndDiscardsSupersededDeferredStart()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration c = h.Register("m", "c", "c.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop, true);
        MusicDeclarationRegistration e = h.Register("m", "e", "e.mp3", MusicPlayback.Loop, true);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        h.Coordinator.SetActive(c.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(6.0);
        h.Coordinator.Tick();
        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(7.0);
        h.Coordinator.Tick();
        Assert.Equal(3, h.Backend.StartOperations.Count);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        FakeStart oldOperation = h.Backend.StartOperations[0];
        FakeStart staleOtherOperation = h.Backend.StartOperations[1];
        FakeStart currentOperation = h.Backend.StartOperations[2];
        Assert.Equal(1, oldOperation.CancelCount);
        Assert.Equal(1, staleOtherOperation.CancelCount);
        Assert.Equal(0, currentOperation.CancelCount);
        Assert.Empty(h.Backend.Handles);

        oldOperation.CompleteSuccess();
        FakeHandle staleA = Assert.IsType<FakeHandle>(oldOperation.PreparedHandle);
        staleA.FailCleanupOnEveryAttemptStage = "channel";
        h.Coordinator.Tick();
        Assert.Equal(1, staleA.StopCount);
        Assert.False(staleA.ChannelStopped);
        Assert.False(staleA.Released);
        Assert.True(staleA.SoundHeld);
        Assert.True(staleA.PinRetained);
        Assert.False(staleA.Request.Asset.IsDisposed);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Single(h.Log.Diagnostics);

        // Deliver a stale result and the still-current result while the channel barrier is active.
        staleOtherOperation.CompleteSuccess();
        FakeHandle staleC = Assert.IsType<FakeHandle>(staleOtherOperation.PreparedHandle);
        currentOperation.CompleteSuccess();
        FakeHandle preparedB = Assert.IsType<FakeHandle>(currentOperation.PreparedHandle);
        Assert.True(staleOtherOperation.CallbackInvoked);
        Assert.True(currentOperation.CallbackInvoked);
        h.Coordinator.Tick();

        Assert.Equal(2, staleA.StopCount);
        Assert.False(staleA.ChannelStopped);
        Assert.False(staleA.Released);
        Assert.Equal(1, staleC.StopCount);
        Assert.True(staleC.Released);
        Assert.True(staleC.Disposed);
        Assert.True(staleC.Request.Asset.IsDisposed);
        Assert.False(staleC.Activated);
        Assert.Equal(0, staleC.StartPlaybackCount);
        Assert.False(preparedB.Activated);
        Assert.False(preparedB.Playing);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.Equal(0, preparedB.StopCount);
        Assert.True(preparedB.SoundHeld);
        Assert.True(preparedB.PinRetained);
        Assert.False(preparedB.Released);
        Assert.False(preparedB.Request.Asset.IsDisposed);
        Assert.Empty(h.Backend.Handles);
        MusicCoordinatorSnapshot deferred = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", deferred.State);
        Assert.Equal(b.BackgroundId, deferred.BackgroundId);
        Assert.Equal(3, deferred.Generation);
        Assert.True(deferred.HasPendingStart);
        Assert.False(deferred.HasPlaybackHandle);
        Assert.Equal(1, deferred.RetainedCleanupCount);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Equal(3, h.Backend.PreparedHandles.Count);
        MusicDiagnostic cleanupDiagnostic = Assert.Single(h.Log.Diagnostics);
        Assert.Equal("cleanup", cleanupDiagnostic.Stage);
        Assert.Equal(a.BackgroundId, cleanupDiagnostic.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == a.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == a.BackgroundId && o.Generation == 1);
        Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == c.BackgroundId && o.Generation == 2);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == b.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");

        // Superseding the deferred preparation reaches ownership through ReleaseCurrentOwner.
        h.Coordinator.SetActive(e.BackgroundId, true);
        Assert.Equal(1, currentOperation.CancelCount);
        Assert.True(preparedB.Released);
        Assert.True(preparedB.Disposed);
        Assert.True(preparedB.Request.Asset.IsDisposed);
        Assert.False(preparedB.Activated);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.False(preparedB.Playing);
        MusicCoordinatorSnapshot blocked = h.Coordinator.GetSnapshot();
        Assert.Equal("none", blocked.State);
        Assert.Null(blocked.BackgroundId);
        Assert.False(blocked.SuppressionPermitted);
        Assert.False(blocked.HasPendingStart);
        Assert.Equal(1, blocked.RetainedCleanupCount);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Empty(h.Backend.Handles);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == b.BackgroundId && o.Generation == 3);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "owner_designated" && o.BackgroundId == e.BackgroundId);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");

        // Once the old channel stop is confirmed, the newest eligible candidate is designated once.
        staleA.FailCleanupOnEveryAttemptStage = null;
        h.Coordinator.Tick();
        Assert.Equal(3, staleA.StopCount);
        Assert.True(staleA.Released);
        Assert.True(staleA.Disposed);
        Assert.True(staleA.Request.Asset.IsDisposed);
        MusicCoordinatorSnapshot loading = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", loading.State);
        Assert.Equal(e.BackgroundId, loading.BackgroundId);
        Assert.Equal(4, loading.Generation);
        Assert.False(loading.HasPendingStart);
        Assert.True(loading.HasPendingPreparation);
        Assert.Equal(0, loading.RetainedCleanupCount);
        Assert.Equal(4, h.Loader.Loads.Count);
        Assert.Equal(e.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Equal(4, h.Loader.Last.Request.Generation);
        Assert.Equal(3, h.Backend.Starts.Count);
        Assert.Empty(h.Backend.Handles);
        Assert.Single(h.Log.Diagnostics);
        MusicObservation retry = Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.Equal(a.BackgroundId, retry.BackgroundId);
        Assert.Equal(1, retry.Generation);

        h.Loader.Last.CompleteSuccess(8.0);
        h.Coordinator.Tick();
        FakeStart newestOperation = h.Backend.StartOperations[h.Backend.StartOperations.Count - 1];
        Assert.False(newestOperation.CallbackInvoked);
        newestOperation.CompleteSuccess();
        h.Coordinator.Tick();
        FakeHandle handleE = Assert.Single(h.Backend.Handles);
        Assert.True(handleE.Activated);
        Assert.True(handleE.Playing);
        Assert.Equal(1, handleE.StartPlaybackCount);
        Assert.Equal(e.BackgroundId, handleE.Request.BackgroundId);
        Assert.False(preparedB.Activated);
        Assert.False(staleC.Activated);
        Assert.False(staleA.Activated);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.Equal(0, staleC.StartPlaybackCount);
        Assert.Equal(0, staleA.StartPlaybackCount);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(e.BackgroundId, playing.BackgroundId);
        Assert.Equal(4, playing.Generation);
        Assert.False(playing.HasPendingStart);
        Assert.True(playing.HasPlaybackHandle);
        Assert.Equal(0, playing.RetainedCleanupCount);
        Assert.Equal(4, h.Loader.Loads.Count);
        Assert.Equal(4, h.Backend.Starts.Count);
        Assert.Single(h.Log.Diagnostics);
        MusicObservation started = Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.Equal(e.BackgroundId, started.BackgroundId);
        Assert.Equal(4, started.Generation);
        Assert.Equal(0.0, started.PositionSeconds);
        h.Coordinator.Tick();
        Assert.Equal(1, handleE.StartPlaybackCount);
        Assert.Equal(4, h.Backend.Starts.Count);
        Assert.Equal(4, h.Loader.Loads.Count);
    }

    [Fact]
    public void Shutdown_CleansDeferredPreparedStart_WhileAudibleBarrierRemainsRetained()
    {
        CoordinatorHarness h = NewHarness();
        h.Backend.DeferStarts = true;
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(a.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        h.Coordinator.SetActive(b.BackgroundId, true);
        h.Loader.Last.CompleteSuccess(6.0);
        h.Coordinator.Tick();
        FakeStart oldOperation = h.Backend.StartOperations[0];
        FakeStart currentOperation = h.Backend.StartOperations[1];
        Assert.Equal(1, oldOperation.CancelCount);
        Assert.Equal(0, currentOperation.CancelCount);

        oldOperation.CompleteSuccess();
        FakeHandle staleA = Assert.IsType<FakeHandle>(oldOperation.PreparedHandle);
        staleA.FailCleanupOnEveryAttemptStage = "channel";
        h.Coordinator.Tick();
        Assert.Equal(1, staleA.StopCount);
        Assert.False(staleA.ChannelStopped);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.Single(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == a.BackgroundId);

        currentOperation.CompleteSuccess();
        FakeHandle preparedB = Assert.IsType<FakeHandle>(currentOperation.PreparedHandle);
        Assert.True(currentOperation.CallbackInvoked);
        h.Coordinator.Tick();
        Assert.Equal(2, staleA.StopCount);
        Assert.False(staleA.ChannelStopped);
        Assert.False(preparedB.Activated);
        Assert.False(preparedB.Playing);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.Equal(0, preparedB.StopCount);
        Assert.True(preparedB.SoundHeld);
        Assert.True(preparedB.PinRetained);
        Assert.False(preparedB.Released);
        Assert.False(preparedB.Request.Asset.IsDisposed);
        Assert.Empty(h.Backend.Handles);
        MusicCoordinatorSnapshot deferred = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", deferred.State);
        Assert.Equal(b.BackgroundId, deferred.BackgroundId);
        Assert.Equal(2, deferred.Generation);
        Assert.True(deferred.HasPendingStart);
        Assert.Equal(1, deferred.RetainedCleanupCount);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == b.BackgroundId);

        h.Coordinator.Shutdown();
        Assert.Equal(1, currentOperation.CancelCount);
        Assert.True(preparedB.Released);
        Assert.True(preparedB.Disposed);
        Assert.True(preparedB.Request.Asset.IsDisposed);
        Assert.False(preparedB.Activated);
        Assert.False(preparedB.Playing);
        Assert.Equal(0, preparedB.StartPlaybackCount);
        Assert.Equal(3, staleA.StopCount);
        Assert.False(staleA.ChannelStopped);
        Assert.False(staleA.Released);
        Assert.False(staleA.Disposed);
        Assert.False(staleA.Request.Asset.IsDisposed);
        Assert.Empty(h.Backend.Handles);
        MusicCoordinatorSnapshot stopped = h.Coordinator.GetSnapshot();
        Assert.True(stopped.Shutdown);
        Assert.Equal("none", stopped.State);
        Assert.Null(stopped.BackgroundId);
        Assert.False(stopped.HasPendingStart);
        Assert.False(stopped.HasPendingPreparation);
        Assert.Equal(1, stopped.RetainedCleanupCount);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == a.BackgroundId);
        Assert.Single(h.Observer.Observations, o => o.Kind == "shutdown" && o.Success == false);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "stale_start_discarded" && o.BackgroundId == b.BackgroundId);

        h.Coordinator.Shutdown();
        Assert.Equal(4, staleA.StopCount);
        Assert.False(staleA.Released);
        Assert.Equal(1, h.Coordinator.GetSnapshot().RetainedCleanupCount);
        Assert.True(h.Coordinator.GetSnapshot().Shutdown);
        Assert.True(preparedB.Released);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Empty(h.Backend.Handles);
        Assert.Single(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "cleanup_failed" && o.BackgroundId == a.BackgroundId);
        Assert.Equal(2, h.Observer.Observations.Count(o => o.Kind == "shutdown" && o.Success == false));
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "cleanup_retry_succeeded");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_started");
    }

    [Fact]
    public void Loop_EngineOwnedTemporaryLevelAndPauseFocus_AreDiagnosticsOnly_NoRestartStopReloadOrControl()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop);
        FakeHandle handle = h.ActivateAndStart(a.BackgroundId, 5.0);
        h.Clock.Advance(1.0);
        handle.PositionSeconds = 1.0;
        h.Coordinator.Tick();

        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.Equal(a.BackgroundId, playing.BackgroundId);
        Assert.Equal(1, playing.Generation);
        Assert.NotNull(playing.EngineLevel);
        Assert.Equal(1.0f, playing.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.False(playing.EngineLevel.ChannelMute.GetValueOrDefault(true));
        Assert.Equal(1.0f, playing.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Null(playing.EngineLevel.Error);
        Assert.Equal(0, handle.EngineOwnedLevelChangeCount);
        Assert.Equal(2, handle.ObserveCount);

        // Test-double engine state only: the coordinator is never told to set a level. The fake's
        // reported audibility drops while its channel volume stays untouched, like engine-owned
        // temporary processing. This proves policy leaves level handling outside the coordinator;
        // it is not evidence of real FMOD mixing or audibility.
        handle.SetEngineOwnedTemporaryLevel(0.25f, false);
        h.Clock.Advance(0.5);
        handle.PositionSeconds = 1.5;
        h.Coordinator.NotifyPause(true);
        h.Coordinator.NotifyFocus(false);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot ducked = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", ducked.State);
        Assert.Equal(a.BackgroundId, ducked.BackgroundId);
        Assert.Equal(playing.Generation, ducked.Generation);
        Assert.Equal(playing.Source, ducked.Source);
        Assert.Equal(playing.Playback, ducked.Playback);
        Assert.Equal(playing.DurationSeconds, ducked.DurationSeconds);
        Assert.Equal(1.5, ducked.PositionSeconds);
        Assert.Equal(1.5, ducked.ElapsedSeconds.GetValueOrDefault());
        Assert.Equal(1.0f, ducked.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.False(ducked.EngineLevel.ChannelMute.GetValueOrDefault(true));
        Assert.Equal(0.25f, ducked.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Null(ducked.EngineLevel.Error);
        Assert.Same(handle, Assert.Single(h.Backend.Handles));
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(0, handle.StopCount);
        Assert.True(handle.Playing);
        Assert.False(handle.Released);
        Assert.Equal(3, handle.ObserveCount);
        Assert.Empty(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "playback_started");
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "playback_stopped" || o.Kind == "playback_failed" || o.Kind == "load_failed" || o.Kind == "natural_completed");

        handle.SetEngineOwnedTemporaryLevel(0.0f, true);
        h.Clock.Advance(0.5);
        handle.PositionSeconds = 2.0;
        h.Coordinator.NotifyFocus(true);
        h.Coordinator.NotifyPause(false);
        h.Coordinator.NotifyPause(true);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot muted = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", muted.State);
        Assert.Equal(a.BackgroundId, muted.BackgroundId);
        Assert.Equal(playing.Generation, muted.Generation);
        Assert.Equal(2.0, muted.PositionSeconds);
        Assert.Equal(1.0f, muted.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.True(muted.EngineLevel.ChannelMute.GetValueOrDefault());
        Assert.Equal(0.0f, muted.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(0, handle.StopCount);
        Assert.True(handle.Playing);
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(4, handle.ObserveCount);
        Assert.Empty(h.Log.Diagnostics);

        handle.RestoreEngineOwnedNormalLevel();
        h.Clock.Advance(0.5);
        handle.PositionSeconds = 2.5;
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot restored = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", restored.State);
        Assert.Equal(a.BackgroundId, restored.BackgroundId);
        Assert.Equal(playing.Generation, restored.Generation);
        Assert.Equal(2.5, restored.PositionSeconds);
        Assert.Equal(1.0f, restored.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.False(restored.EngineLevel.ChannelMute.GetValueOrDefault(true));
        Assert.Equal(1.0f, restored.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(0, handle.StopCount);
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(5, handle.ObserveCount);
        Assert.Equal(3, handle.EngineOwnedLevelChangeCount);
        Assert.Empty(h.Log.Diagnostics);

        h.Coordinator.SetActive(a.BackgroundId, false);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        Assert.Null(h.Coordinator.GetSnapshot().EngineLevel);
    }

    [Fact]
    public void Once_EngineOwnedDuckMuteAndNaturalCompletion_NeverFailHealthOrRestart_ThenLeavePromotesOlderFromZero()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration older = h.Register("m", "older", "older.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration once = h.Register("m", "once", "once.wav", MusicPlayback.Once);
        h.Coordinator.SetActive(older.BackgroundId, true);
        FakeLoad olderLoad = h.Loader.Last;
        h.Coordinator.SetActive(once.BackgroundId, true);
        Assert.Equal(1, olderLoad.Preparation.CancelCount);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);
        Assert.Equal(once.BackgroundId, handle.Request.BackgroundId);
        MusicCoordinatorSnapshot started = h.Coordinator.GetSnapshot();
        long generation = started.Generation;
        Assert.Equal("playing", started.State);
        Assert.Equal(2, h.Loader.Loads.Count);

        h.Clock.Advance(1.0);
        handle.PositionSeconds = 1.0;
        h.Coordinator.Tick();
        handle.SetEngineOwnedTemporaryLevel(0.2f, false);
        h.Clock.Advance(1.0);
        handle.PositionSeconds = 2.0;
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot ducked = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", ducked.State);
        Assert.Equal(once.BackgroundId, ducked.BackgroundId);
        Assert.Equal(generation, ducked.Generation);
        Assert.Equal("Once", ducked.Playback);
        Assert.Equal(2.0, ducked.PositionSeconds);
        Assert.Equal(1.0f, ducked.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.False(ducked.EngineLevel.ChannelMute.GetValueOrDefault(true));
        Assert.Equal(0.2f, ducked.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(0, handle.StopCount);
        Assert.True(handle.Playing);
        Assert.Single(h.Backend.Starts);
        Assert.Empty(h.Log.Diagnostics);
        Assert.DoesNotContain(h.Observer.Observations, o => o.Kind == "natural_completed" || o.Kind == "playback_failed" || o.Kind == "playback_stopped");
        int observationsBeforeCompletion = h.Observer.Observations.Count;

        // Engine-owned mute remains reported while the real (fake-modeled) one-shot runs to its
        // natural end. The natural completion rule must still classify it as completed, retain
        // the designated owner and never promote the older candidate or reload anything.
        handle.SetEngineOwnedTemporaryLevel(0.0f, true);
        h.Clock.Advance(1.0);
        handle.PositionSeconds = 3.0;
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot muted = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", muted.State);
        Assert.Equal(generation, muted.Generation);
        Assert.Equal(3.0, muted.PositionSeconds);
        Assert.Equal(1.0f, muted.EngineLevel.ChannelVolume.GetValueOrDefault());
        Assert.True(muted.EngineLevel.ChannelMute.GetValueOrDefault());
        Assert.Equal(0.0f, muted.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(0, handle.StopCount);
        Assert.True(handle.Playing);

        h.Clock.Advance(2.0);
        handle.Playing = false;
        handle.PositionSeconds = 5.0;
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot completed = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", completed.State);
        Assert.Equal(once.BackgroundId, completed.BackgroundId);
        Assert.Equal(generation, completed.Generation);
        Assert.Equal("Once", completed.Playback);
        Assert.Equal(5.0, completed.PositionSeconds);
        Assert.NotNull(completed.EngineLevel);
        Assert.True(completed.EngineLevel.ChannelMute.GetValueOrDefault());
        Assert.Equal(0.0f, completed.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.Single(h.Backend.Starts);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Empty(h.Log.Diagnostics);
        Assert.Single(h.Observer.Observations, o => o.Kind == "natural_completed" && o.BackgroundId == once.BackgroundId && o.Generation == generation);
        Assert.Equal(observationsBeforeCompletion + 1, h.Observer.Observations.Count);
        Assert.DoesNotContain(h.Observer.Observations.Skip(observationsBeforeCompletion), o => o.Kind == "playback_failed" || o.Kind == "load_failed" || o.Kind == "owner_designated" || o.Kind == "playback_started");

        h.Coordinator.Tick();
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot resident = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", resident.State);
        Assert.Equal(once.BackgroundId, resident.BackgroundId);
        Assert.Equal(generation, resident.Generation);
        Assert.Single(h.Backend.Starts);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(1, handle.StopCount);
        Assert.Equal(5, handle.ObserveCount);
        Assert.Empty(h.Log.Diagnostics);

        handle.RestoreEngineOwnedNormalLevel();
        h.Coordinator.Tick();
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        Assert.Equal(5, handle.ObserveCount);
        Assert.Single(h.Backend.Starts);

        h.Coordinator.SetActive(once.BackgroundId, false);
        MusicCoordinatorSnapshot promotedLoading = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", promotedLoading.State);
        Assert.Equal(older.BackgroundId, promotedLoading.BackgroundId);
        Assert.Equal(3, h.Loader.Loads.Count);
        h.Loader.Last.CompleteSuccess(4.0);
        h.Coordinator.Tick();
        Assert.Equal(2, h.Backend.Handles.Count);
        FakeHandle promoted = h.Backend.Handles[1];
        Assert.Equal(older.BackgroundId, promoted.Request.BackgroundId);
        Assert.Equal(0.0, promoted.PositionSeconds);
        Assert.Equal(1, promoted.StartPlaybackCount);
        MusicCoordinatorSnapshot playingOlder = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playingOlder.State);
        Assert.Equal(older.BackgroundId, playingOlder.BackgroundId);
        Assert.Equal("Loop", playingOlder.Playback);
        Assert.Equal(1.0f, playingOlder.EngineLevel.ChannelAudibility.GetValueOrDefault());
        Assert.Empty(h.Log.Diagnostics);
    }
}

internal static class MusicTestAssertions
{
    public static bool ReleasedOrOwnedStill(this FakeHandle handle)
    {
        return !handle.Released && handle.Playing;
    }
}
