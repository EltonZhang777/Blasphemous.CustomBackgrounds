using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class PublicSelectionAndLoadingTests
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
          ],
          "selections": { "loading": "player.loading-pair" }
        }
        """;

    private const string ChangedLoadingSelectionConfig = """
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
          ],
          "selections": { "loading": "builtin.random-mod" }
        }
        """;

    private const string LoadingPairDefinitionsOnlyConfig = """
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

    private const string ExplicitCandidateConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.mixed-loading",
              "name": "Mixed Loading",
              "candidates": "Explicit",
              "explicitCandidates": [ "vanilla.loading", "loading-mod-a" ]
            },
            {
              "id": "player.original-only-loading",
              "name": "Original Only Loading",
              "candidates": "Explicit",
              "explicitCandidates": [ "vanilla.loading" ]
            }
          ]
        }
        """;

    private const string RejectionConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.loading-pair",
              "name": "Loading Pair",
              "candidates": "Explicit",
              "explicitCandidates": [ "loading-a", "loading-b" ]
            },
            {
              "id": "player.loading-unavailable",
              "name": "Unavailable Loading",
              "candidates": "Explicit",
              "explicitCandidates": [ "missing-loading" ]
            },
            {
              "id": "player.menu-only",
              "name": "Menu Only",
              "candidates": "Explicit",
              "explicitCandidates": [ "menu-mod-a" ]
            }
          ],
          "selections": { "loading": "player.loading-pair" }
        }
        """;

    [Fact]
    public void Configured_loading_selection_draws_directly_then_a_newer_API_original_survives_unchanged_config_restart()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness first = new(LoadingPairConfig, catalog: catalog);
        int savesAfterLoad = first.Store.SaveAttempts;

        BackgroundSeriesState initial = first.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", initial.EffectiveSeriesId);
        Assert.True(initial.Usable);
        Assert.False(initial.Active);
        Assert.Null(initial.DisplayedCandidateId);
        Assert.False(initial.DisplayedCandidateIsOriginal);

        first.WithRandom(0);
        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction configured = Assert.Single(first.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, configured.Action);
        Assert.Equal(DisplayPosition.Loading, configured.Position);
        Assert.Equal("loading-a", configured.CandidateId);
        Assert.False(configured.IsOriginal);
        Assert.Equal(1, configured.SessionVersion);
        Assert.Equal(savesAfterLoad, first.Store.SaveAttempts);
        BackgroundSeriesState modState = first.Runtime.GetState(DisplayPosition.Loading);
        Assert.True(modState.Active);
        Assert.Equal("loading-a", modState.DisplayedCandidateId);
        Assert.False(modState.DisplayedCandidateIsOriginal);

        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomVanillaId));
        BackgroundSeriesDisplayInstruction original = first.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, original.Action);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, original.CandidateId);
        Assert.True(original.IsOriginal);
        Assert.Equal(2, original.SessionVersion);
        Assert.Equal(savesAfterLoad + 1, first.Store.SaveAttempts);

        BackgroundSeriesState originalState = first.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, originalState.EffectiveSeriesId);
        Assert.True(originalState.Usable);
        Assert.True(originalState.Active);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, originalState.DisplayedCandidateId);
        Assert.True(originalState.DisplayedCandidateIsOriginal);
        Assert.Equal("player.loading-pair", first.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, first.Store.Saved.Positions["loading"].EffectiveSeriesId);

        int savesAfterSelection = first.Store.SaveAttempts;
        int instructionsAfterSelection = first.Display.Instructions.Count;
        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.Equal(savesAfterSelection, first.Store.SaveAttempts);
        Assert.Equal(instructionsAfterSelection, first.Display.Instructions.Count);
        BackgroundSeriesState afterReassert = first.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(originalState.EffectiveSeriesId, afterReassert.EffectiveSeriesId);
        Assert.Equal(originalState.Usable, afterReassert.Usable);
        Assert.Equal(originalState.Active, afterReassert.Active);
        Assert.Equal(originalState.DisplayedCandidateId, afterReassert.DisplayedCandidateId);
        Assert.Equal(originalState.DisplayedCandidateIsOriginal, afterReassert.DisplayedCandidateIsOriginal);

        // The authored configuration is still the same literal; only the persisted choice changed.
        Assert.Equal("player.loading-pair", first.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        RuntimeHarness restarted = new(
            LoadingPairConfig,
            saved: first.Store.Saved,
            catalog: catalog);
        BackgroundSeriesState restored = restarted.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, restored.EffectiveSeriesId);
        Assert.True(restored.Usable);
        Assert.False(restored.Active);
        Assert.Null(restored.DisplayedCandidateId);
        Assert.False(restored.DisplayedCandidateIsOriginal);

        int restartedSaves = restarted.Store.SaveAttempts;
        Assert.True(restarted.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction fresh = Assert.Single(restarted.Display.Instructions);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, fresh.CandidateId);
        Assert.True(fresh.IsOriginal);
        Assert.Equal(1, fresh.SessionVersion);
        Assert.Equal(restartedSaves, restarted.Store.SaveAttempts);
        Assert.Equal("player.loading-pair", restarted.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, restarted.Store.Saved.Positions["loading"].EffectiveSeriesId);
    }

    [Fact]
    public void Unchanged_config_does_not_override_an_API_clear_on_the_next_launch()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness first = new(LoadingPairConfig, catalog: catalog);
        first.WithRandom(0);
        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.True(first.Runtime.ClearSeries(DisplayPosition.Loading));
        Assert.Equal("", first.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("player.loading-pair", first.Store.Saved.Positions["loading"].LastConfiguredSeriesId);

        RuntimeHarness restarted = new(
            LoadingPairConfig,
            saved: first.Store.Saved,
            catalog: catalog);

        BackgroundSeriesState state = restarted.Runtime.GetState(DisplayPosition.Loading);
        Assert.Null(state.EffectiveSeriesId);
        Assert.False(state.Usable);
        Assert.False(state.Active);
        Assert.False(restarted.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Empty(restarted.Display.Instructions);
        Assert.Equal("", restarted.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("player.loading-pair", restarted.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
    }

    [Fact]
    public void Changed_configured_selection_is_an_explicit_replacement_of_a_newer_API_clear()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness first = new(LoadingPairConfig, catalog: catalog);
        first.WithRandom(0);
        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.True(first.Runtime.ClearSeries(DisplayPosition.Loading));

        RuntimeHarness changed = new(
            ChangedLoadingSelectionConfig,
            saved: first.Store.Saved,
            catalog: catalog);

        BackgroundSeriesState state = changed.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, state.EffectiveSeriesId);
        Assert.True(state.Usable);
        Assert.False(state.Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, changed.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, changed.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        changed.WithRandom(0);
        Assert.True(changed.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", Assert.Single(changed.Display.Instructions).CandidateId);
    }

    [Fact]
    public void Removed_configured_selection_is_an_explicit_replacement_of_a_newer_API_set()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness first = new(LoadingPairConfig, catalog: catalog);
        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, first.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("player.loading-pair", first.Store.Saved.Positions["loading"].LastConfiguredSeriesId);

        RuntimeHarness removed = new(
            LoadingPairDefinitionsOnlyConfig,
            saved: first.Store.Saved,
            catalog: catalog);

        BackgroundSeriesState state = removed.Runtime.GetState(DisplayPosition.Loading);
        Assert.Null(state.EffectiveSeriesId);
        Assert.False(state.Usable);
        Assert.False(removed.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Empty(removed.Display.Instructions);
        Assert.Equal("", removed.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("", removed.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
    }

    [Theory]
    [InlineData("builtin.random-mod")]
    [InlineData("fixture.registered-loading-pair")]
    [InlineData("player.loading-pair")]
    public void Configuration_can_select_builtin_registered_or_player_loading_series(string seriesId)
    {
        MutableCatalog catalog = new();
        catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        BackgroundSeriesDefinition registered = RegisteredLoadingPair();
        RuntimeHarness harness = new(
            ConfigWithLoadingSelection(seriesId),
            registered: new[] { registered },
            catalog: catalog);

        BackgroundSeriesState state = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(seriesId, state.EffectiveSeriesId);
        Assert.True(state.Usable);
        Assert.False(state.Active);
        Assert.Contains(
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading),
            entry => entry.Id == seriesId);
        Assert.Equal(seriesId, harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal(seriesId, harness.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
    }

    [Fact]
    public void API_switches_loading_among_all_ownership_kinds_without_altering_main_menu_state()
    {
        MutableCatalog catalog = new();
        catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        RuntimeHarness harness = new(
            ConfigWithLoadingSelection(BuiltInBackgroundSeries.RandomModId),
            registered: new[] { RegisteredLoadingPair() },
            catalog: catalog);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Display.Instructions.Last().CandidateId);
        Assert.False(harness.Display.Instructions.Last().IsOriginal);

        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "fixture.registered-loading-pair"));
        BackgroundSeriesState registeredState = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("fixture.registered-loading-pair", registeredState.EffectiveSeriesId);
        Assert.Equal("loading-b", registeredState.DisplayedCandidateId);
        Assert.False(registeredState.DisplayedCandidateIsOriginal);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.loading-pair"));
        BackgroundSeriesState playerState = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", playerState.EffectiveSeriesId);
        Assert.Equal("loading-a", playerState.DisplayedCandidateId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Equal("player.loading-pair", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["loading"].LastConfiguredSeriesId);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(harness.Runtime.GetState(DisplayPosition.MainMenu).Usable);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        BackgroundSeriesState stillShowing = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.True(stillShowing.Active);
        Assert.Equal("loading-a", stillShowing.DisplayedCandidateId);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        BackgroundSeriesState mainState = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, mainState.EffectiveSeriesId);
        Assert.Equal("vanilla.main-menu.0", mainState.DisplayedCandidateId);
        Assert.True(mainState.DisplayedCandidateIsOriginal);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);

        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.MainMenu));
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.DoesNotContain(harness.Display.Outstanding, pair => pair.Key == DisplayPosition.MainMenu);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal(DisplayPosition.MainMenu, harness.Display.Instructions.Last().Position);
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);

        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.Loading));
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal(DisplayPosition.Loading, harness.Display.Instructions.Last().Position);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
    }

    [Fact]
    public void Loading_sources_treat_the_singleton_original_as_a_real_candidate_and_reject_it_from_explicit_lists()
    {
        RuntimeHarness vanilla = new();
        vanilla.Catalog.Add("loading-mod-a", DisplayPosition.Loading);
        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomModId,
                BuiltInBackgroundSeries.RandomAllId
            },
            vanilla.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading).Select(entry => entry.Id));

        Assert.True(vanilla.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.Empty(vanilla.Display.Instructions);
        Assert.True(vanilla.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction directOriginal = Assert.Single(vanilla.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, directOriginal.Action);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, directOriginal.CandidateId);
        Assert.True(directOriginal.IsOriginal);
        BackgroundSeriesState originalState = vanilla.Runtime.GetState(DisplayPosition.Loading);
        Assert.True(originalState.Usable);
        Assert.True(originalState.Active);
        Assert.True(originalState.DisplayedCandidateIsOriginal);

        vanilla.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, vanilla.Display.Instructions.Last().Action);
        BackgroundSeriesState hidden = vanilla.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, hidden.EffectiveSeriesId);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);
        Assert.False(hidden.DisplayedCandidateIsOriginal);

        RuntimeHarness allOriginal = new();
        allOriginal.Catalog.Add("loading-mod-a", DisplayPosition.Loading);
        allOriginal.WithRandom(0);
        Assert.True(allOriginal.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(allOriginal.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction allFirst = Assert.Single(allOriginal.Display.Instructions);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, allFirst.CandidateId);
        Assert.True(allFirst.IsOriginal);
        Assert.Equal(new[] { 2 }, allOriginal.Random.Bounds);

        RuntimeHarness allMod = new();
        allMod.Catalog.Add("loading-mod-a", DisplayPosition.Loading);
        allMod.WithRandom(1);
        Assert.True(allMod.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(allMod.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction allSecond = Assert.Single(allMod.Display.Instructions);
        Assert.Equal("loading-mod-a", allSecond.CandidateId);
        Assert.False(allSecond.IsOriginal);
        BackgroundSeriesState modState = allMod.Runtime.GetState(DisplayPosition.Loading);
        Assert.True(modState.Active);
        Assert.False(modState.DisplayedCandidateIsOriginal);

        RuntimeHarness explicitHarness = new(ExplicitCandidateConfig);
        explicitHarness.Catalog.Add("loading-mod-a", DisplayPosition.Loading);
        Assert.Contains(
            explicitHarness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading),
            entry => entry.Id == "player.mixed-loading");
        Assert.DoesNotContain(
            explicitHarness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading),
            entry => entry.Id == "player.original-only-loading");
        int savesBeforeRejected = explicitHarness.Store.SaveAttempts;
        Assert.False(explicitHarness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.original-only-loading"));
        Assert.Equal(savesBeforeRejected, explicitHarness.Store.SaveAttempts);
        Assert.True(explicitHarness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.mixed-loading"));
        Assert.True(explicitHarness.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction mixed = Assert.Single(explicitHarness.Display.Instructions);
        Assert.Equal("loading-mod-a", mixed.CandidateId);
        Assert.False(mixed.IsOriginal);
        Assert.Contains(
            explicitHarness.Diagnostics.Warnings,
            warning => warning.IndexOf("cannot use original 'vanilla.loading'", StringComparison.Ordinal) >= 0);
    }

    [Fact]
    public void Rejected_API_sets_leave_an_active_choice_presentation_and_persisted_snapshot_unchanged()
    {
        MutableCatalog catalog = LoadingCatalog().Add("menu-mod-a", DisplayPosition.MainMenu);
        RuntimeHarness harness = new(RejectionConfig, catalog: catalog);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesState before = harness.Runtime.GetState(DisplayPosition.Loading);
        string savedBefore = InMemoryStore.Json(harness.Store.Saved);
        int savesBefore = harness.Store.SaveAttempts;
        int instructionsBefore = harness.Display.Instructions.Count;

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, ""));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "   "));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "missing.series"));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.loading-unavailable"));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.menu-only"));

        BackgroundSeriesState afterRejected = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal(before.EffectiveSeriesId, afterRejected.EffectiveSeriesId);
        Assert.Equal(before.Usable, afterRejected.Usable);
        Assert.Equal(before.Active, afterRejected.Active);
        Assert.Equal(before.DisplayedCandidateId, afterRejected.DisplayedCandidateId);
        Assert.Equal(before.DisplayedCandidateIsOriginal, afterRejected.DisplayedCandidateIsOriginal);
        Assert.Equal(savedBefore, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal(savesBefore, harness.Store.SaveAttempts);
        Assert.Equal(instructionsBefore, harness.Display.Instructions.Count);
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Empty(harness.Diagnostics.Errors);

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.Loading, null!));
        Assert.Equal(savedBefore, InMemoryStore.Json(harness.Store.Saved));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => harness.Runtime.GetState((DisplayPosition)999));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => harness.Runtime.GetAvailableSeriesEntries((DisplayPosition)999));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => harness.Runtime.TrySetSeries((DisplayPosition)999, BuiltInBackgroundSeries.RandomAllId));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => harness.Runtime.ClearSeries((DisplayPosition)999));
    }

    [Fact]
    public void Clear_failure_preserves_the_active_loading_choice_and_success_is_immediate_idempotent_and_persisted()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness harness = new(LoadingPairConfig, catalog: catalog);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        string activeSaved = InMemoryStore.Json(harness.Store.Saved);
        int instructionsWhileActive = harness.Display.Instructions.Count;

        harness.Store.FailSave = true;
        Assert.False(harness.Runtime.ClearSeries(DisplayPosition.Loading));
        BackgroundSeriesState retained = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", retained.EffectiveSeriesId);
        Assert.True(retained.Usable);
        Assert.True(retained.Active);
        Assert.Equal("loading-a", retained.DisplayedCandidateId);
        Assert.Equal(activeSaved, InMemoryStore.Json(harness.Store.Saved));
        Assert.Equal(instructionsWhileActive, harness.Display.Instructions.Count);
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);

        harness.Store.FailSave = false;
        int savesBeforeSuccess = harness.Store.SaveAttempts;
        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.Loading));
        BackgroundSeriesState cleared = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Null(cleared.EffectiveSeriesId);
        Assert.False(cleared.Usable);
        Assert.False(cleared.Active);
        Assert.Null(cleared.DisplayedCandidateId);
        Assert.False(cleared.DisplayedCandidateIsOriginal);
        Assert.Equal(savesBeforeSuccess + 1, harness.Store.SaveAttempts);
        BackgroundSeriesDisplayInstruction restore = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, restore.Action);
        Assert.Equal(DisplayPosition.Loading, restore.Position);
        Assert.Equal(2, restore.SessionVersion);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal("", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("player.loading-pair", harness.Store.Saved.Positions["loading"].LastConfiguredSeriesId);

        int instructionsAfterClear = harness.Display.Instructions.Count;
        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.Loading));
        Assert.Equal(savesBeforeSuccess + 2, harness.Store.SaveAttempts);
        Assert.Equal(instructionsAfterClear, harness.Display.Instructions.Count);
        Assert.Equal("", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal("player.loading-pair", harness.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
    }

    [Fact]
    public void Lost_loading_availability_restores_ordinary_immediately_and_does_not_retake_over_when_the_pool_returns()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness harness = new(LoadingPairConfig, catalog: catalog);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));

        harness.Catalog.Remove("loading-a").Remove("loading-b");
        harness.Runtime.Tick();

        BackgroundSeriesState unavailable = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", unavailable.EffectiveSeriesId);
        Assert.False(unavailable.Usable);
        Assert.False(unavailable.Active);
        Assert.Null(unavailable.DisplayedCandidateId);
        Assert.False(unavailable.DisplayedCandidateIsOriginal);
        BackgroundSeriesDisplayInstruction fallback = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, fallback.Action);
        Assert.Equal(2, fallback.SessionVersion);
        Assert.Empty(harness.Display.Outstanding);

        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        BackgroundSeriesState availableAgain = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", availableAgain.EffectiveSeriesId);
        Assert.True(availableAgain.Usable);
        Assert.False(availableAgain.Active);
        Assert.Contains(
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading),
            entry => entry.Id == "player.loading-pair");
        int instructionsAfterFallback = harness.Display.Instructions.Count;
        int boundsAfterFallback = harness.Random.Bounds.Count;

        harness.Runtime.Tick();
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(instructionsAfterFallback, harness.Display.Instructions.Count);
        Assert.Equal(boundsAfterFallback, harness.Random.Bounds.Count);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.loading-pair"));
        BackgroundSeriesState explicitlyReselected = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.True(explicitlyReselected.Active);
        Assert.Equal("loading-a", explicitlyReselected.DisplayedCandidateId);
        Assert.False(explicitlyReselected.DisplayedCandidateIsOriginal);
        Assert.Equal(3, harness.Display.Instructions.Last().SessionVersion);
    }

    [Fact]
    public void Hiding_and_shutdown_cleanup_loading_immediately_without_clearing_the_usable_selection()
    {
        MutableCatalog catalog = LoadingCatalog();
        RuntimeHarness harness = new(LoadingPairConfig, catalog: catalog);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        BackgroundSeriesState hidden = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", hidden.EffectiveSeriesId);
        Assert.True(hidden.Usable);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);
        Assert.False(hidden.DisplayedCandidateIsOriginal);
        BackgroundSeriesDisplayInstruction hideRestore = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, hideRestore.Action);
        Assert.Equal(2, hideRestore.SessionVersion);
        Assert.Empty(harness.Display.Outstanding);
        int instructionsAfterHide = harness.Display.Instructions.Count;
        harness.Runtime.Tick();
        Assert.Equal(instructionsAfterHide, harness.Display.Instructions.Count);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        BackgroundSeriesDisplayInstruction reshow = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, reshow.Action);
        Assert.Equal("loading-b", reshow.CandidateId);
        Assert.Equal(3, reshow.SessionVersion);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);

        harness.Runtime.Shutdown();
        BackgroundSeriesState afterShutdown = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.loading-pair", afterShutdown.EffectiveSeriesId);
        Assert.True(afterShutdown.Usable);
        Assert.False(afterShutdown.Active);
        Assert.Null(afterShutdown.DisplayedCandidateId);
        Assert.False(afterShutdown.DisplayedCandidateIsOriginal);
        BackgroundSeriesDisplayInstruction shutdownRestore = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, shutdownRestore.Action);
        Assert.Equal(4, shutdownRestore.SessionVersion);
        Assert.Empty(harness.Display.Outstanding);
        int instructionsAfterShutdown = harness.Display.Instructions.Count;
        harness.Runtime.Shutdown();
        Assert.Equal(instructionsAfterShutdown, harness.Display.Instructions.Count);
    }

    private static BackgroundSeriesDefinition RegisteredLoadingPair()
    {
        return new BackgroundSeriesDefinition(
            "fixture.registered-loading-pair",
            "Registered Loading Pair",
            SeriesCandidateSource.Explicit,
            new[] { "loading-a", "loading-b" },
            SeriesSelectionRule.Random,
            SeriesPresentationRule.OncePerDisplay);
    }

    private static MutableCatalog LoadingCatalog()
    {
        return new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
    }

    private static string ConfigWithLoadingSelection(string seriesId)
    {
        return """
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
              ],
              "selections": { "loading": "__SERIES_ID__" }
            }
            """.Replace("__SERIES_ID__", seriesId);
    }
}
