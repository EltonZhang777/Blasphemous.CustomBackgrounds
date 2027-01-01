using Blasphemous.CustomBackgrounds.Series;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class MainMenuSeriesLifecycleTests
{
    [Theory]
    [InlineData(BuiltInBackgroundSeries.RandomVanillaId)]
    [InlineData(BuiltInBackgroundSeries.RandomModId)]
    [InlineData(BuiltInBackgroundSeries.RandomAllId)]
    public void Every_builtin_random_preset_draws_once_on_each_main_menu_appearance(string seriesId)
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("menu-mod-a", DisplayPosition.MainMenu)
            .Add("menu-mod-b", DisplayPosition.MainMenu);
        RuntimeHarness harness = new RuntimeHarness(catalog: catalog);
        harness.WithRandom(0, 0, 0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, seriesId));
        Assert.Empty(harness.Display.Instructions);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        string first = harness.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId;
        Assert.NotNull(first);
        Assert.Single(harness.Random.Bounds);

        // Re-assertion while the same appearance stays visible is not a new draw.
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal(first, harness.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Single(harness.Random.Bounds);

        // Leaving to a save and entering the main menu again is a fresh appearance. It draws
        // again, excludes the previous candidate while more than one remains, and persists only
        // the series identity.
        harness.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        string second = harness.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId;
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
        Assert.Equal(2, harness.Random.Bounds.Count);
        Assert.Equal(seriesId, harness.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, harness.Store.Saved.MainMenu.Mode);
    }
}
