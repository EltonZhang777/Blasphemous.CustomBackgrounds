using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Persistence;
using Blasphemous.CustomBackgrounds.Series;
using System;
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
}
