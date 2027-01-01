using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Persistence;
using Blasphemous.CustomBackgrounds.Series;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class ProductionPersistenceBridgeTests
{
    [Fact]
    public void Persistence_failure_rolls_back_the_live_global_save_reference()
    {
        BackgroundSeriesSaveData original = new();
        original.MainMenu.Mode = BackgroundSeriesSaveModes.Ordinary;
        GlobalSaveData global = new() { backgroundSeries = original };
        BackgroundSeriesSaveData replacement = new();
        replacement.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        replacement.MainMenu.SeriesId = BuiltInBackgroundSeries.RandomAllId;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => GlobalSaveBackgroundSeriesStore.Commit(
                global,
                replacement,
                () => throw new InvalidOperationException("controlled persistence failure")));

        Assert.Equal("controlled persistence failure", error.Message);
        Assert.Same(original, global.backgroundSeries);
        Assert.Equal("ordinary", global.backgroundSeries.MainMenu.Mode);
        Assert.Equal("", global.backgroundSeries.MainMenu.SeriesId);
    }

    [Fact]
    public void Successful_persistence_publishes_the_new_reference_before_saving()
    {
        BackgroundSeriesSaveData original = new();
        GlobalSaveData global = new() { backgroundSeries = original };
        BackgroundSeriesSaveData replacement = new();
        replacement.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        replacement.MainMenu.SeriesId = "fixture.series";
        BackgroundSeriesSaveData? observedByStore = null;
        bool persisted = false;

        GlobalSaveBackgroundSeriesStore.Commit(
            global,
            replacement,
            () =>
            {
                observedByStore = global.backgroundSeries;
                persisted = true;
            });

        Assert.True(persisted);
        Assert.Same(replacement, global.backgroundSeries);
        Assert.Same(replacement, observedByStore);
        Assert.Equal("ordinary", original.MainMenu.Mode);
    }

    [Fact]
    public void Clearing_a_series_through_the_real_commit_is_atomic_on_failure_then_persists_the_staged_ordinary_snapshot_on_retry()
    {
        BackgroundSeriesSaveData active = new();
        active.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
        active.MainMenu.SeriesId = BuiltInBackgroundSeries.RandomAllId;
        GlobalSaveData global = new()
        {
            backgroundSeries = active,
            currentModMainMenuBg = "beta"
        };
        SharedGlobalSeriesStore store = new(global);
        RecordingDisplay display = new();
        RecordingDiagnostics diagnostics = new();
        ControlledRandom random = new();
        random.Configure(0);
        BackgroundSeriesRuntime runtime = new(
            Array.Empty<BackgroundSeriesDefinition>(),
            "{}",
            new FixedClock(),
            random,
            display,
            new MutableCatalog(),
            diagnostics,
            store);

        Assert.True(runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.True(runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Contains(display.Outstanding, pair => pair.Key == DisplayPosition.MainMenu);
        BackgroundSeriesSaveData liveSeriesSnapshot = global.backgroundSeries;
        int savesBeforeExit = store.SuccessfulSaves;
        string? lastPersistedJson = store.LastPersistedJson;

        // The first real GlobalSaveBackgroundSeriesStore.Commit publishes the ordinary snapshot
        // then fails to write it. Commit itself restores the shared object's active series reference.
        store.FailNextSave = true;
        Assert.False(runtime.ClearSeries(DisplayPosition.MainMenu));
        Assert.True(store.Failed);
        Assert.Same(liveSeriesSnapshot, global.backgroundSeries);
        Assert.Equal(BackgroundSeriesSaveModes.Series, global.backgroundSeries.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, global.backgroundSeries.MainMenu.SeriesId);
        Assert.Equal("beta", global.currentModMainMenuBg);
        Assert.Equal(lastPersistedJson, store.LastPersistedJson);
        Assert.Equal(savesBeforeExit, store.SuccessfulSaves);
        BackgroundSeriesState retained = runtime.GetState(DisplayPosition.MainMenu);
        Assert.True(retained.Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, retained.EffectiveSeriesId);
        Assert.Equal(retained.DisplayedCandidateId, display.Outstanding[DisplayPosition.MainMenu]);
        Assert.NotEmpty(diagnostics.Errors);

        // The staged legacy ordinary field is already on the shared object for the controller's
        // single ClearSeries write. A later successful write must serialize ordinary, not the
        // runtime's previous series that a failed save restored.
        global.currentModMainMenuBg = "";
        Assert.True(runtime.ClearSeries(DisplayPosition.MainMenu));
        Assert.Equal(savesBeforeExit + 1, store.SuccessfulSaves);
        Assert.NotEqual(lastPersistedJson, store.LastPersistedJson);
        JObject written = JObject.Parse(store.LastPersistedJson!);
        GlobalSaveData roundTrip = JsonConvert.DeserializeObject<GlobalSaveData>(store.LastPersistedJson!)!;
        Assert.Equal("ordinary", roundTrip.backgroundSeries.MainMenu.Mode);
        Assert.Equal("", roundTrip.backgroundSeries.MainMenu.SeriesId);
        Assert.Equal("", roundTrip.currentModMainMenuBg);
        Assert.Equal("", (string?)written["currentModMainMenuBg"]);
        BackgroundSeriesState cleared = runtime.GetState(DisplayPosition.MainMenu);
        Assert.False(cleared.Active);
        Assert.Null(cleared.EffectiveSeriesId);
        Assert.DoesNotContain(display.Outstanding, pair => pair.Key == DisplayPosition.MainMenu);
    }

    [Fact]
    public void Legacy_ordinary_save_without_series_data_is_preserved_across_main_menu_API_set_and_clear()
    {
        GlobalSaveData legacy = JsonConvert.DeserializeObject<GlobalSaveData>(
            "{\"currentModMainMenuBg\":\"legacy-mod\",\"unlockedBackgrounds\":[\"legacy-a\",\"legacy-b\"]}")!;
        // A genuine old file predates the series field entirely.
        legacy.backgroundSeries = null!;
        SharedGlobalSeriesStore store = new(legacy);
        RecordingDisplay display = new();
        ControlledRandom random = new();
        random.Configure(0);
        BackgroundSeriesRuntime runtime = new(
            Array.Empty<BackgroundSeriesDefinition>(),
            "{}",
            new FixedClock(),
            random,
            display,
            new MutableCatalog(),
            new RecordingDiagnostics(),
            store);

        BackgroundSeriesState initial = runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(initial.EffectiveSeriesId);
        Assert.False(initial.Usable);
        Assert.False(initial.Active);
        Assert.Null(initial.DisplayedCandidateId);
        Assert.False(initial.DisplayedCandidateIsOriginal);
        Assert.Equal("legacy-mod", legacy.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, legacy.unlockedBackgrounds);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, legacy.backgroundSeries.MainMenu.Mode);
        Assert.Equal("", legacy.backgroundSeries.MainMenu.SeriesId);
        GlobalSaveData afterLoad = JsonConvert.DeserializeObject<GlobalSaveData>(store.LastPersistedJson!)!;
        Assert.Equal("legacy-mod", afterLoad.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, afterLoad.unlockedBackgrounds);

        Assert.False(runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.True(runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomVanillaId));
        BackgroundSeriesState selected = runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, selected.EffectiveSeriesId);
        Assert.True(selected.Active);
        Assert.True(selected.DisplayedCandidateIsOriginal);
        Assert.Equal("legacy-mod", legacy.currentModMainMenuBg);
        GlobalSaveData afterSet = JsonConvert.DeserializeObject<GlobalSaveData>(store.LastPersistedJson!)!;
        Assert.Equal("legacy-mod", afterSet.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, afterSet.unlockedBackgrounds);
        Assert.Equal(BackgroundSeriesSaveModes.Series, afterSet.backgroundSeries.MainMenu.Mode);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, afterSet.backgroundSeries.MainMenu.SeriesId);

        Assert.True(runtime.ClearSeries(DisplayPosition.MainMenu));
        BackgroundSeriesState cleared = runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(cleared.EffectiveSeriesId);
        Assert.False(cleared.Active);
        Assert.Null(cleared.DisplayedCandidateId);
        Assert.False(cleared.DisplayedCandidateIsOriginal);
        Assert.Equal("legacy-mod", legacy.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, legacy.unlockedBackgrounds);
        GlobalSaveData afterClear = JsonConvert.DeserializeObject<GlobalSaveData>(store.LastPersistedJson!)!;
        Assert.Equal("legacy-mod", afterClear.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, afterClear.unlockedBackgrounds);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, afterClear.backgroundSeries.MainMenu.Mode);
        Assert.Equal("", afterClear.backgroundSeries.MainMenu.SeriesId);

        BackgroundSeriesRuntime restarted = new(
            Array.Empty<BackgroundSeriesDefinition>(),
            "{}",
            new FixedClock(),
            random,
            display,
            new MutableCatalog(),
            new RecordingDiagnostics(),
            store);
        BackgroundSeriesState restored = restarted.GetState(DisplayPosition.MainMenu);
        Assert.Null(restored.EffectiveSeriesId);
        Assert.False(restored.Active);
        Assert.Equal("legacy-mod", legacy.currentModMainMenuBg);
        Assert.Equal(new[] { "legacy-a", "legacy-b" }, legacy.unlockedBackgrounds);
    }

    private sealed class SharedGlobalSeriesStore : IBackgroundSeriesStore
    {
        private readonly GlobalSaveData _global;

        internal SharedGlobalSeriesStore(GlobalSaveData global)
        {
            _global = global;
        }

        internal bool FailNextSave { get; set; }

        internal bool Failed { get; private set; }

        internal int SuccessfulSaves { get; private set; }

        internal string? LastPersistedJson { get; private set; }

        public BackgroundSeriesSaveData Load()
        {
            return _global.backgroundSeries ?? new BackgroundSeriesSaveData();
        }

        public void Save(BackgroundSeriesSaveData state)
        {
            GlobalSaveBackgroundSeriesStore.Commit(
                _global,
                state,
                () =>
                {
                    if (FailNextSave)
                    {
                        FailNextSave = false;
                        Failed = true;
                        throw new IOException("controlled shared global save failure");
                    }

                    LastPersistedJson = JsonConvert.SerializeObject(_global);
                    SuccessfulSaves++;
                });
        }
    }
}
