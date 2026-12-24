using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RuntimePresentationAndPersistenceTests
{
    private const string TwoCandidateConfig = """
        {
          "fadeDuration": 0.5,
          "series": [
            { "id": "player.cycle", "name": "Cycle", "candidates": "ModOnly" }
          ]
        }
        """;

    [Fact]
    public void Hide_retains_anti_repeat_memory_and_reappearance_redraws_once_but_reassert_is_idempotent()
    {
        RuntimeHarness harness = new(TwoCandidateConfig);
        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        harness.WithRandom(0, 0, 0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        int savesAfterSelection = harness.Store.SaveCount;
        Assert.Empty(harness.Display.Instructions);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Usable);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.Equal(savesAfterSelection, harness.Store.SaveCount);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Random.Bounds);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        int instructionsAfterShow = harness.Display.Instructions.Count;

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(savesAfterSelection, harness.Store.SaveCount);
        Assert.Equal(instructionsAfterShow, harness.Display.Instructions.Count);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Usable);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-b", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 1 }, harness.Random.Bounds);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 1, 1 }, harness.Random.Bounds);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect
            },
            harness.Display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(
            new long[] { 1, 2, 3, 4, 5 },
            harness.Display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);
    }

    [Fact]
    public void Hide_is_idempotent_and_shutdown_restores_every_remaining_managed_position()
    {
        RuntimeHarness harness = new();
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomVanillaId));
        harness.Runtime.OnPositionShown(DisplayPosition.Loading);
        harness.Runtime.OnPositionShown(DisplayPosition.Death);
        Assert.Equal(2, harness.Display.Outstanding.Count);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        int instructions = harness.Display.Instructions.Count;
        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.Equal(instructions, harness.Display.Instructions.Count);
        Assert.Equal("vanilla.death", harness.Display.Outstanding[DisplayPosition.Death]);
        Assert.Equal(BackgroundCandidateIds.VanillaLoading, harness.Display.Instructions.First().CandidateId);

        harness.Runtime.Shutdown();

        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal(DisplayPosition.Death, harness.Display.Instructions.Last().Position);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Death).Active);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
    }

    [Fact]
    public void Clearing_restores_ordinary_and_reselecting_same_id_uses_fresh_progress()
    {
        RuntimeHarness harness = new(TwoCandidateConfig);
        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        harness.WithRandom(0, 0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);

        harness.Runtime.SelectOrdinaryFromSelector(DisplayPosition.Loading);

        BackgroundSeriesState cleared = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Null(cleared.EffectiveSeriesId);
        Assert.False(cleared.Usable);
        Assert.False(cleared.Active);
        Assert.Null(cleared.DisplayedCandidateId);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal("", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        int savesAfterClear = harness.Store.SaveCount;
        int instructionsAfterClear = harness.Display.Instructions.Count;

        harness.Runtime.ClearSeries(DisplayPosition.Loading);
        Assert.Equal(savesAfterClear + 1, harness.Store.SaveCount);
        Assert.Equal(instructionsAfterClear, harness.Display.Instructions.Count);
        Assert.Equal("", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.Equal(new long[] { 1, 2, 3 }, harness.Display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2 }, harness.Random.Bounds);
    }

    [Fact]
    public void Switching_series_ends_the_old_selection_and_resets_its_progress()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.one", "name": "One", "candidates": "ModOnly" },
                { "id": "player.two", "name": "Two", "candidates": "ModOnly" }
              ]
            }
            """;
        RuntimeHarness harness = new(config);
        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        harness.WithRandom(0, 0, 0, 0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.one"));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.two"));
        Assert.Equal("player.two", harness.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, harness.Display.Instructions.Last().Action);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-b", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.one"));
        Assert.Equal("player.one", harness.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2, 1, 2 }, harness.Random.Bounds);
        Assert.Equal(
            new long[] { 1, 2, 3, 4, 5 },
            harness.Display.Instructions.Select(instruction => instruction.SessionVersion));
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);
    }

    [Fact]
    public void Losing_the_whole_pool_cancels_immediately_but_recovery_needs_explicit_reselection()
    {
        RuntimeHarness harness = new(TwoCandidateConfig);
        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        harness.WithRandom(0, 0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        int saves = harness.Store.SaveCount;

        harness.Catalog.SetUnlocked("loading-a", false).SetUnlocked("loading-b", false);
        harness.Runtime.Tick();

        BackgroundSeriesState cancelled = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", cancelled.EffectiveSeriesId);
        Assert.False(cancelled.Usable);
        Assert.False(cancelled.Active);
        Assert.Null(cancelled.DisplayedCandidateId);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal("player.cycle", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);
        Assert.Equal(saves, harness.Store.SaveCount);

        harness.Catalog.SetUnlocked("loading-a", true).SetUnlocked("loading-b", true);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Usable);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(2, harness.Display.Instructions.Count);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2 }, harness.Random.Bounds);
        Assert.Equal("loading-a", harness.Display.Outstanding[DisplayPosition.Loading]);
    }

    [Fact]
    public void Restored_main_menu_series_draws_on_first_appearance_and_restart_forgets_progress()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.main-cycle", "name": "Main Cycle", "candidates": "ModOnly" }
              ]
            }
            """;
        BackgroundSeriesSaveData saved = new();
        saved.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        saved.MainMenu.SeriesId = "player.main-cycle";
        MutableCatalog catalog = new MutableCatalog()
            .Add("menu-a", DisplayPosition.MainMenu)
            .Add("menu-b", DisplayPosition.MainMenu);
        RuntimeHarness first = new(config, saved: saved, catalog: catalog);
        first.WithRandom(0, 0);

        BackgroundSeriesState launch = first.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.main-cycle", launch.EffectiveSeriesId);
        Assert.True(launch.Usable);
        Assert.False(launch.Active);
        Assert.Null(launch.DisplayedCandidateId);
        Assert.Empty(first.Display.Instructions);

        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("menu-a", first.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        first.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("menu-b", first.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 1 }, first.Random.Bounds);
        Assert.Equal("series", first.Store.Saved.MainMenu.Mode);
        Assert.Equal("player.main-cycle", first.Store.Saved.MainMenu.SeriesId);

        RuntimeHarness restarted = new(
            config,
            saved: first.Store.Saved,
            catalog: new MutableCatalog()
                .Add("menu-a", DisplayPosition.MainMenu)
                .Add("menu-b", DisplayPosition.MainMenu));
        restarted.WithRandom(0);

        Assert.False(restarted.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.True(restarted.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("menu-a", restarted.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, restarted.Random.Bounds);
        BackgroundSeriesDisplayInstruction shown = Assert.Single(restarted.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, shown.Action);
        Assert.Equal("menu-a", shown.CandidateId);
        Assert.False(shown.IsOriginal);
    }

    [Fact]
    public void Unavailable_or_missing_saved_main_selection_is_remembered_but_never_reclaimed_automatically()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.main-cycle", "name": "Main Cycle", "candidates": "ModOnly" }
              ]
            }
            """;
        BackgroundSeriesSaveData saved = new();
        saved.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        saved.MainMenu.SeriesId = "player.main-cycle";
        MutableCatalog catalog = new(Array.Empty<BackgroundSeriesCatalogEntry>());
        RuntimeHarness harness = new(config, saved: saved, catalog: catalog);

        BackgroundSeriesState unavailable = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.main-cycle", unavailable.EffectiveSeriesId);
        Assert.False(unavailable.Usable);
        Assert.False(unavailable.Active);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("player.main-cycle", harness.Store.Saved.MainMenu.SeriesId);

        catalog.Add("late-mod", DisplayPosition.MainMenu);
        Assert.True(harness.Runtime.GetState(DisplayPosition.MainMenu).Usable);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Random.Bounds);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.main-cycle"));
        Assert.True(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Equal("late-mod", harness.Display.Instructions.Single().CandidateId);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
    }

    [Fact]
    public void Missing_saved_definition_and_unknown_mode_fall_back_without_touching_other_data()
    {
        BackgroundSeriesSaveData saved = new();
        saved.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        saved.MainMenu.SeriesId = "player.deleted";
        saved.Positions["arcadeDeath"] = new BackgroundSeriesPositionSaveData
        {
            EffectiveSeriesId = "player.other",
            LastConfiguredSeriesId = ""
        };
        RuntimeHarness harness = new(saved: saved);

        BackgroundSeriesState missing = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal("player.deleted", missing.EffectiveSeriesId);
        Assert.False(missing.Usable);
        Assert.False(missing.Active);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("player.deleted", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal("player.other", harness.Store.Saved.Positions["arcadeDeath"].EffectiveSeriesId);
        Assert.Equal("", harness.Store.Saved.Positions["arcadeDeath"].LastConfiguredSeriesId);

        BackgroundSeriesSaveData malformed = new();
        malformed.MainMenu.Mode = "not-a-mode";
        malformed.MainMenu.SeriesId = "unrelated";
        RuntimeHarness fallback = new(saved: malformed);

        Assert.Null(fallback.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Equal("ordinary", fallback.Store.Saved.MainMenu.Mode);
        Assert.Equal("", fallback.Store.Saved.MainMenu.SeriesId);
        Assert.NotEmpty(fallback.Diagnostics.Warnings);
    }

    [Fact]
    public void Non_menu_handoff_reconciles_raw_configuration_effective_actions_and_restart()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.one", "name": "One", "candidates": "ModOnly" },
                { "id": "player.two", "name": "Two", "candidates": "ModOnly" }
              ],
              "selections": {
                "loading": "player.one",
                "death": "player.two",
                "victory": "player.one"
              }
            }
            """;
        MutableCatalog catalog = new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading)
            .Add("death-a", DisplayPosition.Death)
            .Add("death-b", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory)
            .Add("victory-b", DisplayPosition.Victory)
            .Add("arcade-loading-a", DisplayPosition.ArcadeLoading)
            .Add("arcade-loading-b", DisplayPosition.ArcadeLoading);
        BackgroundSeriesSaveData saved = new();
        saved.Positions["loading"] = new BackgroundSeriesPositionSaveData
        {
            EffectiveSeriesId = "player.two",
            LastConfiguredSeriesId = "player.one"
        };
        saved.Positions["death"] = new BackgroundSeriesPositionSaveData
        {
            EffectiveSeriesId = "player.one",
            LastConfiguredSeriesId = "player.one"
        };
        saved.Positions["victory"] = new BackgroundSeriesPositionSaveData
        {
            EffectiveSeriesId = "player.two",
            LastConfiguredSeriesId = "player.one"
        };
        saved.Positions["arcadeIntro"] = new BackgroundSeriesPositionSaveData
        {
            EffectiveSeriesId = "player.ghost",
            LastConfiguredSeriesId = ""
        };
        RuntimeHarness harness = new(config, saved: saved, catalog: catalog);

        Assert.Equal("player.two", harness.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Usable);
        Assert.Equal("player.two", harness.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.Equal("player.two", harness.Runtime.GetState(DisplayPosition.Victory).EffectiveSeriesId);
        Assert.Equal("player.ghost", harness.Runtime.GetState(DisplayPosition.ArcadeIntro).EffectiveSeriesId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.ArcadeIntro).Usable);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.ArcadeLoading).EffectiveSeriesId);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.ArcadeDeath).EffectiveSeriesId);
        Assert.Equal(
            new[]
            {
                "loading",
                "death",
                "victory",
                "arcadeIntro",
                "arcadeLoading",
                "arcadeDeath"
            },
            harness.Store.Saved.Positions.Keys.OrderBy(key => key == "loading" ? 0 : key == "death" ? 1 : key == "victory" ? 2 : key == "arcadeIntro" ? 3 : key == "arcadeLoading" ? 4 : 5));
        Assert.Equal("player.one", harness.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        Assert.Equal("player.two", harness.Store.Saved.Positions["loading"].EffectiveSeriesId);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, "player.two"));
        Assert.Equal("player.two", harness.Store.Saved.Positions["victory"].EffectiveSeriesId);
        Assert.Equal("player.one", harness.Store.Saved.Positions["victory"].LastConfiguredSeriesId);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.ArcadeLoading, "player.one"));
        Assert.Equal("player.one", harness.Store.Saved.Positions["arcadeLoading"].EffectiveSeriesId);
        Assert.Equal("", harness.Store.Saved.Positions["arcadeLoading"].LastConfiguredSeriesId);
        harness.Runtime.ClearSeries(DisplayPosition.Death);
        Assert.Equal("", harness.Store.Saved.Positions["death"].EffectiveSeriesId);
        Assert.Equal("player.two", harness.Store.Saved.Positions["death"].LastConfiguredSeriesId);

        RuntimeHarness restarted = new(config, saved: harness.Store.Saved, catalog: catalog);

        Assert.Equal("player.two", restarted.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.Null(restarted.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.Equal("player.two", restarted.Runtime.GetState(DisplayPosition.Victory).EffectiveSeriesId);
        Assert.Equal("player.one", restarted.Runtime.GetState(DisplayPosition.ArcadeLoading).EffectiveSeriesId);
        Assert.Equal("player.ghost", restarted.Runtime.GetState(DisplayPosition.ArcadeIntro).EffectiveSeriesId);
        Assert.False(restarted.Runtime.GetState(DisplayPosition.ArcadeIntro).Usable);
        Assert.Equal("", restarted.Store.Saved.Positions["death"].EffectiveSeriesId);
        Assert.Equal("player.two", restarted.Store.Saved.Positions["death"].LastConfiguredSeriesId);

        const string changedConfig = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.one", "name": "One", "candidates": "ModOnly" },
                { "id": "player.two", "name": "Two", "candidates": "ModOnly" }
              ],
              "selections": {
                "loading": "player.two",
                "death": "player.one",
                "victory": "player.one",
                "arcadeLoading": "player.two"
              }
            }
            """;
        RuntimeHarness changed = new(changedConfig, saved: restarted.Store.Saved, catalog: catalog);

        Assert.Equal("player.two", changed.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.Equal("player.one", changed.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.True(changed.Runtime.GetState(DisplayPosition.Death).Usable);
        Assert.Equal("player.two", changed.Runtime.GetState(DisplayPosition.Victory).EffectiveSeriesId);
        Assert.Equal("player.two", changed.Runtime.GetState(DisplayPosition.ArcadeLoading).EffectiveSeriesId);
        Assert.Equal("player.ghost", changed.Runtime.GetState(DisplayPosition.ArcadeIntro).EffectiveSeriesId);
        Assert.Equal("player.two", changed.Store.Saved.Positions["loading"].LastConfiguredSeriesId);
        Assert.Equal("player.one", changed.Store.Saved.Positions["death"].LastConfiguredSeriesId);
        Assert.Equal("player.one", changed.Store.Saved.Positions["victory"].LastConfiguredSeriesId);
        Assert.Equal("player.two", changed.Store.Saved.Positions["arcadeLoading"].LastConfiguredSeriesId);
    }

    [Fact]
    public void Main_menu_save_uses_mode_and_stable_series_id_not_an_index_and_clear_restores_ordinary()
    {
        RuntimeHarness harness = new();
        harness.Catalog.Add("menu-a", DisplayPosition.MainMenu);
        harness.WithRandom(0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        string json = InMemoryStore.Json(harness.Store.Saved);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("builtin.random-all", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Contains("\"Mode\": \"series\"", json);
        Assert.Contains("\"SeriesId\": \"builtin.random-all\"", json);
        Assert.Contains("\"loading\":", json);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

        harness.Runtime.ClearSeries(DisplayPosition.MainMenu);

        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("", harness.Store.Saved.MainMenu.SeriesId);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Empty(harness.Display.Outstanding);
    }

    [Fact]
    public void Store_failure_on_try_set_and_clear_is_atomic_preserves_the_active_series_and_can_be_retried()
    {
        RuntimeHarness harness = new();
        harness.WithRandom(0);
        int initialSaves = harness.Store.SaveCount;
        harness.Store.FailSave = true;

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.Equal(initialSaves, harness.Store.SaveCount);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Empty(harness.Display.Instructions);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);

        harness.Store.FailSave = false;
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        int savedSeries = harness.Store.SaveCount;
        harness.Store.FailSave = true;
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.Equal(savedSeries, harness.Store.SaveCount);

        BackgroundSeriesState beforeFailedClear = harness.Runtime.GetState(DisplayPosition.MainMenu);
        BackgroundSeriesDisplayInstruction displayedBefore = harness.Display.Instructions.Last();
        Assert.False(harness.Runtime.ClearSeries(DisplayPosition.MainMenu));
        BackgroundSeriesState afterFailedClear = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(beforeFailedClear.EffectiveSeriesId, afterFailedClear.EffectiveSeriesId);
        Assert.Equal(beforeFailedClear.DisplayedCandidateId, afterFailedClear.DisplayedCandidateId);
        Assert.True(afterFailedClear.Active);
        Assert.Equal(displayedBefore, harness.Display.Instructions.Last());
        Assert.Single(harness.Display.Outstanding);
        Assert.Equal("series", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(savedSeries, harness.Store.SaveCount);
        int errorsAfterFailedClear = harness.Diagnostics.Errors.Count;
        Assert.True(errorsAfterFailedClear > 0);

        harness.Store.FailSave = false;
        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.MainMenu));
        Assert.Equal(errorsAfterFailedClear, harness.Diagnostics.Errors.Count);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal("ordinary", harness.Store.Saved.MainMenu.Mode);
        Assert.Equal("", harness.Store.Saved.MainMenu.SeriesId);
    }

    [Fact]
    public void Failed_first_display_forgets_progress_restores_ordinary_and_requires_explicit_reselection()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(TwoCandidateConfig, displayPort: display);
        harness.Catalog
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading);
        harness.WithRandom(-1, 0, 0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Empty(display.Instructions);
        Assert.Empty(display.Outstanding);
        Assert.Single(harness.Diagnostics.Errors);
        Assert.Equal("player.cycle", harness.Runtime.GetState(DisplayPosition.Loading).EffectiveSeriesId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        display.RemoveLayersThenThrow = new InvalidOperationException("controlled display failure");
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(2, display.Instructions.Count);
        BackgroundSeriesDisplayInstruction attempt = display.Instructions[0];
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, attempt.Action);
        Assert.Equal("loading-a", attempt.CandidateId);
        Assert.Equal(1, attempt.SessionVersion);
        BackgroundSeriesDisplayInstruction restore = display.Instructions[1];
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, restore.Action);
        Assert.Null(restore.CandidateId);
        Assert.Equal(2, restore.SessionVersion);
        Assert.Empty(display.Outstanding);
        Assert.Equal(2, harness.Diagnostics.Errors.Count);
        BackgroundSeriesState remembered = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.cycle", remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2 }, harness.Random.Bounds);

        display.RemoveLayersThenThrow = null;
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(2, display.Instructions.Count);
        Assert.Equal(new[] { 2, 2 }, harness.Random.Bounds);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, "player.cycle"));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2, 2 }, harness.Random.Bounds);
        Assert.Equal("loading-a", display.Outstanding[DisplayPosition.Loading]);
        Assert.Equal(
            new[]
            {
                BackgroundSeriesDisplayAction.ShowDirect,
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                BackgroundSeriesDisplayAction.ShowDirect
            },
            display.Instructions.Select(instruction => instruction.Action));
        Assert.Equal(new long[] { 1, 2, 3 }, display.Instructions.Select(instruction => instruction.SessionVersion));
    }
}
