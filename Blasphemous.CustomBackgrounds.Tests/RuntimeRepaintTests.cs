using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RuntimeRepaintTests
{
    private const string LoadingPairConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.loading-pair",
              "name": "Loading Pair",
              "candidates": "Explicit",
              "explicitCandidates": [ "loading-a", "loading-b" ],
              "selection": "Random",
              "presentation": "OncePerDisplay"
            }
          ]
        }
        """;

    [Fact]
    public void Reapply_reemits_the_displayed_original_without_drawing_or_saving_again()
    {
        RuntimeHarness harness = new();
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(2);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        int savesAfterSelection = harness.Store.SaveAttempts;
        string savedAfterSelection = InMemoryStore.Json(harness.Store.Saved);
        int warningsAfterSelection = harness.Diagnostics.Warnings.Count;
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu2, harness.Display.Outstanding[DisplayPosition.MainMenu]);

        Assert.True(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));

        BackgroundSeriesState state = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, state.EffectiveSeriesId);
        Assert.True(state.Usable);
        Assert.True(state.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu2, state.DisplayedCandidateId);
        Assert.Equal(2, harness.Display.Instructions.Count);
        BackgroundSeriesDisplayInstruction repaint = harness.Display.Instructions[1];
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, repaint.Action);
        Assert.Equal(DisplayPosition.MainMenu, repaint.Position);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu2, repaint.CandidateId);
        Assert.True(repaint.IsOriginal);
        Assert.Equal(2, repaint.SessionVersion);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu2, harness.Display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(savesAfterSelection, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterSelection, InMemoryStore.Json(harness.Store.Saved));
        Assert.Empty(harness.Diagnostics.Errors);
        Assert.Equal(warningsAfterSelection, harness.Diagnostics.Warnings.Count);

        // A repaint is not a fresh draw: selecting the still-displayed lifetime stays idempotent.
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.Equal(2, harness.Display.Instructions.Count);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(savesAfterSelection, harness.Store.SaveAttempts);
    }

    [Fact]
    public void Repeated_reapply_tracks_a_nonoriginal_candidate_without_new_progress()
    {
        MutableCatalog catalog = new MutableCatalog().Add("mod.menu.one", DisplayPosition.MainMenu);
        RuntimeHarness harness = new(catalog: catalog);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomModId));
        int savesAfterSelection = harness.Store.SaveAttempts;
        string savedAfterSelection = InMemoryStore.Json(harness.Store.Saved);
        BackgroundSeriesDisplayInstruction first = Assert.Single(harness.Display.Instructions);
        Assert.Equal("mod.menu.one", first.CandidateId);
        Assert.False(first.IsOriginal);
        Assert.Equal(1, first.SessionVersion);

        Assert.True(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));
        Assert.True(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));

        Assert.Equal(3, harness.Display.Instructions.Count);
        Assert.All(
            harness.Display.Instructions,
            instruction =>
            {
                Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, instruction.Action);
                Assert.Equal(DisplayPosition.MainMenu, instruction.Position);
                Assert.Equal("mod.menu.one", instruction.CandidateId);
                Assert.False(instruction.IsOriginal);
            });
        Assert.Equal(new long[] { 1, 2, 3 }, harness.Display.Instructions.Select(instruction => instruction.SessionVersion));
        BackgroundSeriesState state = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, state.EffectiveSeriesId);
        Assert.True(state.Active);
        Assert.Equal("mod.menu.one", state.DisplayedCandidateId);
        Assert.Equal("mod.menu.one", harness.Display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Empty(harness.Random.Bounds);
        Assert.Equal(savesAfterSelection, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterSelection, InMemoryStore.Json(harness.Store.Saved));
        Assert.Empty(harness.Diagnostics.Errors);
    }

    [Fact]
    public void Reapply_uses_the_requested_position_not_only_the_main_menu()
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        RuntimeHarness harness = new(LoadingPairConfig, catalog: catalog);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.loading-pair"));
        harness.WithRandom(1);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        int savesAfterShow = harness.Store.SaveAttempts;
        string savedAfterShow = InMemoryStore.Json(harness.Store.Saved);

        Assert.True(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.Loading));

        Assert.Equal(2, harness.Display.Instructions.Count);
        Assert.All(harness.Display.Instructions, instruction => Assert.Equal(DisplayPosition.Loading, instruction.Position));
        BackgroundSeriesDisplayInstruction repaint = harness.Display.Instructions[1];
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, repaint.Action);
        Assert.Equal("loading-b", repaint.CandidateId);
        Assert.False(repaint.IsOriginal);
        Assert.Equal(2, repaint.SessionVersion);
        Assert.Equal("loading-b", harness.Display.Outstanding[DisplayPosition.Loading]);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal(savesAfterShow, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterShow, InMemoryStore.Json(harness.Store.Saved));
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
    }

    [Fact]
    public void Ordinary_hidden_and_cleared_states_emit_nothing_on_reapply()
    {
        RuntimeHarness ordinary = new();
        Assert.False(ordinary.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        int ordinarySaves = ordinary.Store.SaveAttempts;
        Assert.False(ordinary.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));
        Assert.Empty(ordinary.Display.Instructions);
        Assert.Empty(ordinary.Random.Bounds);
        Assert.Equal(ordinarySaves, ordinary.Store.SaveAttempts);

        RuntimeHarness harness = new();
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.NotEmpty(harness.Display.Outstanding);
        harness.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.Empty(harness.Display.Outstanding);
        int instructionsAfterHide = harness.Display.Instructions.Count;
        int savesAfterHide = harness.Store.SaveAttempts;
        string savedAfterHide = InMemoryStore.Json(harness.Store.Saved);

        // The remembered lifetime is hidden, not displayed. Repair must not draw or present it.
        Assert.False(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));
        Assert.Equal(instructionsAfterHide, harness.Display.Instructions.Count);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(savesAfterHide, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterHide, InMemoryStore.Json(harness.Store.Saved));
        BackgroundSeriesState hidden = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, hidden.EffectiveSeriesId);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);

        harness.Runtime.ClearSeries(DisplayPosition.MainMenu);
        int instructionsAfterClear = harness.Display.Instructions.Count;
        int savesAfterClear = harness.Store.SaveAttempts;
        Assert.False(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));
        BackgroundSeriesState cleared = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(cleared.EffectiveSeriesId);
        Assert.False(cleared.Usable);
        Assert.False(cleared.Active);
        Assert.Null(cleared.DisplayedCandidateId);
        Assert.Equal(instructionsAfterClear, harness.Display.Instructions.Count);
        Assert.Equal(savesAfterClear, harness.Store.SaveAttempts);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Empty(harness.Display.Outstanding);
    }

    [Fact]
    public void Cancelled_unavailable_selection_cannot_be_reapplied_even_though_its_identity_is_remembered()
    {
        MutableCatalog catalog = new MutableCatalog().Add("mod.menu.one", DisplayPosition.MainMenu);
        RuntimeHarness harness = new(catalog: catalog);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        catalog.Remove("mod.menu.one");
        harness.Runtime.Tick();
        int savesAfterCancel = harness.Store.SaveAttempts;
        int instructionCountAfterCancel = harness.Display.Instructions.Count;
        Assert.Equal(2, instructionCountAfterCancel);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.True(harness.Runtime.GetState(DisplayPosition.MainMenu).Usable == false);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);

        Assert.False(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));

        BackgroundSeriesState cancelled = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, cancelled.EffectiveSeriesId);
        Assert.False(cancelled.Usable);
        Assert.False(cancelled.Active);
        Assert.Null(cancelled.DisplayedCandidateId);
        Assert.Equal(instructionCountAfterCancel, harness.Display.Instructions.Count);
        Assert.Empty(harness.Random.Bounds);
        Assert.Equal(savesAfterCancel, harness.Store.SaveAttempts);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Empty(harness.Diagnostics.Errors);
    }

    [Fact]
    public void Failed_reapply_drops_untrusted_progress_keeps_the_remembered_id_and_requires_explicit_retry()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(displayPort: display);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        int savesAfterSelection = harness.Store.SaveAttempts;
        string savedAfterSelection = InMemoryStore.Json(harness.Store.Saved);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu1, display.Outstanding[DisplayPosition.MainMenu]);
        display.RemoveLayersThenThrow = new InvalidOperationException("controlled repaint failure");

        Assert.False(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));

        BackgroundSeriesState remembered = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Empty(display.Outstanding);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(savesAfterSelection, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterSelection, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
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
                BackgroundCandidateIds.VanillaMainMenu1,
                null
            },
            display.Instructions.Select(instruction => instruction.CandidateId));
        Assert.Equal(
            new[] { true, true, false },
            display.Instructions.Select(instruction => instruction.IsOriginal));
        Assert.Equal(new long[] { 1, 2, 3 }, display.Instructions.Select(instruction => instruction.SessionVersion));
        int errorsAfterFailure = harness.Diagnostics.Errors.Count;
        int savesAfterFailure = harness.Store.SaveAttempts;

        // A visible but disarmed remembered selection must not redraw until explicitly selected.
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.False(harness.Runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu));
        Assert.Equal(3, display.Instructions.Count);
        Assert.Equal(errorsAfterFailure, harness.Diagnostics.Errors.Count);
        Assert.Equal(savesAfterFailure, harness.Store.SaveAttempts);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));

        // Progress was forgotten with the failed repaint: index zero is mapped from the full pool,
        // not from an anti-repeat-filtered remainder that excluded the earlier candidate.
        BackgroundSeriesState fresh = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, fresh.EffectiveSeriesId);
        Assert.True(fresh.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, fresh.DisplayedCandidateId);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.Equal(4, display.Instructions.Count);
        BackgroundSeriesDisplayInstruction retry = display.Instructions[3];
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, retry.Action);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu0, retry.CandidateId);
        Assert.True(retry.IsOriginal);
        Assert.Equal(4, retry.SessionVersion);
        Assert.Equal(new[] { 4 }, harness.Random.Bounds);
        Assert.Equal(savesAfterFailure + 1, harness.Store.SaveAttempts);
        Assert.Equal(savedAfterSelection, InMemoryStore.Json(harness.Store.Saved));
    }
}
