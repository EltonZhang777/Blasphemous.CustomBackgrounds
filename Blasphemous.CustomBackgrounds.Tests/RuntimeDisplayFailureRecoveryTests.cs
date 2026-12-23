using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RuntimeDisplayFailureRecoveryTests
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

    private const string TwoLoadingConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.cycle",
              "name": "Loading Cycle",
              "candidates": "Explicit",
              "explicitCandidates": [ "loading-a", "loading-b" ],
              "selection": "Random",
              "presentation": "OncePerDisplay"
            }
          ]
        }
        """;

    [Fact]
    public void Partial_failure_from_ordinary_restores_untrusted_layers_and_a_later_explicit_retry_is_newer()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(displayPort: display);
        string initialSave = InMemoryStore.Json(harness.Store.Saved);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(2);
        display.RemoveLayersThenThrow = new InvalidOperationException("controlled partial display failure");

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState rejected = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(DisplayPosition.MainMenu, rejected.Position);
        Assert.Null(rejected.EffectiveSeriesId);
        Assert.False(rejected.Usable);
        Assert.False(rejected.Active);
        Assert.Null(rejected.DisplayedCandidateId);
        Assert.Equal(initialSave, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Empty(display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new[]
            {
                BackgroundCandidateIds.VanillaMainMenu2,
                null
            },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2 }, display.Instructions.Select(instruction => instruction.SessionVersion));

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState presented = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, presented.EffectiveSeriesId);
        Assert.True(presented.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, presented.DisplayedCandidateId);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(new long[] { 1, 2, 3 }, display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Instructions[2].CandidateId);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
    }

    [Fact]
    public void Partial_failure_while_switching_reverts_persistence_and_never_claims_the_removed_old_layer_survived()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(MainPairConfig, displayPort: display);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.pair"));
        string savedActiveSeries = InMemoryStore.Json(harness.Store.Saved);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);

        harness.WithRandom(2);
        display.RemoveLayersThenThrow = new InvalidOperationException("controlled partial display failure");
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState remembered = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("player.pair", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Empty(display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new string?[]
            {
                BackgroundCandidateIds.VanillaMainMenu1,
                BackgroundCandidateIds.VanillaMainMenu2,
                null
            },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2, 3 }, display.Instructions.Select(instruction => instruction.SessionVersion));

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal(3, display.Instructions.Count);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Empty(display.Outstanding);

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.pair"));

        BackgroundSeriesState redrawn = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", redrawn.EffectiveSeriesId);
        Assert.True(redrawn.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, redrawn.DisplayedCandidateId);
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, display.Instructions[3].Action);

        RuntimeHarness restarted = new(MainPairConfig, saved: harness.Store.Saved);
        Assert.False(restarted.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        restarted.WithRandom(0);
        Assert.True(restarted.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, restarted.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, restarted.Display.Outstanding[DisplayPosition.MainMenu]);
    }

    [Fact]
    public void Partial_failure_on_first_shown_of_a_restored_series_restores_ordinary_and_waits_for_explicit_reselection()
    {
        PartiallyMutatingDisplay display = new();
        BackgroundSeriesSaveData saved = new();
        saved.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        saved.MainMenu.SeriesId = BuiltInBackgroundSeries.RandomAllId;
        RuntimeHarness harness = new(saved: saved, displayPort: display);
        BackgroundSeriesState armed = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, armed.EffectiveSeriesId);
        Assert.True(armed.Usable);
        Assert.False(armed.Active);
        Assert.Empty(display.Instructions);
        Assert.Empty(harness.Random.Bounds);

        harness.WithRandom(0);
        display.RemoveLayersThenThrow = new InvalidOperationException("controlled partial display failure");
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

        BackgroundSeriesState remembered = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Empty(display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new string?[] { BackgroundCandidateIds.VanillaMainMenu0, null },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2 }, display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        int errorsAfterFailure = harness.Diagnostics.Errors.Count;

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal(2, display.Instructions.Count);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(errorsAfterFailure, harness.Diagnostics.Errors.Count);

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        BackgroundSeriesState presented = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, presented.EffectiveSeriesId);
        Assert.True(presented.Usable);
        Assert.True(presented.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, presented.DisplayedCandidateId);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new string?[]
            {
                BackgroundCandidateIds.VanillaMainMenu0,
                null,
                BackgroundCandidateIds.VanillaMainMenu1
            },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2, 3 }, display.Instructions.Select(instruction => instruction.SessionVersion));
    }

    [Fact]
    public void Partial_failure_on_reappearance_forgets_old_anti_repeat_progress_and_restores_ordinary()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(MainPairConfig, displayPort: display);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.pair"));
        string savedActiveSeries = InMemoryStore.Json(harness.Store.Saved);
        harness.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.Empty(display.Outstanding);

        harness.WithRandom(0);
        display.RemoveLayersThenThrow = new InvalidOperationException("controlled partial display failure");
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

        BackgroundSeriesState remembered = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
        Assert.Empty(display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal(new[] { 1 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new string?[]
            {
                BackgroundCandidateIds.VanillaMainMenu1,
                null,
                BackgroundCandidateIds.VanillaMainMenu0,
                null
            },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(new long[] { 1, 2, 3, 4 }, display.Instructions.Select(instruction => instruction.SessionVersion));

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal(4, display.Instructions.Count);
        Assert.Equal(new[] { 1 }, harness.Random.Bounds);
        Assert.Empty(display.Outstanding);

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.pair"));

        BackgroundSeriesState fresh = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.pair", fresh.EffectiveSeriesId);
        Assert.True(fresh.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, fresh.DisplayedCandidateId);
        Assert.Equal(savedActiveSeries, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, display.Instructions[4].Action);
    }

    [Fact]
    public void Visible_armed_selection_is_not_idempotent_until_its_presentation_succeeds()
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        RuntimeHarness harness = new(TwoLoadingConfig, catalog: catalog);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        harness.WithRandom(-1);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));

        BackgroundSeriesState armed = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", armed.EffectiveSeriesId);
        Assert.True(armed.Usable);
        Assert.False(armed.Active);
        Assert.Null(armed.DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));

        BackgroundSeriesState presented = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", presented.EffectiveSeriesId);
        Assert.True(presented.Active);
        Assert.Equal("loading-a", presented.DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        BackgroundSeriesDisplayInstruction shown = Assert.Single(harness.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, shown.Action);
        Assert.Equal("loading-a", shown.CandidateId);
        Assert.Equal(1, shown.SessionVersion);
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);

        int savesAfterPresentation = harness.Store.SaveAttempts;
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.Equal(savesAfterPresentation, harness.Store.SaveAttempts);
        Assert.Single(harness.Display.Instructions);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
    }

    [Fact]
    public void Hidden_selected_lifetime_is_idempotent_without_drawing_or_saving_again()
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        RuntimeHarness harness = new(TwoLoadingConfig, catalog: catalog);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));

        BackgroundSeriesState hidden = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", hidden.EffectiveSeriesId);
        Assert.True(hidden.Usable);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal("player.cycle", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Empty(harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Empty(harness.Diagnostics.Errors);
        int saves = harness.Store.SaveAttempts;

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));

        Assert.Equal(saves, harness.Store.SaveAttempts);
        Assert.Empty(harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Diagnostics.Errors);
        BackgroundSeriesState repeated = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", repeated.EffectiveSeriesId);
        Assert.True(repeated.Usable);
        Assert.False(repeated.Active);
        Assert.Null(repeated.DisplayedCandidateId);
    }
}
