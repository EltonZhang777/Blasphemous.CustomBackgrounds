using Blasphemous.CustomBackgrounds.Music.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

// These are policy/adapter tests with a deterministic test double. They prove which control
// requests the coordinator issues and how it reports injected outcomes. They do not execute
// FMOD, original-music emitters, channel groups or any production audio suppression.
public class MusicSuppressionTests
{
    private static CoordinatorHarness NewHarness(FakeSuppressionAdapter? adapter = null)
    {
        return new CoordinatorHarness(
            Path.Combine(Path.GetTempPath(), "music-suppression-slot-no-io-" + Guid.NewGuid().ToString("N")),
            adapter);
    }

    private static MusicObservation LastGate(CoordinatorHarness h)
    {
        return h.Observer.Observations.Last(o => o.Kind == "suppression_gate");
    }

    private static MusicObservation LastObservation(CoordinatorHarness h, string kind)
    {
        return h.Observer.Observations.Last(o => o.Kind == kind);
    }

    [Fact]
    public void UnarmedProductionDefault_IsPolicyOnly_IssuesNoRequestAndNeverClaimsApplied()
    {
        CoordinatorHarness h = NewHarness();
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);

        h.Coordinator.SetActive(requested.BackgroundId, true);
        Assert.Empty(h.Loader.Loads.Last().Produced);
        MusicObservation loadingGate = LastGate(h);
        Assert.True(loadingGate.SuppressionRequested);
        Assert.False(loadingGate.SuppressionPermitted);
        Assert.False(loadingGate.SuppressionApplied);
        Assert.Null(loadingGate.SuppressionOperation);
        Assert.Null(loadingGate.SuppressionOutcome);
        Assert.Equal("not-permitted", loadingGate.State);

        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);

        MusicCoordinatorSnapshot open = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", open.State);
        Assert.True(open.SuppressionRequested);
        Assert.True(open.SuppressionPermitted);
        Assert.False(open.SuppressionApplied);
        Assert.Equal("permitted-policy-only", open.SuppressionState);
        Assert.Null(open.SuppressionOperation);
        Assert.Equal("not-armed", open.SuppressionOutcome);
        Assert.Contains("no control request was issued", open.SuppressionDetail);

        MusicObservation openGate = LastGate(h);
        Assert.Equal(requested.BackgroundId, openGate.BackgroundId);
        Assert.True(openGate.SuppressionRequested);
        Assert.True(openGate.SuppressionPermitted);
        Assert.False(openGate.SuppressionApplied);
        Assert.Null(openGate.SuppressionOperation);
        Assert.Equal("not-armed", openGate.SuppressionOutcome);
        Assert.Equal("permitted-policy-only", openGate.State);
        Assert.False(openGate.Success);

        int gateCount = h.Observer.Observations.Count(o => o.Kind == "suppression_gate");
        h.Coordinator.Tick();
        Assert.True(h.Coordinator.GetSnapshot().SuppressionPermitted);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.Equal(gateCount, h.Observer.Observations.Count(o => o.Kind == "suppression_gate"));
        Assert.Same(openGate, LastGate(h));
        Assert.False(LastGate(h).Success);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        MusicCoordinatorSnapshot closed = h.Coordinator.GetSnapshot();
        Assert.False(closed.SuppressionRequested);
        Assert.False(closed.SuppressionPermitted);
        Assert.False(closed.SuppressionApplied);
        Assert.Equal("not-permitted", closed.SuppressionState);
        Assert.Null(closed.SuppressionOperation);
        Assert.Null(closed.SuppressionOutcome);
        MusicObservation closedGate = LastGate(h);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Null(closedGate.SuppressionOperation);
        Assert.Null(closedGate.SuppressionOutcome);
        Assert.Equal("not-permitted", closedGate.State);
        Assert.True(closedGate.Success);
        Assert.Equal(1, handle.StopCount);
        Assert.All(h.Observer.Observations, o => Assert.NotEqual(true, o.SuppressionApplied));
    }

    [Fact]
    public void ConfirmedAdapterSuppression_OpensOnlyAfterCustomStart_AndReleasesTheSameRequestOnDeactivation()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);

        h.Coordinator.SetActive(requested.BackgroundId, true);
        Assert.Empty(adapter.Calls);
        MusicCoordinatorSnapshot loading = h.Coordinator.GetSnapshot();
        Assert.True(loading.SuppressionRequested);
        Assert.False(loading.SuppressionPermitted);
        Assert.False(loading.SuppressionApplied);
        Assert.Null(loading.SuppressionOperation);
        Assert.Null(loading.SuppressionOutcome);
        Assert.Equal("not-permitted", loading.SuppressionState);

        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        FakeHandle handle = Assert.Single(h.Backend.Handles);
        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        FakeSuppressionCall suppress = Assert.Single(adapter.Calls);
        Assert.Equal("suppress", suppress.Operation);
        Assert.Equal(requested.BackgroundId, suppress.Request.BackgroundId);
        Assert.Equal(playing.Generation, suppress.Request.Generation);
        Assert.Equal(MusicSuppressionOutcome.Applied, suppress.Result!.Outcome);
        Assert.Equal("playing", playing.State);
        Assert.True(playing.SuppressionRequested);
        Assert.True(playing.SuppressionPermitted);
        Assert.True(playing.SuppressionApplied);
        Assert.Equal("applied", playing.SuppressionState);
        Assert.Equal("suppress", playing.SuppressionOperation);
        Assert.Equal("applied", playing.SuppressionOutcome);
        Assert.Contains("per-source suppression is confirmed", playing.SuppressionDetail);

        MusicObservation openGate = LastGate(h);
        Assert.Equal(requested.BackgroundId, openGate.BackgroundId);
        Assert.Equal(playing.Generation, openGate.Generation);
        Assert.True(openGate.SuppressionRequested);
        Assert.True(openGate.SuppressionPermitted);
        Assert.True(openGate.SuppressionApplied);
        Assert.Equal("suppress", openGate.SuppressionOperation);
        Assert.Equal("applied", openGate.SuppressionOutcome);
        Assert.Equal("applied", openGate.State);
        Assert.True(openGate.Success);

        h.Coordinator.Tick();
        Assert.Single(adapter.Calls);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        Assert.Equal(2, adapter.Calls.Count);
        FakeSuppressionCall release = adapter.Calls[1];
        Assert.Equal("release", release.Operation);
        Assert.Same(suppress.Request, release.Request);
        Assert.Equal(MusicSuppressionOutcome.Released, release.Result!.Outcome);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).ToArray());

        MusicCoordinatorSnapshot closed = h.Coordinator.GetSnapshot();
        Assert.Equal("none", closed.State);
        Assert.False(closed.SuppressionRequested);
        Assert.False(closed.SuppressionPermitted);
        Assert.False(closed.SuppressionApplied);
        Assert.Equal("released", closed.SuppressionState);
        Assert.Equal("release", closed.SuppressionOperation);
        Assert.Equal("released", closed.SuppressionOutcome);
        Assert.Contains("no engine snapshot was restored", closed.SuppressionDetail);

        MusicObservation closedGate = LastGate(h);
        Assert.Equal(requested.BackgroundId, closedGate.BackgroundId);
        Assert.Equal(playing.Generation, closedGate.Generation);
        Assert.True(closedGate.SuppressionRequested);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Equal("release", closedGate.SuppressionOperation);
        Assert.Equal("released", closedGate.SuppressionOutcome);
        Assert.Equal("released", closedGate.State);
        Assert.True(closedGate.Success);
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Backend.Starts);
        Assert.Single(adapter.Calls, c => c.Operation == "suppress");
    }

    [Fact]
    public void Loop_GameOwnedTemporaryDuckingAndMuting_KeepGateOpenWithoutReissueOrLevelWrites()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "loop", "loop.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 30.0);
        long generation = h.Coordinator.GetSnapshot().Generation;
        Assert.Single(adapter.Calls);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);

        // The game temporarily attenuates and then mutes the custom channel. These are writes to
        // the fake custom handle only, modeling engine-owned level changes, never a mix command.
        handle.SetEngineOwnedTemporaryLevel(0.25f, false, 1.0f);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot ducked = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", ducked.State);
        Assert.True(ducked.SuppressionPermitted);
        Assert.True(ducked.SuppressionApplied);
        Assert.Equal("applied", ducked.SuppressionState);
        Assert.Equal(generation, ducked.Generation);
        Assert.Single(adapter.Calls);
        Assert.Equal("suppress", adapter.Calls[0].Operation);
        Assert.Equal(0.25f, handle.EngineOwnedChannelAudibility);
        Assert.Equal(1.0f, handle.EngineOwnedChannelVolume);
        Assert.False(handle.EngineOwnedChannelMute);
        Assert.Equal(1, handle.EngineOwnedLevelChangeCount);
        Assert.Equal(0, handle.StopCount);

        handle.SetEngineOwnedTemporaryLevel(0.0f, true, 0.2f);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot muted = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", muted.State);
        Assert.True(muted.SuppressionPermitted);
        Assert.True(muted.SuppressionApplied);
        Assert.Equal(generation, muted.Generation);
        Assert.Single(adapter.Calls);
        Assert.Equal(0.0f, handle.EngineOwnedChannelAudibility);
        Assert.Equal(0.2f, handle.EngineOwnedChannelVolume);
        Assert.True(handle.EngineOwnedChannelMute);
        Assert.Equal(2, handle.EngineOwnedLevelChangeCount);

        handle.RestoreEngineOwnedNormalLevel();
        h.Coordinator.Tick();
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.Single(adapter.Calls);
        Assert.Equal(3, handle.EngineOwnedLevelChangeCount);
        Assert.Equal(1.0f, handle.EngineOwnedChannelVolume);
        Assert.False(handle.EngineOwnedChannelMute);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).ToArray());
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).Distinct().ToArray());
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionPermitted);
        Assert.Equal(2, adapter.Calls.Count);
    }

    [Fact]
    public void Once_NaturalCompletionRetainsOpenAppliedGate_WithoutReissueOrReplay_UntilDeactivation()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "once", "once.wav", MusicPlayback.Once, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        MusicCoordinatorSnapshot started = h.Coordinator.GetSnapshot();
        Assert.True(started.SuppressionApplied);
        Assert.Single(adapter.Calls);

        h.Clock.Advance(5.0);
        handle.PositionSeconds = 5.0;
        handle.Playing = false;
        h.Coordinator.Tick();

        MusicCoordinatorSnapshot completed = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", completed.State);
        Assert.Equal(started.Generation, completed.Generation);
        Assert.True(completed.SuppressionRequested);
        Assert.True(completed.SuppressionPermitted);
        Assert.True(completed.SuppressionApplied);
        Assert.Equal("applied", completed.SuppressionState);
        Assert.Equal("suppress", completed.SuppressionOperation);
        Assert.Equal("applied", completed.SuppressionOutcome);
        MusicObservation natural = Assert.Single(h.Observer.Observations, o => o.Kind == "natural_completed");
        Assert.True(natural.SuppressionApplied);
        Assert.Equal("completed-silent-owner-retained", natural.State);
        Assert.Single(adapter.Calls);
        Assert.Equal("suppress", adapter.Calls[0].Operation);
        Assert.True(handle.Released);
        Assert.Equal(1, handle.StopCount);
        Assert.Single(h.Backend.Starts);

        h.Coordinator.Tick();
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.Single(adapter.Calls);
        Assert.Equal(1, handle.StopCount);
        Assert.Equal(1, handle.StartPlaybackCount);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).ToArray());
        Assert.Same(adapter.Calls[0].Request, adapter.Calls[1].Request);
        MusicCoordinatorSnapshot closed = h.Coordinator.GetSnapshot();
        Assert.Equal("none", closed.State);
        Assert.False(closed.SuppressionPermitted);
        Assert.False(closed.SuppressionApplied);
        Assert.Equal("released", closed.SuppressionState);
        Assert.Equal(1, handle.StopCount);
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Single(h.Backend.Starts);
    }

    [Fact]
    public void RuntimeFailure_WithdrawsSuppressionImmediately_EvenWhileCustomCleanupIsRetained()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "fault", "fault.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);
        handle.CleanupFailureStages.Enqueue("channel");
        handle.ForcedObservation = MusicPlaybackObservation.Error("injected runtime playback fault");

        h.Coordinator.Tick();

        MusicCoordinatorSnapshot failed = h.Coordinator.GetSnapshot();
        Assert.Equal("none", failed.State);
        Assert.False(failed.SuppressionRequested);
        Assert.False(failed.SuppressionPermitted);
        Assert.False(failed.SuppressionApplied);
        Assert.Equal("released", failed.SuppressionState);
        Assert.Equal("release", failed.SuppressionOperation);
        Assert.Equal("released", failed.SuppressionOutcome);
        Assert.Equal(1, handle.StopCount);
        Assert.False(handle.ChannelStopped);
        Assert.True(failed.HasRetainedCleanup);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).ToArray());
        Assert.Same(adapter.Calls[0].Request, adapter.Calls[1].Request);

        MusicObservation gate = LastGate(h);
        Assert.False(gate.SuppressionPermitted);
        Assert.False(gate.SuppressionApplied);
        Assert.Equal("release", gate.SuppressionOperation);
        Assert.Equal("released", gate.SuppressionOutcome);
        Assert.Equal("released", gate.State);
        int gateIndex = h.Observer.Observations.FindIndex(o => ReferenceEquals(o, gate));
        int failedIndex = h.Observer.Observations.FindIndex(o => o.Kind == "playback_failed");
        Assert.True(gateIndex >= 0 && failedIndex > gateIndex);
        Assert.False(LastObservation(h, "playback_failed").SuppressionApplied);

        h.Coordinator.Shutdown();
        Assert.True(handle.Released);
        Assert.False(h.Coordinator.GetSnapshot().HasRetainedCleanup);
        Assert.Equal(2, adapter.Calls.Count);
    }

    [Fact]
    public void Supersession_WithdrawsOldOwnerAndHonorsEachReplacementOwnSetting()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration a = h.Register("m", "a", "a.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handleA = h.ActivateAndStart(a.BackgroundId, 5.0);
        long generationA = h.Coordinator.GetSnapshot().Generation;
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);

        MusicDeclarationRegistration b = h.Register("m", "b", "b.mp3", MusicPlayback.Loop, suppress: false);
        h.Coordinator.SetActive(b.BackgroundId, true);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(c => c.Operation).ToArray());
        Assert.Equal(a.BackgroundId, adapter.Calls[0].Request.BackgroundId);
        Assert.Equal(generationA, adapter.Calls[0].Request.Generation);
        Assert.Same(adapter.Calls[0].Request, adapter.Calls[1].Request);
        Assert.Equal(1, handleA.StopCount);
        MusicCoordinatorSnapshot bLoading = h.Coordinator.GetSnapshot();
        Assert.Equal(b.BackgroundId, bLoading.BackgroundId);
        Assert.Equal("loading", bLoading.State);
        Assert.False(bLoading.SuppressionRequested);
        Assert.False(bLoading.SuppressionPermitted);
        Assert.False(bLoading.SuppressionApplied);
        Assert.Equal("not-permitted", bLoading.SuppressionState);
        Assert.Null(bLoading.SuppressionOutcome);

        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot bPlaying = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", bPlaying.State);
        Assert.Equal(b.BackgroundId, bPlaying.BackgroundId);
        Assert.False(bPlaying.SuppressionRequested);
        Assert.False(bPlaying.SuppressionPermitted);
        Assert.False(bPlaying.SuppressionApplied);
        Assert.Equal("not-permitted", bPlaying.SuppressionState);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal(2, h.Backend.Handles.Count);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);

        h.Coordinator.SetActive(b.BackgroundId, false);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        // Stopping the newer owner promotes the still-active older resident. Its channel has not
        // started again, so its own true setting cannot re-open the gate or issue any request.
        MusicCoordinatorSnapshot aReloading = h.Coordinator.GetSnapshot();
        Assert.Equal(a.BackgroundId, aReloading.BackgroundId);
        Assert.Equal("loading", aReloading.State);
        Assert.True(aReloading.SuppressionRequested);
        Assert.False(aReloading.SuppressionPermitted);
        Assert.False(aReloading.SuppressionApplied);
        Assert.Equal("not-permitted", aReloading.SuppressionState);
        Assert.Equal(2, adapter.Calls.Count);

        h.Coordinator.SetActive(a.BackgroundId, false);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal("none", h.Coordinator.GetSnapshot().State);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionRequested);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionPermitted);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);

        MusicDeclarationRegistration c = h.Register("m", "c", "c.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handleC = h.ActivateAndStart(c.BackgroundId, 5.0);
        long generationC = h.Coordinator.GetSnapshot().Generation;
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Equal("suppress", adapter.Calls[2].Operation);
        Assert.Equal(c.BackgroundId, adapter.Calls[2].Request.BackgroundId);
        Assert.Equal(generationC, adapter.Calls[2].Request.Generation);
        Assert.NotEqual(generationA, generationC);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);

        MusicDeclarationRegistration d = h.Register("m", "d", "d.mp3", MusicPlayback.Loop);
        h.Coordinator.SetActive(d.BackgroundId, true);
        Assert.Equal(new[] { "suppress", "release", "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
        Assert.Same(adapter.Calls[2].Request, adapter.Calls[3].Request);
        Assert.Equal(1, handleC.StopCount);
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot dPlaying = h.Coordinator.GetSnapshot();
        Assert.Equal(d.BackgroundId, dPlaying.BackgroundId);
        Assert.Equal("playing", dPlaying.State);
        Assert.False(dPlaying.SuppressionRequested);
        Assert.False(dPlaying.SuppressionPermitted);
        Assert.False(dPlaying.SuppressionApplied);
        Assert.Equal(4, adapter.Calls.Count);
        Assert.Equal(4, h.Backend.Handles.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NonOwnerThenPromotedOwner_UsesItsOwnSettingOnlyAfterItsOwnChannelStarts(bool olderSuppresses)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration older = h.Register("m", "older", "older.mp3", MusicPlayback.Loop, suppress: olderSuppresses);
        h.Coordinator.SetActive(older.BackgroundId, true);
        Assert.Empty(adapter.Calls);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);

        MusicDeclarationRegistration newer = h.Register("m", "newer", "newer.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle newerHandle = h.ActivateAndStart(newer.BackgroundId, 5.0);
        long newerGeneration = h.Coordinator.GetSnapshot().Generation;
        FakeSuppressionCall first = Assert.Single(adapter.Calls);
        Assert.Equal("suppress", first.Operation);
        Assert.Equal(newer.BackgroundId, first.Request.BackgroundId);
        Assert.Equal(newerGeneration, first.Request.Generation);
        MusicCoordinatorSnapshot newerPlaying = h.Coordinator.GetSnapshot();
        Assert.Equal(newer.BackgroundId, newerPlaying.BackgroundId);
        Assert.True(newerPlaying.SuppressionApplied);
        Assert.Contains(older.BackgroundId, newerPlaying.ActiveBackgroundIds);
        Assert.NotEqual(older.BackgroundId, newerPlaying.BackgroundId);

        h.Coordinator.SetActive(newer.BackgroundId, false);
        Assert.Equal(1, newerHandle.StopCount);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
        Assert.Same(first.Request, adapter.Calls[1].Request);
        MusicCoordinatorSnapshot olderLoading = h.Coordinator.GetSnapshot();
        Assert.Equal(older.BackgroundId, olderLoading.BackgroundId);
        Assert.Equal("loading", olderLoading.State);
        Assert.Equal(olderSuppresses, olderLoading.SuppressionRequested);
        Assert.False(olderLoading.SuppressionPermitted);
        Assert.False(olderLoading.SuppressionApplied);
        Assert.Equal(2, adapter.Calls.Count);

        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot olderPlaying = h.Coordinator.GetSnapshot();
        Assert.Equal(older.BackgroundId, olderPlaying.BackgroundId);
        Assert.Equal("playing", olderPlaying.State);
        Assert.Equal(olderSuppresses, olderPlaying.SuppressionRequested);
        Assert.Equal(olderSuppresses, olderPlaying.SuppressionPermitted);
        Assert.Equal(olderSuppresses, olderPlaying.SuppressionApplied);
        Assert.NotEqual(newerGeneration, olderPlaying.Generation);
        Assert.Equal(2, h.Backend.Starts.Count);
        Assert.Equal(olderSuppresses ? 3 : 2, adapter.Calls.Count);

        if (olderSuppresses)
        {
            FakeSuppressionCall promoted = adapter.Calls[2];
            Assert.Equal("suppress", promoted.Operation);
            Assert.Equal(older.BackgroundId, promoted.Request.BackgroundId);
            Assert.Equal(olderPlaying.Generation, promoted.Request.Generation);
            Assert.NotSame(first.Request, promoted.Request);
            Assert.Equal("applied", olderPlaying.SuppressionState);
        }
        else
        {
            Assert.Equal("not-permitted", olderPlaying.SuppressionState);
            Assert.Null(olderPlaying.SuppressionOutcome);
        }

        h.Coordinator.SetActive(older.BackgroundId, false);
        Assert.Equal(olderSuppresses ? 4 : 2, adapter.Calls.Count);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionPermitted);
        if (olderSuppresses)
        {
            Assert.Equal(new[] { "suppress", "release", "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
            Assert.Same(adapter.Calls[2].Request, adapter.Calls[3].Request);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclarationForNonOwner_WhileAnotherOwnerIsApplied_ReportsItsOwnNotAppliedState(bool declaresSuppression)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration a = h.Register("m", "owner-a", "owner-a.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handleA = h.ActivateAndStart(a.BackgroundId, 5.0);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);
        FakeSuppressionCall suppressA = Assert.Single(adapter.Calls);
        Assert.Equal("suppress", suppressA.Operation);

        MusicDeclarationRegistration b = h.Register("m", "declared-b", "declared-b.mp3", MusicPlayback.Loop, suppress: declaresSuppression);
        MusicObservation declarationB = LastObservation(h, "declaration_registered");
        Assert.Equal(b.BackgroundId, declarationB.BackgroundId);
        Assert.Null(declarationB.Generation);
        Assert.Null(declarationB.Source);
        Assert.Equal("valid", declarationB.State);
        Assert.True(declarationB.Success);
        Assert.Equal(declaresSuppression, declarationB.SuppressionRequested);
        Assert.False(declarationB.SuppressionApplied);

        // Registering B neither moves ownership nor changes A's confirmed policy state, custom
        // playback or the set of control requests.
        MusicCoordinatorSnapshot stillA = h.Coordinator.GetSnapshot();
        Assert.Equal(a.BackgroundId, stillA.BackgroundId);
        Assert.True(stillA.SuppressionRequested);
        Assert.True(stillA.SuppressionPermitted);
        Assert.True(stillA.SuppressionApplied);
        Assert.Equal("applied", stillA.SuppressionState);
        Assert.Same(suppressA, Assert.Single(adapter.Calls));
        Assert.Equal(1, handleA.StartPlaybackCount);
        Assert.Equal(0, handleA.StopCount);
        Assert.False(handleA.Released);
    }

    [Fact]
    public void InvalidSilentAndNeverStartedDeclarations_DoNotIssueSuppressionRequests()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration invalid = h.RegisterInvalid("m", "invalid", "injected invalid declaration");
        Assert.False(invalid.SuppressVanillaMusic);
        h.Coordinator.SetActive(invalid.BackgroundId, true);
        Assert.Empty(adapter.Calls);

        MusicDeclarationRegistration silent = h.RegisterSilent("m", "silent");
        Assert.False(silent.SuppressVanillaMusic);
        h.Coordinator.SetActive(silent.BackgroundId, true);
        Assert.Empty(adapter.Calls);

        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);
        h.Coordinator.SetActive(requested.BackgroundId, true);
        Assert.Empty(adapter.Calls);
        MusicCoordinatorSnapshot loading = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", loading.State);
        Assert.True(loading.SuppressionRequested);
        Assert.False(loading.SuppressionPermitted);
        Assert.False(loading.SuppressionApplied);

        h.Backend.FailNextError = "injected start failure";
        h.Loader.Last.CompleteSuccess(5.0);
        h.Coordinator.Tick();
        Assert.Empty(adapter.Calls);
        Assert.Empty(h.Backend.Handles);
        MusicCoordinatorSnapshot failed = h.Coordinator.GetSnapshot();
        Assert.Equal("none", failed.State);
        Assert.False(failed.SuppressionRequested);
        Assert.False(failed.SuppressionPermitted);
        Assert.False(failed.SuppressionApplied);
        Assert.All(h.Observer.Observations, o => Assert.NotEqual(true, o.SuppressionApplied));
    }

    [Fact]
    public void AdapterNotArmed_ReportsNoAppliedState_AndDoesNotReleaseControlsItNeverIntroduced()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        adapter.SuppressResults.Enqueue(MusicSuppressionResult.NotArmed("injected: no verified per-source actuator"));
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "unarmed", "unarmed.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);

        MusicCoordinatorSnapshot open = h.Coordinator.GetSnapshot();
        Assert.True(open.SuppressionRequested);
        Assert.True(open.SuppressionPermitted);
        Assert.False(open.SuppressionApplied);
        Assert.Equal("not-armed", open.SuppressionState);
        Assert.Equal("suppress", open.SuppressionOperation);
        Assert.Equal("not-armed", open.SuppressionOutcome);
        Assert.Contains("injected: no verified per-source actuator", open.SuppressionDetail);
        MusicObservation gate = LastGate(h);
        Assert.Equal("suppress", gate.SuppressionOperation);
        Assert.Equal("not-armed", gate.SuppressionOutcome);
        Assert.Equal("not-armed", gate.State);
        Assert.False(gate.SuppressionApplied);
        Assert.False(gate.Success);
        Assert.Single(adapter.Calls);

        handle.SetEngineOwnedTemporaryLevel(0.0f, true, 0.0f);
        h.Coordinator.Tick();
        Assert.True(h.Coordinator.GetSnapshot().SuppressionPermitted);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.Single(adapter.Calls);
        Assert.Same(gate, LastGate(h));
        Assert.False(LastGate(h).Success);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        Assert.Single(adapter.Calls);
        Assert.Equal("suppress", adapter.Calls[0].Operation);
        MusicCoordinatorSnapshot closed = h.Coordinator.GetSnapshot();
        Assert.False(closed.SuppressionPermitted);
        Assert.False(closed.SuppressionApplied);
        Assert.Equal("not-permitted", closed.SuppressionState);
        Assert.Null(closed.SuppressionOutcome);
        MusicObservation closedGate = LastGate(h);
        Assert.Equal("not-permitted", closedGate.State);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Null(closedGate.SuppressionOperation);
        Assert.Null(closedGate.SuppressionOutcome);
        Assert.True(closedGate.Success);
        Assert.Equal(1, handle.StopCount);
    }

    [Fact]
    public void UnrequestedOwner_NotPermittedGate_RemainsSuccessfulAndIssuesNoControlWork()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration plain = h.Register("m", "plain", "plain.mp3", MusicPlayback.Loop, suppress: false);
        FakeHandle handle = h.ActivateAndStart(plain.BackgroundId, 5.0);

        MusicCoordinatorSnapshot playing = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", playing.State);
        Assert.False(playing.SuppressionRequested);
        Assert.False(playing.SuppressionPermitted);
        Assert.False(playing.SuppressionApplied);
        Assert.Equal("not-permitted", playing.SuppressionState);
        Assert.Null(playing.SuppressionOperation);
        Assert.Null(playing.SuppressionOutcome);
        MusicObservation gate = LastGate(h);
        Assert.Equal(plain.BackgroundId, gate.BackgroundId);
        Assert.False(gate.SuppressionRequested);
        Assert.False(gate.SuppressionPermitted);
        Assert.False(gate.SuppressionApplied);
        Assert.Equal("not-permitted", gate.State);
        Assert.Null(gate.SuppressionOperation);
        Assert.Null(gate.SuppressionOutcome);
        Assert.True(gate.Success);
        Assert.Empty(adapter.Calls);

        h.Coordinator.Tick();
        Assert.Same(gate, LastGate(h));
        Assert.True(LastGate(h).Success);
        Assert.Empty(adapter.Calls);

        h.Coordinator.SetActive(plain.BackgroundId, false);
        Assert.Equal(1, handle.StopCount);
        Assert.Empty(adapter.Calls);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionPermitted);
        Assert.False(h.Coordinator.GetSnapshot().SuppressionApplied);
        Assert.Equal("not-permitted", h.Coordinator.GetSnapshot().SuppressionState);
        Assert.Same(gate, LastGate(h));
    }

    [Fact]
    public void InvalidOpenArguments_ThrowBeforeMutatingPolicyState_AndLaterValidCallsStillWork()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        MusicSuppressionPolicy fresh = new MusicSuppressionPolicy(adapter);

        Assert.Throws<ArgumentException>(() => fresh.Observe(true, null, 1));
        Assert.Throws<ArgumentException>(() => fresh.Observe(true, "", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => fresh.Observe(true, "owner", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => fresh.Observe(true, "owner", null));
        Assert.Throws<ArgumentOutOfRangeException>(() => fresh.Observe(true, "owner", -2));
        Assert.Empty(adapter.Calls);
        Assert.False(fresh.Applied);
        Assert.Equal("not-permitted", fresh.State);
        Assert.Null(fresh.Operation);
        Assert.Null(fresh.Outcome);
        Assert.Null(fresh.Detail);
        Assert.True(fresh.Success);

        fresh.Observe(true, "owner", 7);
        FakeSuppressionCall suppress = Assert.Single(adapter.Calls);
        Assert.Equal("suppress", suppress.Operation);
        Assert.Equal("owner", suppress.Request.BackgroundId);
        Assert.Equal(7, suppress.Request.Generation);
        Assert.True(fresh.Applied);
        Assert.Equal("applied", fresh.State);
        Assert.Equal("suppress", fresh.Operation);
        Assert.Equal("applied", fresh.Outcome);
        Assert.True(fresh.Success);
        string appliedDetail = fresh.Detail;

        Assert.Throws<ArgumentException>(() => fresh.Observe(true, "", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => fresh.Observe(true, "owner", 0));
        Assert.Single(adapter.Calls);
        Assert.True(fresh.Applied);
        Assert.Equal("applied", fresh.State);
        Assert.Equal("suppress", fresh.Operation);
        Assert.Equal("applied", fresh.Outcome);
        Assert.Equal(appliedDetail, fresh.Detail);
        Assert.True(fresh.Success);

        fresh.Observe(true, "owner", 7);
        Assert.Single(adapter.Calls);
        fresh.Observe(false, null, null);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
        Assert.Same(suppress.Request, adapter.Calls[1].Request);
        Assert.False(fresh.Applied);
        Assert.Equal("released", fresh.State);
        Assert.Equal("release", fresh.Operation);
        Assert.Equal("released", fresh.Outcome);
        Assert.True(fresh.Success);

        // The production default also validates before touching the policy, then remains an
        // honest unsuccessful policy-only open rather than claiming suppression was applied.
        MusicSuppressionPolicy unarmed = new MusicSuppressionPolicy(null);
        Assert.Throws<ArgumentException>(() => unarmed.Observe(true, "", 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => unarmed.Observe(true, "owner", 0));
        Assert.False(unarmed.Applied);
        Assert.Equal("not-permitted", unarmed.State);
        Assert.Null(unarmed.Operation);
        Assert.Null(unarmed.Outcome);
        Assert.Null(unarmed.Detail);
        Assert.True(unarmed.Success);

        unarmed.Observe(true, "owner", 3);
        Assert.False(unarmed.Applied);
        Assert.Equal("permitted-policy-only", unarmed.State);
        Assert.Null(unarmed.Operation);
        Assert.Equal("not-armed", unarmed.Outcome);
        Assert.False(unarmed.Success);
        string unarmedDetail = unarmed.Detail;
        Assert.Equal(2, adapter.Calls.Count);

        Assert.Throws<ArgumentException>(() => unarmed.Observe(true, "", 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => unarmed.Observe(true, "owner", 0));
        Assert.False(unarmed.Applied);
        Assert.Equal("permitted-policy-only", unarmed.State);
        Assert.Null(unarmed.Operation);
        Assert.Equal("not-armed", unarmed.Outcome);
        Assert.Equal(unarmedDetail, unarmed.Detail);
        Assert.False(unarmed.Success);
        Assert.Equal(2, adapter.Calls.Count);
    }

    [Theory]
    [InlineData(0, "suppress-failed", "failed", "injected apply failure")]
    [InlineData(1, "suppress-unknown", "unknown", "could not establish")]
    [InlineData(2, "suppress-unknown", "unknown", "InvalidOperationException")]
    [InlineData(3, "suppress-unknown", "unknown", "not a valid suppress outcome")]
    [InlineData(4, "suppress-unknown", "unknown", "no suppress result")]
    public void SuppressWithoutConfirmation_NeverClaimsApplied_AndRequestsWithdrawalOnClose(int mode, string expectedState, string expectedOutcome, string detailFragment)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        switch (mode)
        {
            case 0:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Failure("injected apply failure"));
                break;
            case 1:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Unknown("injected unknown apply outcome"));
                break;
            case 2:
                adapter.SuppressException = new InvalidOperationException("injected adapter throw");
                break;
            case 3:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Released("wrong phase for suppress"));
                break;
            default:
                adapter.SuppressResults.Enqueue(null);
                break;
        }

        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        MusicCoordinatorSnapshot uncertain = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", uncertain.State);
        Assert.True(uncertain.SuppressionRequested);
        Assert.True(uncertain.SuppressionPermitted);
        Assert.Null(uncertain.SuppressionApplied);
        Assert.Equal(expectedState, uncertain.SuppressionState);
        Assert.Equal("suppress", uncertain.SuppressionOperation);
        Assert.Equal(expectedOutcome, uncertain.SuppressionOutcome);
        Assert.Contains(detailFragment, uncertain.SuppressionDetail);
        MusicObservation gate = LastGate(h);
        Assert.True(gate.SuppressionPermitted);
        Assert.Null(gate.SuppressionApplied);
        Assert.Equal(expectedState, gate.State);
        Assert.Equal("suppress", gate.SuppressionOperation);
        Assert.Equal(expectedOutcome, gate.SuppressionOutcome);
        Assert.False(gate.Success);
        Assert.Contains(detailFragment, gate.Detail);
        FakeSuppressionCall suppress = Assert.Single(adapter.Calls);
        Assert.Equal("suppress", suppress.Operation);
        Assert.Equal(requested.BackgroundId, suppress.Request.BackgroundId);
        Assert.Equal(uncertain.Generation, suppress.Request.Generation);

        h.Coordinator.Tick();
        Assert.Single(adapter.Calls);
        Assert.True(handle.Playing);
        Assert.Null(h.Coordinator.GetSnapshot().SuppressionApplied);

        h.Coordinator.SetActive(requested.BackgroundId, false);
        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
        Assert.Same(suppress.Request, adapter.Calls[1].Request);
        MusicCoordinatorSnapshot closed = h.Coordinator.GetSnapshot();
        Assert.False(closed.SuppressionPermitted);
        Assert.False(closed.SuppressionApplied);
        Assert.Equal("released", closed.SuppressionState);
        Assert.Equal("release", closed.SuppressionOperation);
        Assert.Equal("released", closed.SuppressionOutcome);
        MusicObservation closedGate = LastGate(h);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Equal("release", closedGate.SuppressionOperation);
        Assert.Equal("released", closedGate.SuppressionOutcome);
        Assert.True(closedGate.Success);
        Assert.Equal(1, handle.StopCount);
    }

    [Theory]
    [InlineData(0, "release-failed", "failed", "injected release failure")]
    [InlineData(1, "release-unknown", "unknown", "injected unknown release outcome")]
    [InlineData(2, "release-unknown", "unknown", "InvalidOperationException")]
    [InlineData(3, "release-unknown", "unknown", "cannot confirm withdrawal")]
    [InlineData(4, "release-unknown", "unknown", "cannot confirm withdrawal")]
    [InlineData(5, "release-unknown", "unknown", "no release result")]
    public void ReleaseWithoutConfirmation_ClosesGateButReportsUnknown_AndNeverKeepsAppliedTrue(int mode, string expectedState, string expectedOutcome, string detailFragment)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        switch (mode)
        {
            case 0:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected release failure"));
                break;
            case 1:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Unknown("injected unknown release outcome"));
                break;
            case 2:
                adapter.ReleaseException = new InvalidOperationException("injected release throw");
                break;
            case 3:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.NotArmed("wrong phase for release"));
                break;
            case 4:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Applied("wrong phase for release"));
                break;
            default:
                adapter.ReleaseResults.Enqueue(null);
                break;
        }

        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "requested", "req.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);
        MusicSuppressionRequest originalRequest = adapter.Calls[0].Request;

        h.Coordinator.SetActive(requested.BackgroundId, false);
        MusicCoordinatorSnapshot uncertain = h.Coordinator.GetSnapshot();
        Assert.Equal("none", uncertain.State);
        Assert.False(uncertain.SuppressionRequested);
        Assert.False(uncertain.SuppressionPermitted);
        Assert.Null(uncertain.SuppressionApplied);
        Assert.Equal(expectedState, uncertain.SuppressionState);
        Assert.Equal("release", uncertain.SuppressionOperation);
        Assert.Equal(expectedOutcome, uncertain.SuppressionOutcome);
        Assert.Contains(detailFragment, uncertain.SuppressionDetail);
        MusicObservation gate = LastGate(h);
        Assert.False(gate.SuppressionPermitted);
        Assert.Null(gate.SuppressionApplied);
        Assert.Equal(expectedState, gate.State);
        Assert.Equal("release", gate.SuppressionOperation);
        Assert.Equal(expectedOutcome, gate.SuppressionOutcome);
        Assert.False(gate.Success);
        Assert.Contains(detailFragment, gate.Detail);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal("release", adapter.Calls[1].Operation);
        Assert.Same(originalRequest, adapter.Calls[1].Request);
        Assert.Equal(1, handle.StopCount);

        // A later unrequested resident must neither reuse the old claimed state nor issue a new
        // control request. The unresolved withdrawal stays visible as null/unknown telemetry.
        MusicDeclarationRegistration later = h.Register("m", "later", "later.mp3", MusicPlayback.Loop, suppress: false);
        FakeHandle laterHandle = h.ActivateAndStart(later.BackgroundId, 5.0);
        MusicCoordinatorSnapshot residual = h.Coordinator.GetSnapshot();
        Assert.Equal(later.BackgroundId, residual.BackgroundId);
        Assert.Equal("playing", residual.State);
        Assert.False(residual.SuppressionRequested);
        Assert.False(residual.SuppressionPermitted);
        Assert.Null(residual.SuppressionApplied);
        Assert.Equal(expectedState, residual.SuppressionState);
        Assert.Null(residual.SuppressionOperation);
        Assert.Null(residual.SuppressionOutcome);
        Assert.Contains(detailFragment, residual.SuppressionDetail);
        MusicObservation laterGate = LastGate(h);
        Assert.Equal(later.BackgroundId, laterGate.BackgroundId);
        Assert.False(laterGate.SuppressionPermitted);
        Assert.Null(laterGate.SuppressionApplied);
        Assert.Equal(expectedState, laterGate.State);
        Assert.Null(laterGate.SuppressionOperation);
        Assert.Null(laterGate.SuppressionOutcome);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal(0, laterHandle.StopCount);

        // Closing the unrelated resident through teardown must neither invent a release for it
        // nor erase the still-unresolved withdrawal of the original request.
        h.Coordinator.Shutdown();
        Assert.Equal(1, laterHandle.StopCount);
        Assert.Equal(2, adapter.Calls.Count);
        MusicCoordinatorSnapshot shutDown = h.Coordinator.GetSnapshot();
        Assert.True(shutDown.Shutdown);
        Assert.False(shutDown.SuppressionRequested);
        Assert.False(shutDown.SuppressionPermitted);
        Assert.Null(shutDown.SuppressionApplied);
        Assert.Equal(expectedState, shutDown.SuppressionState);
        Assert.Null(shutDown.SuppressionOperation);
        Assert.Null(shutDown.SuppressionOutcome);
        Assert.Contains(detailFragment, shutDown.SuppressionDetail);
    }

    [Fact]
    public void Teardown_ClosesOpenAppliedGate_WithdrawsSameRequestOnce_AndNeverClaimsAppliedAfterwards()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "teardown", "teardown.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        FakeSuppressionCall suppress = Assert.Single(adapter.Calls);
        Assert.True(h.Coordinator.GetSnapshot().SuppressionApplied);

        h.Coordinator.Shutdown();

        Assert.Equal(new[] { "suppress", "release" }, adapter.Calls.Select(call => call.Operation).ToArray());
        Assert.Equal("release", adapter.Calls[1].Operation);
        Assert.Same(suppress.Request, adapter.Calls[1].Request);
        Assert.Equal(MusicSuppressionOutcome.Released, adapter.Calls[1].Result!.Outcome);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        Assert.Single(h.Backend.Starts);
        Assert.Equal(1, handle.StartPlaybackCount);

        MusicCoordinatorSnapshot tornDown = h.Coordinator.GetSnapshot();
        Assert.True(tornDown.Shutdown);
        Assert.Equal("none", tornDown.State);
        Assert.False(tornDown.HasPlaybackHandle);
        Assert.False(tornDown.SuppressionRequested);
        Assert.False(tornDown.SuppressionPermitted);
        Assert.False(tornDown.SuppressionApplied);
        Assert.Equal("released", tornDown.SuppressionState);
        Assert.Equal("release", tornDown.SuppressionOperation);
        Assert.Equal("released", tornDown.SuppressionOutcome);
        Assert.Contains("no engine snapshot was restored", tornDown.SuppressionDetail);

        MusicObservation closedGate = LastGate(h);
        Assert.False(closedGate.SuppressionPermitted);
        Assert.False(closedGate.SuppressionApplied);
        Assert.Equal("release", closedGate.SuppressionOperation);
        Assert.Equal("released", closedGate.SuppressionOutcome);
        Assert.Equal("released", closedGate.State);
        Assert.True(closedGate.Success);
        MusicObservation shutdown = Assert.Single(h.Observer.Observations, o => o.Kind == "shutdown");
        Assert.False(shutdown.SuppressionApplied);
        Assert.True(h.Observer.Observations.FindIndex(o => ReferenceEquals(o, closedGate))
            < h.Observer.Observations.FindIndex(o => ReferenceEquals(o, shutdown)));
        int gateCount = h.Observer.Observations.Count(o => o.Kind == "suppression_gate");

        // Repeated teardown is cleanup-idempotent: it neither replays audio nor invents a second
        // release, and it cannot turn the confirmed Released state back into Applied=true.
        h.Coordinator.Shutdown();
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal(1, handle.StopCount);
        Assert.Equal(1, handle.StartPlaybackCount);
        Assert.Equal(gateCount, h.Observer.Observations.Count(o => o.Kind == "suppression_gate"));
        MusicCoordinatorSnapshot repeated = h.Coordinator.GetSnapshot();
        Assert.True(repeated.Shutdown);
        Assert.False(repeated.SuppressionRequested);
        Assert.False(repeated.SuppressionPermitted);
        Assert.False(repeated.SuppressionApplied);
        Assert.Equal("released", repeated.SuppressionState);
        Assert.Equal("release", repeated.SuppressionOperation);
        Assert.Equal("released", repeated.SuppressionOutcome);
    }

    [Fact]
    public void Teardown_WithUnconfirmedRelease_RemainsClosedAndUnknown_AndDoesNotRetry()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration requested = h.Register("m", "teardown-fault", "teardown-fault.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle handle = h.ActivateAndStart(requested.BackgroundId, 5.0);
        MusicSuppressionRequest originalRequest = Assert.Single(adapter.Calls).Request;
        adapter.ReleaseException = new InvalidOperationException("injected teardown release throw");

        h.Coordinator.Shutdown();

        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal("release", adapter.Calls[1].Operation);
        Assert.Same(originalRequest, adapter.Calls[1].Request);
        Assert.Null(adapter.Calls[1].Result);
        Assert.Equal(1, handle.StopCount);
        Assert.True(handle.Released);
        MusicCoordinatorSnapshot tornDown = h.Coordinator.GetSnapshot();
        Assert.True(tornDown.Shutdown);
        Assert.Equal("none", tornDown.State);
        Assert.False(tornDown.SuppressionRequested);
        Assert.False(tornDown.SuppressionPermitted);
        Assert.Null(tornDown.SuppressionApplied);
        Assert.Equal("release-unknown", tornDown.SuppressionState);
        Assert.Equal("release", tornDown.SuppressionOperation);
        Assert.Equal("unknown", tornDown.SuppressionOutcome);
        Assert.Contains("InvalidOperationException", tornDown.SuppressionDetail);
        MusicObservation gate = LastGate(h);
        Assert.False(gate.SuppressionPermitted);
        Assert.Null(gate.SuppressionApplied);
        Assert.Equal("release-unknown", gate.State);
        Assert.Equal("release", gate.SuppressionOperation);
        Assert.Equal("unknown", gate.SuppressionOutcome);
        Assert.False(gate.Success);

        // A repeated teardown retries only retained custom cleanup. It does not retry a release
        // already reported as unconfirmed or restore Applied=true.
        h.Coordinator.Shutdown();
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Equal(1, handle.StopCount);
        MusicCoordinatorSnapshot repeated = h.Coordinator.GetSnapshot();
        Assert.False(repeated.SuppressionPermitted);
        Assert.Null(repeated.SuppressionApplied);
        Assert.Equal("release-unknown", repeated.SuppressionState);
        Assert.Equal("release", repeated.SuppressionOperation);
        Assert.Equal("unknown", repeated.SuppressionOutcome);
    }

    [Fact]
    public void UnconfirmedWithdrawal_RemainsUnknownAcrossNewerConfirmationsAndNotArmedOutcomes()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected first withdrawal failure"));
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration first = h.Register("m", "first", "first.mp3", MusicPlayback.Loop, suppress: true);
        h.ActivateAndStart(first.BackgroundId, 5.0);
        MusicSuppressionRequest firstRequest = Assert.Single(adapter.Calls).Request;

        h.Coordinator.SetActive(first.BackgroundId, false);
        MusicCoordinatorSnapshot firstClosed = h.Coordinator.GetSnapshot();
        Assert.False(firstClosed.SuppressionPermitted);
        Assert.Null(firstClosed.SuppressionApplied);
        Assert.Equal("release-failed", firstClosed.SuppressionState);
        Assert.Equal("failed", firstClosed.SuppressionOutcome);
        Assert.Equal(2, adapter.Calls.Count);
        Assert.Same(firstRequest, adapter.Calls[1].Request);

        // The adapter now confirms a brand-new request. That cannot confirm the old request's
        // withdrawal, so the overall state must remain unknown rather than reporting Applied=true.
        MusicDeclarationRegistration second = h.Register("m", "second", "second.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle secondHandle = h.ActivateAndStart(second.BackgroundId, 5.0);
        MusicCoordinatorSnapshot secondOpen = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", secondOpen.State);
        Assert.True(secondOpen.SuppressionRequested);
        Assert.True(secondOpen.SuppressionPermitted);
        Assert.Null(secondOpen.SuppressionApplied);
        Assert.Equal("applied-withdrawal-unconfirmed", secondOpen.SuppressionState);
        Assert.Equal("suppress", secondOpen.SuppressionOperation);
        Assert.Equal("applied", secondOpen.SuppressionOutcome);
        Assert.Contains("overall suppression is unknown", secondOpen.SuppressionDetail);
        Assert.Equal(MusicSuppressionOutcome.Applied, adapter.Calls[2].Result!.Outcome);
        MusicObservation secondGate = LastGate(h);
        Assert.True(secondGate.SuppressionPermitted);
        Assert.Null(secondGate.SuppressionApplied);
        Assert.Equal("applied-withdrawal-unconfirmed", secondGate.State);
        Assert.False(secondGate.Success);
        Assert.Equal(3, adapter.Calls.Count);
        Assert.NotSame(firstRequest, adapter.Calls[2].Request);

        h.Coordinator.Tick();
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Null(h.Coordinator.GetSnapshot().SuppressionApplied);

        // Releasing the new request succeeds, but only scoped to that request. The residual
        // uncertainty from the first withdrawal remains visible and is never promoted to clean.
        h.Coordinator.SetActive(second.BackgroundId, false);
        Assert.Equal(1, secondHandle.StopCount);
        Assert.Equal(4, adapter.Calls.Count);
        Assert.Same(adapter.Calls[2].Request, adapter.Calls[3].Request);
        Assert.Equal(MusicSuppressionOutcome.Released, adapter.Calls[3].Result!.Outcome);
        MusicCoordinatorSnapshot secondClosed = h.Coordinator.GetSnapshot();
        Assert.False(secondClosed.SuppressionRequested);
        Assert.False(secondClosed.SuppressionPermitted);
        Assert.Null(secondClosed.SuppressionApplied);
        Assert.Equal("released-withdrawal-unconfirmed", secondClosed.SuppressionState);
        Assert.Equal("release", secondClosed.SuppressionOperation);
        Assert.Equal("released", secondClosed.SuppressionOutcome);
        Assert.Contains("earlier withdrawal remains unconfirmed", secondClosed.SuppressionDetail);
        MusicObservation secondClosedGate = LastGate(h);
        Assert.False(secondClosedGate.SuppressionPermitted);
        Assert.Null(secondClosedGate.SuppressionApplied);
        Assert.Equal("released-withdrawal-unconfirmed", secondClosedGate.State);
        Assert.False(secondClosedGate.Success);

        // NotArmed for a third request introduces no new control to release. It also cannot
        // erase the older unresolved withdrawal, so Applied stays null with no third release.
        adapter.SuppressResults.Enqueue(MusicSuppressionResult.NotArmed("injected third request unarmed"));
        MusicDeclarationRegistration third = h.Register("m", "third", "third.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle thirdHandle = h.ActivateAndStart(third.BackgroundId, 5.0);
        Assert.Equal(5, adapter.Calls.Count);
        Assert.Equal("suppress", adapter.Calls[4].Operation);
        Assert.Equal(MusicSuppressionOutcome.NotArmed, adapter.Calls[4].Result!.Outcome);
        MusicCoordinatorSnapshot thirdOpen = h.Coordinator.GetSnapshot();
        Assert.True(thirdOpen.SuppressionRequested);
        Assert.True(thirdOpen.SuppressionPermitted);
        Assert.Null(thirdOpen.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", thirdOpen.SuppressionState);
        Assert.Equal("suppress", thirdOpen.SuppressionOperation);
        Assert.Equal("not-armed", thirdOpen.SuppressionOutcome);
        Assert.Contains("introduced no new suppression control", thirdOpen.SuppressionDetail);
        MusicObservation thirdGate = LastGate(h);
        Assert.True(thirdGate.SuppressionPermitted);
        Assert.Null(thirdGate.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", thirdGate.State);
        Assert.False(thirdGate.Success);

        h.Coordinator.SetActive(third.BackgroundId, false);
        Assert.Equal(1, thirdHandle.StopCount);
        Assert.Equal(5, adapter.Calls.Count);
        MusicCoordinatorSnapshot thirdClosed = h.Coordinator.GetSnapshot();
        Assert.False(thirdClosed.SuppressionRequested);
        Assert.False(thirdClosed.SuppressionPermitted);
        Assert.Null(thirdClosed.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", thirdClosed.SuppressionState);
        Assert.Null(thirdClosed.SuppressionOperation);
        Assert.Null(thirdClosed.SuppressionOutcome);
        MusicObservation thirdClosedGate = LastGate(h);
        Assert.False(thirdClosedGate.SuppressionPermitted);
        Assert.Null(thirdClosedGate.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", thirdClosedGate.State);
        Assert.False(thirdClosedGate.Success);
    }

    [Theory]
    [InlineData(0, "suppress-failed-withdrawal-unconfirmed", "failed", "injected later suppress failure")]
    [InlineData(1, "suppress-unknown-withdrawal-unconfirmed", "unknown", "injected later unknown suppress outcome")]
    [InlineData(2, "suppress-unknown-withdrawal-unconfirmed", "unknown", "InvalidOperationException")]
    [InlineData(3, "suppress-unknown-withdrawal-unconfirmed", "unknown", "not a valid suppress outcome")]
    [InlineData(4, "suppress-unknown-withdrawal-unconfirmed", "unknown", "no suppress result")]
    public void EarlierWithdrawalDiagnostic_IsPreservedWhenALaterSuppressIsNotConfirmed(int mode, string expectedState, string expectedOutcome, string laterDetailFragment)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected earliest release failure"));
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration first = h.Register("m", "first", "first.mp3", MusicPlayback.Loop, suppress: true);
        h.ActivateAndStart(first.BackgroundId, 5.0);
        h.Coordinator.SetActive(first.BackgroundId, false);
        MusicCoordinatorSnapshot firstClosed = h.Coordinator.GetSnapshot();
        Assert.Equal("release-failed", firstClosed.SuppressionState);
        Assert.Equal("failed", firstClosed.SuppressionOutcome);
        Assert.Null(firstClosed.SuppressionApplied);
        string earliestDiagnostic = firstClosed.SuppressionDetail;
        Assert.Contains("injected earliest release failure", earliestDiagnostic);

        switch (mode)
        {
            case 0:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Failure("injected later suppress failure"));
                break;
            case 1:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Unknown("injected later unknown suppress outcome"));
                break;
            case 2:
                adapter.SuppressException = new InvalidOperationException("injected later suppress throw");
                break;
            case 3:
                adapter.SuppressResults.Enqueue(MusicSuppressionResult.Released("wrong phase for later suppress"));
                break;
            default:
                adapter.SuppressResults.Enqueue(null);
                break;
        }

        MusicDeclarationRegistration second = h.Register("m", "second", "second.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle secondHandle = h.ActivateAndStart(second.BackgroundId, 5.0);
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Equal("suppress", adapter.Calls[2].Operation);
        Assert.NotSame(adapter.Calls[0].Request, adapter.Calls[2].Request);
        MusicCoordinatorSnapshot secondOpen = h.Coordinator.GetSnapshot();
        Assert.True(secondOpen.SuppressionPermitted);
        Assert.Null(secondOpen.SuppressionApplied);
        Assert.Equal(expectedState, secondOpen.SuppressionState);
        Assert.Equal("suppress", secondOpen.SuppressionOperation);
        Assert.Equal(expectedOutcome, secondOpen.SuppressionOutcome);
        Assert.Contains(laterDetailFragment, secondOpen.SuppressionDetail);
        Assert.EndsWith(earliestDiagnostic, secondOpen.SuppressionDetail);
        MusicObservation secondGate = LastGate(h);
        Assert.True(secondGate.SuppressionPermitted);
        Assert.Null(secondGate.SuppressionApplied);
        Assert.Equal(expectedState, secondGate.State);
        Assert.Equal("suppress", secondGate.SuppressionOperation);
        Assert.Equal(expectedOutcome, secondGate.SuppressionOutcome);
        Assert.False(secondGate.Success);
        Assert.Contains(laterDetailFragment, secondGate.Detail);
        Assert.EndsWith(earliestDiagnostic, secondGate.Detail);

        // A yet later failed withdrawal must be reported, but cannot replace the first
        // unresolved diagnostic or make the overall state look confirmed.
        adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected later release failure"));
        h.Coordinator.SetActive(second.BackgroundId, false);
        Assert.Equal(4, adapter.Calls.Count);
        Assert.Equal("release", adapter.Calls[3].Operation);
        Assert.Same(adapter.Calls[2].Request, adapter.Calls[3].Request);
        Assert.Equal(1, secondHandle.StopCount);
        MusicCoordinatorSnapshot secondClosed = h.Coordinator.GetSnapshot();
        Assert.False(secondClosed.SuppressionPermitted);
        Assert.Null(secondClosed.SuppressionApplied);
        Assert.Equal("release-failed-withdrawal-unconfirmed", secondClosed.SuppressionState);
        Assert.Equal("release", secondClosed.SuppressionOperation);
        Assert.Equal("failed", secondClosed.SuppressionOutcome);
        Assert.Contains("injected later release failure", secondClosed.SuppressionDetail);
        Assert.EndsWith(earliestDiagnostic, secondClosed.SuppressionDetail);
        MusicObservation secondClosedGate = LastGate(h);
        Assert.False(secondClosedGate.SuppressionPermitted);
        Assert.Null(secondClosedGate.SuppressionApplied);
        Assert.Equal("release-failed-withdrawal-unconfirmed", secondClosedGate.State);
        Assert.Equal("release", secondClosedGate.SuppressionOperation);
        Assert.Equal("failed", secondClosedGate.SuppressionOutcome);
        Assert.False(secondClosedGate.Success);
        Assert.EndsWith(earliestDiagnostic, secondClosedGate.Detail);

        h.Coordinator.Shutdown();
        Assert.Equal(4, adapter.Calls.Count);
        MusicCoordinatorSnapshot tornDown = h.Coordinator.GetSnapshot();
        Assert.True(tornDown.Shutdown);
        Assert.Null(tornDown.SuppressionApplied);
        Assert.Equal("release-failed-withdrawal-unconfirmed", tornDown.SuppressionState);
        Assert.Null(tornDown.SuppressionOperation);
        Assert.Null(tornDown.SuppressionOutcome);
        Assert.EndsWith(earliestDiagnostic, tornDown.SuppressionDetail);
        Assert.False(LastGate(h).Success);
        Assert.Null(LastGate(h).SuppressionApplied);
        Assert.EndsWith(earliestDiagnostic, LastGate(h).Detail);
    }

    [Theory]
    [InlineData(0, "release-failed-withdrawal-unconfirmed", "failed", "injected later release failure")]
    [InlineData(1, "release-unknown-withdrawal-unconfirmed", "unknown", "injected later unknown release outcome")]
    [InlineData(2, "release-unknown-withdrawal-unconfirmed", "unknown", "InvalidOperationException")]
    [InlineData(3, "release-unknown-withdrawal-unconfirmed", "unknown", "cannot confirm withdrawal")]
    [InlineData(4, "release-unknown-withdrawal-unconfirmed", "unknown", "cannot confirm withdrawal")]
    [InlineData(5, "release-unknown-withdrawal-unconfirmed", "unknown", "no release result")]
    public void EarlierWithdrawalDiagnostic_IsPreservedWhenALaterReleaseIsNotConfirmed(int mode, string expectedState, string expectedOutcome, string laterDetailFragment)
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected earliest release failure"));
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration first = h.Register("m", "first", "first.mp3", MusicPlayback.Loop, suppress: true);
        h.ActivateAndStart(first.BackgroundId, 5.0);
        h.Coordinator.SetActive(first.BackgroundId, false);
        MusicCoordinatorSnapshot firstClosed = h.Coordinator.GetSnapshot();
        Assert.Equal("release-failed", firstClosed.SuppressionState);
        Assert.Null(firstClosed.SuppressionApplied);
        string earliestDiagnostic = firstClosed.SuppressionDetail;
        Assert.Contains("injected earliest release failure", earliestDiagnostic);

        switch (mode)
        {
            case 0:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected later release failure"));
                break;
            case 1:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Unknown("injected later unknown release outcome"));
                break;
            case 2:
                adapter.ReleaseException = new InvalidOperationException("injected later release throw");
                break;
            case 3:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.NotArmed("wrong phase for later release"));
                break;
            case 4:
                adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Applied("wrong phase for later release"));
                break;
            default:
                adapter.ReleaseResults.Enqueue(null);
                break;
        }

        MusicDeclarationRegistration second = h.Register("m", "second", "second.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle secondHandle = h.ActivateAndStart(second.BackgroundId, 5.0);
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Equal("suppress", adapter.Calls[2].Operation);
        MusicCoordinatorSnapshot secondOpen = h.Coordinator.GetSnapshot();
        Assert.True(secondOpen.SuppressionPermitted);
        Assert.Null(secondOpen.SuppressionApplied);
        Assert.Equal("applied-withdrawal-unconfirmed", secondOpen.SuppressionState);
        Assert.Equal("suppress", secondOpen.SuppressionOperation);
        Assert.Equal("applied", secondOpen.SuppressionOutcome);
        Assert.EndsWith(earliestDiagnostic, secondOpen.SuppressionDetail);
        MusicObservation secondGate = LastGate(h);
        Assert.Null(secondGate.SuppressionApplied);
        Assert.False(secondGate.Success);
        Assert.EndsWith(earliestDiagnostic, secondGate.Detail);

        h.Coordinator.SetActive(second.BackgroundId, false);
        Assert.Equal(4, adapter.Calls.Count);
        Assert.Equal("release", adapter.Calls[3].Operation);
        Assert.Same(adapter.Calls[2].Request, adapter.Calls[3].Request);
        Assert.Equal(1, secondHandle.StopCount);
        MusicCoordinatorSnapshot secondClosed = h.Coordinator.GetSnapshot();
        Assert.False(secondClosed.SuppressionRequested);
        Assert.False(secondClosed.SuppressionPermitted);
        Assert.Null(secondClosed.SuppressionApplied);
        Assert.Equal(expectedState, secondClosed.SuppressionState);
        Assert.Equal("release", secondClosed.SuppressionOperation);
        Assert.Equal(expectedOutcome, secondClosed.SuppressionOutcome);
        Assert.Contains(laterDetailFragment, secondClosed.SuppressionDetail);
        Assert.EndsWith(earliestDiagnostic, secondClosed.SuppressionDetail);
        MusicObservation secondClosedGate = LastGate(h);
        Assert.False(secondClosedGate.SuppressionPermitted);
        Assert.Null(secondClosedGate.SuppressionApplied);
        Assert.Equal(expectedState, secondClosedGate.State);
        Assert.Equal("release", secondClosedGate.SuppressionOperation);
        Assert.Equal(expectedOutcome, secondClosedGate.SuppressionOutcome);
        Assert.False(secondClosedGate.Success);
        Assert.Contains(laterDetailFragment, secondClosedGate.Detail);
        Assert.EndsWith(earliestDiagnostic, secondClosedGate.Detail);

        h.Coordinator.Shutdown();
        Assert.Equal(4, adapter.Calls.Count);
        MusicCoordinatorSnapshot tornDown = h.Coordinator.GetSnapshot();
        Assert.True(tornDown.Shutdown);
        Assert.Null(tornDown.SuppressionApplied);
        Assert.Equal(expectedState, tornDown.SuppressionState);
        Assert.Null(tornDown.SuppressionOperation);
        Assert.Null(tornDown.SuppressionOutcome);
        Assert.EndsWith(earliestDiagnostic, tornDown.SuppressionDetail);
        Assert.False(LastGate(h).Success);
        Assert.Null(LastGate(h).SuppressionApplied);
        Assert.EndsWith(earliestDiagnostic, LastGate(h).Detail);
    }

    [Fact]
    public void EarlierWithdrawalDiagnostic_IsPreservedWhenALaterSuppressIsNotArmed_WithoutInventingRelease()
    {
        FakeSuppressionAdapter adapter = new FakeSuppressionAdapter();
        adapter.ReleaseResults.Enqueue(MusicSuppressionResult.Failure("injected earliest release failure"));
        CoordinatorHarness h = NewHarness(adapter);
        MusicDeclarationRegistration first = h.Register("m", "first", "first.mp3", MusicPlayback.Loop, suppress: true);
        h.ActivateAndStart(first.BackgroundId, 5.0);
        h.Coordinator.SetActive(first.BackgroundId, false);
        MusicCoordinatorSnapshot firstClosed = h.Coordinator.GetSnapshot();
        Assert.Equal("release-failed", firstClosed.SuppressionState);
        Assert.Null(firstClosed.SuppressionApplied);
        string earliestDiagnostic = firstClosed.SuppressionDetail;
        Assert.Contains("injected earliest release failure", earliestDiagnostic);

        adapter.SuppressResults.Enqueue(MusicSuppressionResult.NotArmed("injected later not armed"));
        MusicDeclarationRegistration second = h.Register("m", "second", "second.mp3", MusicPlayback.Loop, suppress: true);
        FakeHandle secondHandle = h.ActivateAndStart(second.BackgroundId, 5.0);
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Equal("suppress", adapter.Calls[2].Operation);
        Assert.Equal(MusicSuppressionOutcome.NotArmed, adapter.Calls[2].Result!.Outcome);
        Assert.NotSame(adapter.Calls[0].Request, adapter.Calls[2].Request);
        MusicCoordinatorSnapshot secondOpen = h.Coordinator.GetSnapshot();
        Assert.True(secondOpen.SuppressionPermitted);
        Assert.Null(secondOpen.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", secondOpen.SuppressionState);
        Assert.Equal("suppress", secondOpen.SuppressionOperation);
        Assert.Equal("not-armed", secondOpen.SuppressionOutcome);
        Assert.Contains("injected later not armed", secondOpen.SuppressionDetail);
        Assert.Contains("introduced no new suppression control", secondOpen.SuppressionDetail);
        Assert.EndsWith(earliestDiagnostic, secondOpen.SuppressionDetail);
        MusicObservation secondGate = LastGate(h);
        Assert.True(secondGate.SuppressionPermitted);
        Assert.Null(secondGate.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", secondGate.State);
        Assert.Equal("suppress", secondGate.SuppressionOperation);
        Assert.Equal("not-armed", secondGate.SuppressionOutcome);
        Assert.False(secondGate.Success);
        Assert.EndsWith(earliestDiagnostic, secondGate.Detail);

        h.Coordinator.SetActive(second.BackgroundId, false);
        Assert.Equal(3, adapter.Calls.Count);
        Assert.Equal(1, secondHandle.StopCount);
        MusicCoordinatorSnapshot secondClosed = h.Coordinator.GetSnapshot();
        Assert.False(secondClosed.SuppressionRequested);
        Assert.False(secondClosed.SuppressionPermitted);
        Assert.Null(secondClosed.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", secondClosed.SuppressionState);
        Assert.Null(secondClosed.SuppressionOperation);
        Assert.Null(secondClosed.SuppressionOutcome);
        Assert.EndsWith(earliestDiagnostic, secondClosed.SuppressionDetail);
        MusicObservation secondClosedGate = LastGate(h);
        Assert.False(secondClosedGate.SuppressionPermitted);
        Assert.Null(secondClosedGate.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", secondClosedGate.State);
        Assert.Null(secondClosedGate.SuppressionOperation);
        Assert.Null(secondClosedGate.SuppressionOutcome);
        Assert.False(secondClosedGate.Success);
        Assert.EndsWith(earliestDiagnostic, secondClosedGate.Detail);

        h.Coordinator.Shutdown();
        Assert.Equal(3, adapter.Calls.Count);
        MusicCoordinatorSnapshot tornDown = h.Coordinator.GetSnapshot();
        Assert.True(tornDown.Shutdown);
        Assert.Null(tornDown.SuppressionApplied);
        Assert.Equal("not-armed-withdrawal-unconfirmed", tornDown.SuppressionState);
        Assert.Null(tornDown.SuppressionOperation);
        Assert.Null(tornDown.SuppressionOutcome);
        Assert.EndsWith(earliestDiagnostic, tornDown.SuppressionDetail);
        Assert.False(LastGate(h).Success);
        Assert.EndsWith(earliestDiagnostic, LastGate(h).Detail);
    }

    [Fact]
    public void AdapterContract_CarriesOnlyOwnerIdentityAndOutcomeOperations_NoSharedMixOrGainTarget()
    {
        // The policy can name only an owning background and generation. Its adapter call returns
        // only an outcome/detail; there is no request parameter or return field for a bus,
        // emitter, channel, volume, gain, mute, pause, stop, snapshot or playback operation.
        Type requestType = typeof(MusicSuppressionRequest);
        Assert.Equal(
            new[] { "BackgroundId", "Generation" },
            requestType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.Empty(requestType.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static));
        ParameterInfo[] requestParameters = Assert.Single(requestType.GetConstructors()).GetParameters();
        Assert.Equal(new[] { typeof(string), typeof(long) }, requestParameters.Select(parameter => parameter.ParameterType).ToArray());

        MethodInfo[] operations = typeof(IMusicSuppressionAdapter).GetMethods();
        Assert.Equal(
            new[] { "Release", "Suppress" },
            operations.Select(method => method.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.All(operations, method =>
        {
            Assert.Equal(typeof(MusicSuppressionResult), method.ReturnType);
            Assert.Equal(typeof(MusicSuppressionRequest), Assert.Single(method.GetParameters()).ParameterType);
            Assert.Empty(method.GetGenericArguments());
        });

        Type resultType = typeof(MusicSuppressionResult);
        Assert.Equal(
            new[] { "Detail", "Outcome" },
            resultType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.Equal(
            new[] { "Applied", "Failure", "NotArmed", "Released", "Unknown" },
            resultType.GetMethods(BindingFlags.Public | BindingFlags.Static).Select(method => method.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }
}

internal sealed class FakeSuppressionCall
{
    public FakeSuppressionCall(string operation, MusicSuppressionRequest request, MusicSuppressionResult? result)
    {
        Operation = operation;
        Request = request;
        Result = result;
    }

    public string Operation { get; }
    public MusicSuppressionRequest Request { get; }
    public MusicSuppressionResult? Result { get; }
}

// Test double only: records requested policy commands and replays injected results. It has no
// engine, emitter, bus, volume, mute, timing or custom-playback capability.
internal sealed class FakeSuppressionAdapter : IMusicSuppressionAdapter
{
    public Queue<MusicSuppressionResult?> SuppressResults { get; } = new Queue<MusicSuppressionResult?>();
    public Queue<MusicSuppressionResult?> ReleaseResults { get; } = new Queue<MusicSuppressionResult?>();
    public Exception? SuppressException { get; set; }
    public Exception? ReleaseException { get; set; }
    public List<FakeSuppressionCall> Calls { get; } = new List<FakeSuppressionCall>();

    public MusicSuppressionResult Suppress(MusicSuppressionRequest request)
    {
        if (SuppressException != null)
        {
            Calls.Add(new FakeSuppressionCall("suppress", request, null));
            throw SuppressException;
        }

        MusicSuppressionResult? result = SuppressResults.Count > 0
            ? SuppressResults.Dequeue()
            : MusicSuppressionResult.Applied("test-double confirmation only; no audio control exists");
        Calls.Add(new FakeSuppressionCall("suppress", request, result));
        return result!;
    }

    public MusicSuppressionResult Release(MusicSuppressionRequest request)
    {
        if (ReleaseException != null)
        {
            Calls.Add(new FakeSuppressionCall("release", request, null));
            throw ReleaseException;
        }

        MusicSuppressionResult? result = ReleaseResults.Count > 0
            ? ReleaseResults.Dequeue()
            : MusicSuppressionResult.Released("test-double confirmation only; no audio control exists");
        Calls.Add(new FakeSuppressionCall("release", request, result));
        return result!;
    }
}
