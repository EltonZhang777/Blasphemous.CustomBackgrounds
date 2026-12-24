using Blasphemous.CustomBackgrounds.Music.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

// Issue 37 policy coverage at the original #36 deterministic coordinator seam. DisplayActivityLedger
// and DisplayActivityDispatch are production helpers; only the normal upstream activity signal is
// replaced by an explicit real-boundary event. No FMOD device, Unity object, clock or fake bridge exists here.
public class MusicDisplayActivityTests
{
    public static IEnumerable<object[]> SevenDisplayPositions
    {
        get
        {
            return new[]
            {
                "main-menu",
                "loading",
                "death",
                "victory",
                "arcade-intro",
                "arcade-loading",
                "arcade-death",
            }.Select(position => new object[] { position });
        }
    }

    [Theory]
    [MemberData(nameof(SevenDisplayPositions))]
    public void EveryDisplayPosition_SharesRecencySupersessionLoadingGapOwnerLeaveAndFreshReentry(string position)
    {
        DisplayHarness display = new DisplayHarness();
        CoordinatorHarness h = display.H;
        MusicDeclarationRegistration a = h.Register("position-" + position, "a", "a.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration b = h.Register("position-" + position, "b", "b.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration c = h.Register("position-" + position, "c", "c.mp3", MusicPlayback.Loop);

        display.Apply(position, a.BackgroundId);
        FakeHandle firstA = display.CompleteLatest(5.0);
        MusicCoordinatorSnapshot first = h.Coordinator.GetSnapshot();
        Assert.Equal("playing", first.State);
        Assert.Equal(a.BackgroundId, first.BackgroundId);
        Assert.Equal(0.0, first.PositionSeconds);
        Assert.Equal(firstA.Request.BackgroundId, a.BackgroundId);
        Assert.True(firstA.Playing);
        Assert.Single(h.Backend.Starts);

        // Repeated real activity for the same identity is normalized to no boundary at all.
        display.Apply(position, a.BackgroundId);
        h.Coordinator.Tick();
        Assert.Single(h.Backend.Starts);
        Assert.Single(h.Backend.Handles);
        Assert.Equal(0, firstA.StopCount);
        Assert.True(firstA.Playing);

        // A newer active candidate immediately cleans up the audible owner and loads from zero.
        display.Apply(position, a.BackgroundId, b.BackgroundId);
        Assert.Equal(2, h.Loader.Loads.Count);
        Assert.Equal(b.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.Equal(1, firstA.StopCount);
        Assert.True(firstA.Released);
        Assert.True(firstA.Disposed);
        Assert.DoesNotContain(h.Backend.Handles, handle => handle.Playing);
        MusicCoordinatorSnapshot gap = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", gap.State);
        Assert.Equal(b.BackgroundId, gap.BackgroundId);
        Assert.False(gap.HasPlaybackHandle);

        FakeHandle firstB = display.CompleteLatest(5.0);
        Assert.True(firstB.Playing);
        Assert.Equal(a.BackgroundId, firstA.Request.BackgroundId);
        Assert.NotSame(firstA, firstB);
        Assert.Equal(0.0, h.Coordinator.GetSnapshot().PositionSeconds);

        // c is newest. It starts fresh and retires b, while a and b both remain active candidates.
        display.Apply(position, a.BackgroundId, b.BackgroundId, c.BackgroundId);
        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(c.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.True(firstB.Released);
        FakeHandle firstC = display.CompleteLatest(5.0);
        Assert.True(firstC.Playing);
        Assert.Equal(c.BackgroundId, firstC.Request.BackgroundId);

        // Only removal relies on promotion: with several older active candidates, the most
        // recently activated still-active predecessor b wins, not a, and starts again at zero.
        display.Apply(position, a.BackgroundId, b.BackgroundId);
        Assert.Equal(4, h.Loader.Loads.Count);
        Assert.Equal(b.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.True(firstC.Released);
        Assert.DoesNotContain(h.Backend.Handles, handle => handle.Playing);
        FakeHandle secondB = display.CompleteLatest(5.0);
        Assert.NotSame(firstB, secondB);
        Assert.Equal(b.BackgroundId, secondB.Request.BackgroundId);
        Assert.True(secondB.Playing);
        Assert.Equal(1, secondB.StartPlaybackCount);
        Assert.Equal(0.0, secondB.PositionSeconds);
        Assert.Equal(b.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);

        // Owner b leaves: predecessor a starts its own new interval from zero.
        display.Apply(position, a.BackgroundId);
        Assert.Equal(5, h.Loader.Loads.Count);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.True(secondB.Released);
        FakeHandle secondA = display.CompleteLatest(5.0);
        Assert.NotSame(firstA, secondA);
        Assert.Equal(a.BackgroundId, secondA.Request.BackgroundId);
        Assert.Equal(1, secondA.StartPlaybackCount);
        Assert.Equal(0.0, secondA.PositionSeconds);

        // Complete deactivation is silent; a later re-entry is a fresh generation and load.
        display.Apply(position);
        Assert.True(secondA.Released);
        Assert.DoesNotContain(h.Backend.Handles, handle => handle.Playing);
        MusicCoordinatorSnapshot none = h.Coordinator.GetSnapshot();
        Assert.Equal("none", none.State);
        Assert.Null(none.BackgroundId);
        int loadsBeforeReentry = h.Loader.Loads.Count;
        display.Apply(position, a.BackgroundId);
        Assert.Equal(loadsBeforeReentry + 1, h.Loader.Loads.Count);
        Assert.Equal(a.BackgroundId, h.Loader.Last.Request.BackgroundId);
        FakeHandle thirdA = display.CompleteLatest(5.0);
        Assert.NotSame(secondA, thirdA);
        Assert.True(thirdA.Playing);
        Assert.Equal(1, thirdA.StartPlaybackCount);
        Assert.Equal(0.0, thirdA.PositionSeconds);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Theory]
    [MemberData(nameof(SevenDisplayPositions))]
    public void EveryDisplayPosition_LoopStaysActive_OnceCompletesSilentlyAndRemainsResident(string position)
    {
        DisplayHarness display = new DisplayHarness();
        CoordinatorHarness h = display.H;
        MusicDeclarationRegistration loop = h.Register("legacy-" + position, "loop", "loop.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration once = h.Register("legacy-" + position, "once", "once.mp3", MusicPlayback.Once);

        display.Apply(position, loop.BackgroundId);
        FakeHandle loopHandle = display.CompleteLatest(5.0);
        Assert.True(loopHandle.Playing);
        h.Clock.Advance(0.75);
        h.Coordinator.Tick();
        Assert.True(loopHandle.Playing);
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);

        display.Apply(position, loop.BackgroundId, once.BackgroundId);
        Assert.True(loopHandle.Released);
        Assert.Equal(once.BackgroundId, h.Loader.Last.Request.BackgroundId);
        FakeHandle onceHandle = display.CompleteLatest(2.0);
        Assert.Equal(MusicPlayback.Once, onceHandle.Request.Playback);
        Assert.True(onceHandle.Playing);
        Assert.Equal(0.0, onceHandle.PositionSeconds);

        h.Clock.Advance(1.9);
        onceHandle.PositionSeconds = 1.9;
        h.Coordinator.Tick();
        Assert.Equal("playing", h.Coordinator.GetSnapshot().State);

        h.Clock.Advance(0.1);
        onceHandle.Playing = false;
        onceHandle.PositionSeconds = 2.0;
        h.Coordinator.Tick();
        MusicCoordinatorSnapshot completed = h.Coordinator.GetSnapshot();
        Assert.Equal("completed", completed.State);
        Assert.Equal(once.BackgroundId, completed.BackgroundId);
        Assert.False(completed.HasPlaybackHandle);
        Assert.Equal(2.0, completed.PositionSeconds);
        Assert.True(onceHandle.Released);
        Assert.DoesNotContain(h.Backend.Handles, handle => handle.Playing);
        int stableLoads = h.Loader.Loads.Count;
        int stableStarts = h.Backend.Starts.Count;

        // Duplicate activity, pause/focus, and ticks neither restart Once nor fall back to Loop.
        display.Apply(position, loop.BackgroundId, once.BackgroundId);
        h.Coordinator.NotifyPause(true);
        h.Coordinator.NotifyFocus(false);
        h.Coordinator.NotifyPause(false);
        h.Coordinator.NotifyFocus(true);
        h.Coordinator.Tick();
        h.Coordinator.Tick();
        Assert.Equal(stableLoads, h.Loader.Loads.Count);
        Assert.Equal(stableStarts, h.Backend.Starts.Count);
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        Assert.Equal(once.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);

        // Removing the older non-owner leaves the completed Once resident as silent owner.
        display.Apply(position, once.BackgroundId);
        Assert.Equal("completed", h.Coordinator.GetSnapshot().State);
        Assert.Equal(once.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Equal(stableLoads, h.Loader.Loads.Count);
        Assert.DoesNotContain(h.Backend.Handles, handle => handle.Playing);

        // Only leaving its own active interval releases the completed-Once residence.
        display.Apply(position);
        MusicCoordinatorSnapshot none = h.Coordinator.GetSnapshot();
        Assert.Equal("none", none.State);
        Assert.Null(none.BackgroundId);
        Assert.Equal(stableLoads, h.Loader.Loads.Count);
        Assert.Empty(h.Log.Diagnostics);
    }

    [Theory]
    [MemberData(nameof(SevenDisplayPositions))]
    public void EveryDisplayPosition_AllRegisteredIdentitiesTravelTogether_OnlyValidDeclarationCanOwn(string position)
    {
        DisplayHarness display = new DisplayHarness();
        CoordinatorHarness h = display.H;
        MusicDeclarationRegistration valid = h.Register("mixed-" + position, "valid", "valid.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration silent = h.RegisterSilent("mixed-" + position, "silent");
        MusicDeclarationRegistration invalid = h.RegisterInvalid("mixed-" + position, "invalid", "unsupported music fixture declaration");
        MusicDiagnostic declaration = Assert.Single(h.Log.Diagnostics);
        Assert.Equal(invalid.BackgroundId, declaration.BackgroundId);

        display.Apply(position, valid.BackgroundId, silent.BackgroundId, invalid.BackgroundId);
        Assert.Single(h.Loader.Loads);
        Assert.Equal(valid.BackgroundId, h.Loader.Last.Request.BackgroundId);
        FakeHandle handle = display.CompleteLatest(5.0);
        Assert.True(handle.Playing);
        MusicCoordinatorSnapshot owner = h.Coordinator.GetSnapshot();
        Assert.Equal(valid.BackgroundId, owner.BackgroundId);
        Assert.Equal(new[] { valid.BackgroundId, silent.BackgroundId, invalid.BackgroundId }, owner.ActiveBackgroundIds);
        Assert.DoesNotContain(h.Backend.Starts, start => start.BackgroundId == silent.BackgroundId || start.BackgroundId == invalid.BackgroundId);

        // Silent/invalid active identities never become owner and never cause a fallback load.
        display.Apply(position, silent.BackgroundId, invalid.BackgroundId);
        Assert.True(handle.Released);
        MusicCoordinatorSnapshot none = h.Coordinator.GetSnapshot();
        Assert.Equal("none", none.State);
        Assert.Null(none.BackgroundId);
        Assert.Single(h.Loader.Loads);
        Assert.Single(h.Log.Diagnostics);
        Assert.Equal(new[] { silent.BackgroundId, invalid.BackgroundId }, none.ActiveBackgroundIds);
    }

    [Fact]
    public void Ledger_OverlappingGroupsAndExclusiveIntervals_NormalizeWithoutDoubleActivation()
    {
        DisplayActivityLedger ledger = new DisplayActivityLedger();
        DisplayActivityDelta first = ledger.ApplyGroup("main", "main-menu", new[] { "x", "a" });
        Assert.Equal(new[] { "x", "a" }, first.BecameActive);
        Assert.Empty(first.NoLongerActive);

        DisplayActivityDelta overlap = ledger.ApplyGroup("intro", "arcade-intro", new[] { "a", "b", "a", null, "" });
        Assert.Equal(new[] { "b" }, overlap.BecameActive);
        Assert.Empty(overlap.NoLongerActive);
        Assert.Equal(new[] { "x", "a", "b" }, ledger.ActiveOrder);

        DisplayActivityDelta closeIntro = ledger.CloseGroup("intro");
        Assert.Empty(closeIntro.BecameActive);
        Assert.Equal(new[] { "b" }, closeIntro.NoLongerActive);
        Assert.Equal(new[] { "x", "a" }, ledger.ActiveOrder);
        Assert.True(ledger.CloseGroup("intro").IsEmpty);

        DisplayActivityDelta openFirst = ledger.OpenExclusive("death#1", "death", new[] { "a", "c" });
        Assert.Equal(new[] { "c" }, openFirst.BecameActive);
        Assert.Empty(openFirst.NoLongerActive);
        DisplayActivityDelta openSecond = ledger.OpenExclusive("death#2", "death", new[] { "b" });
        Assert.Equal(new[] { "b" }, openSecond.BecameActive);
        Assert.Equal(new[] { "c" }, openSecond.NoLongerActive);
        Assert.Equal(new[] { "x", "a", "b" }, ledger.ActiveOrder);
        Assert.True(ledger.CloseGroup("death#1").IsEmpty);
        Assert.Equal(new[] { "x", "a", "b" }, ledger.ActiveOrder);

        DisplayActivityDelta reset = ledger.Reset();
        Assert.Empty(reset.BecameActive);
        Assert.Equal(new[] { "x", "a", "b" }, reset.NoLongerActive);
        Assert.Empty(ledger.ActiveOrder);
        Assert.Equal(0, ledger.ActiveGroupCount);
    }

    [Fact]
    public void Dispatch_ReplacementEmitsEveryAdditionBeforeEveryRemoval()
    {
        DisplayActivityLedger ledger = new DisplayActivityLedger();
        ledger.ApplyGroup("visible", "loading", new[] { "oldest", "old" });
        DisplayActivityDelta replacement = ledger.ApplyGroup("visible", "loading", new[] { "new", "newest" });
        Assert.Equal(new[] { "new", "newest" }, replacement.BecameActive);
        Assert.Equal(new[] { "oldest", "old" }, replacement.NoLongerActive);

        List<string> calls = new List<string>();
        DisplayActivityDispatch.Apply(
            replacement,
            () => calls.Add("before-additions"),
            id => calls.Add("became-active:" + id),
            id => calls.Add("no-longer-active:" + id));
        Assert.Equal(
            new[]
            {
                "before-additions",
                "became-active:new",
                "became-active:newest",
                "no-longer-active:oldest",
                "no-longer-active:old",
            },
            calls);
        Assert.Equal(new[] { "new", "newest" }, ledger.ActiveOrder);
    }

    [Fact]
    public void DirectReplacement_AddsNewOwnerBeforeRemovingOldCandidate_SoNoBystanderIsPromoted()
    {
        DisplayHarness display = new DisplayHarness();
        CoordinatorHarness h = display.H;
        MusicDeclarationRegistration bystander = h.Register("overlap", "older-anchor", "older.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration oldOwner = h.Register("overlap", "old-owner", "old.mp3", MusicPlayback.Loop);
        MusicDeclarationRegistration replacement = h.Register("overlap", "new-owner", "new.mp3", MusicPlayback.Loop);

        // The older candidate is active in another real display group before the owner arrives.
        display.ApplyGroup("anchor", "main-menu", bystander.BackgroundId);
        FakeHandle bystanderHandle = display.CompleteLatest(5.0);
        display.ApplyGroup("changing", "loading", oldOwner.BackgroundId);
        FakeHandle oldHandle = display.CompleteLatest(5.0);
        Assert.True(oldHandle.Playing);
        Assert.Equal(oldOwner.BackgroundId, h.Coordinator.GetSnapshot().BackgroundId);
        Assert.Equal(2, h.Loader.Loads.Count);

        // One synchronous boundary replaces the loading group's identity. Add new first, then remove old.
        display.ApplyGroup("changing", "loading", replacement.BackgroundId);

        Assert.Equal(3, h.Loader.Loads.Count);
        Assert.Equal(replacement.BackgroundId, h.Loader.Last.Request.BackgroundId);
        Assert.DoesNotContain(h.Loader.Loads, load => load.Request.BackgroundId == bystander.BackgroundId && load != h.Loader.Loads[0]);
        Assert.True(oldHandle.Released);
        Assert.True(bystanderHandle.Released); // had already been retired when oldOwner became owner
        MusicCoordinatorSnapshot waiting = h.Coordinator.GetSnapshot();
        Assert.Equal("loading", waiting.State);
        Assert.Equal(replacement.BackgroundId, waiting.BackgroundId);
        FakeHandle newHandle = display.CompleteLatest(5.0);
        Assert.True(newHandle.Playing);
        Assert.Equal(replacement.BackgroundId, newHandle.Request.BackgroundId);
        Assert.Equal(new[] { bystander.BackgroundId, replacement.BackgroundId }, h.Coordinator.GetSnapshot().ActiveBackgroundIds);
        Assert.Empty(h.Log.Diagnostics);
    }
}

// Adapter for tests only: feeds normalized real-boundary events through the same pure ledger and
// shared dispatch helper as GameMusicRuntime, then calls the ordinary #36 coordinator entry point.
internal sealed class DisplayHarness
{
    internal CoordinatorHarness H { get; } = new CoordinatorHarness(Path.Combine(Path.GetTempPath(), "music-display-no-io-" + Guid.NewGuid().ToString("N")));
    internal DisplayActivityLedger Ledger { get; } = new DisplayActivityLedger();

    internal void Apply(string position, params string[] identities)
    {
        ApplyGroup(position, position, identities);
    }

    internal void ApplyGroup(string group, string position, params string[] identities)
    {
        DisplayActivityDelta delta = Ledger.ApplyGroup(group, position, identities);
        Dispatch(delta);
    }

    internal FakeHandle CompleteLatest(double durationSeconds)
    {
        FakeLoad pending = H.Loader.Last;
        pending.CompleteSuccess(durationSeconds);
        H.Coordinator.Tick();
        return H.Backend.Handles.Last();
    }

    private void Dispatch(DisplayActivityDelta delta)
    {
        DisplayActivityDispatch.Apply(
            delta,
            null,
            id => H.Coordinator.SetActive(id, true, "display-bridge"),
            id => H.Coordinator.SetActive(id, false, "display-bridge"));
    }
}
