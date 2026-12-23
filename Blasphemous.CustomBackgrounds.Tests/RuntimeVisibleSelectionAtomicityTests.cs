using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RuntimeVisibleSelectionAtomicityTests
{
    private const string MainPairConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.pair",
              "name": "Main Pair",
              "candidates": "Explicit",
              "explicitCandidates": [ "vanilla.main-menu.0", "vanilla.main-menu.1" ],
              "selection": "Random",
              "presentation": "OncePerDisplay"
            }
          ]
        }
        """;

    [Theory]
    [InlineData("random throws")]
    [InlineData("random negative")]
    [InlineData("random at upper bound")]
    public void Failed_random_draw_from_ordinary_is_atomic_and_retry_can_present(string failure)
    {
        RuntimeHarness harness = new();
        string initialSave = InMemoryStore.Json(harness.Store.Saved);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        ArmFailure(harness, failure);

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState rejected = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(DisplayPosition.MainMenu, rejected.Position);
        Assert.Null(rejected.EffectiveSeriesId);
        Assert.False(rejected.Usable);
        Assert.False(rejected.Active);
        Assert.Null(rejected.DisplayedCandidateId);
        Assert.Equal(initialSave, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);

        harness.Display.FailBeforeApply = null;
        harness.WithRandom(0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        BackgroundSeriesState accepted = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, accepted.EffectiveSeriesId);
        Assert.True(accepted.Usable);
        Assert.True(accepted.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, accepted.DisplayedCandidateId);
        BackgroundSeriesDisplayInstruction shown = Assert.Single(harness.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, shown.Action);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, shown.CandidateId);
        Assert.Equal(1, shown.SessionVersion);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, harness.Display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
    }

    [Theory]
    [InlineData("random throws")]
    [InlineData("random negative")]
    [InlineData("random at upper bound")]
    public void Failed_random_draw_while_switching_keeps_the_active_candidate_memory_and_persisted_selection(string failure)
    {
        RuntimeHarness harness = new(MainPairConfig);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.pair"));
        string savedActiveSeries = InMemoryStore.Json(harness.Store.Saved);
        BackgroundSeriesDisplayInstruction firstShow = Assert.Single(harness.Display.Instructions);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, firstShow.CandidateId);
        Assert.Equal(1, firstShow.SessionVersion);
        ArmFailure(harness, failure);

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState retained = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", retained.EffectiveSeriesId);
        Assert.True(retained.Usable);
        Assert.True(retained.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, retained.DisplayedCandidateId);
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("player.pair", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Single(harness.Display.Instructions);
        Assert.Same(firstShow, harness.Display.Instructions[0]);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, harness.Display.Outstanding[DisplayPosition.MainMenu]);
        Assert.NotEmpty(harness.Diagnostics.Errors);

        harness.Display.FailBeforeApply = null;
        harness.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Empty(harness.Display.Outstanding);
        harness.WithRandom(0);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

        BackgroundSeriesState redrawn = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", redrawn.EffectiveSeriesId);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, redrawn.DisplayedCandidateId);
        Assert.Equal(new[] { 1 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect
            },
            harness.Display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new[]
            {
                BackgroundCandidateIds.VanillaMainMenu1,
                null,
                BackgroundCandidateIds.VanillaMainMenu0
            },
            harness.Display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2, 3 }, harness.Display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
    }

    [Fact]
    public void Hidden_selection_defers_presentation_and_retains_an_armed_selection_after_failed_draws()
    {
        RuntimeHarness harness = new();
        harness.Display.FailBeforeApply = new InvalidOperationException("controlled display failure");
        harness.WithRandom(-1);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState hidden = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, hidden.EffectiveSeriesId);
        Assert.True(hidden.Usable);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Empty(harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Empty(harness.Diagnostics.Errors);

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        AssertArmedWithoutVisual(harness, isUsable: true);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.NotEmpty(harness.Diagnostics.Errors);

        harness.Display.FailBeforeApply = null;
        harness.WithRandom(-1);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        AssertArmedWithoutVisual(harness, isUsable: true);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        BackgroundSeriesState presented = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, presented.EffectiveSeriesId);
        Assert.True(presented.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, presented.DisplayedCandidateId);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, harness.Display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(1, harness.Display.Instructions.Single().SessionVersion);
    }

    private static void AssertArmedWithoutVisual(RuntimeHarness harness, bool isUsable)
    {
        BackgroundSeriesState state = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, state.EffectiveSeriesId);
        Assert.Equal(isUsable, state.Usable);
        Assert.False(state.Active);
        Assert.Null(state.DisplayedCandidateId);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
    }

    [Fact]
    public void Failed_presentation_still_restores_memory_when_store_rollback_fails_and_reports_the_error()
    {
        RuntimeHarness harness = new();
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        string initialSave = InMemoryStore.Json(harness.Store.Saved);
        harness.Store.FailSaveAttempt = harness.Store.SaveAttempts + 2;
        harness.WithRandom(-1);

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState restored = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(restored.EffectiveSeriesId);
        Assert.False(restored.Active);
        Assert.False(restored.Usable);
        Assert.Null(restored.DisplayedCandidateId);
        Assert.NotEqual(initialSave, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(harness.Store.SaveAttempts - 1, harness.Store.SaveCount);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);

        harness.Runtime.ClearSeries(DisplayPosition.MainMenu);
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Empty(harness.Display.Instructions);
    }

    private static void ArmFailure(RuntimeHarness harness, string failure)
    {
        harness.Display.FailBeforeApply = null;
        switch (failure)
        {
            case "random throws":
                harness.WithRandom();
                break;
            case "random negative":
                harness.WithRandom(-1);
                break;
            case "random at upper bound":
                harness.WithRandom(4);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }
    }
}
