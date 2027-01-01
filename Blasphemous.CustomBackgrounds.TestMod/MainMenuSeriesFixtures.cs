using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Blasphemous.ModdingAPI.Files;
using System;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Registers the verification plugin's own real main-menu backgrounds through the ordinary
/// public registration contract. They exercise random-mod and explicit-mod pools in a manual run.
/// </summary>
internal static class MainMenuSeriesFixtures
{
    internal const string RegisteredSeriesId = "fixture.registered-kytarra-pair";
    internal const string RegisteredSeriesName = "Test Registered Fixture Pair";

    internal static readonly string[] BackgroundInfoFiles = new[]
    {
        "series_fixture_a.json",
        "series_fixture_b.json"
    };

    internal static readonly string[] RegisteredSeriesCandidates = new[]
    {
        "series_fixture_a",
        "series_fixture_b"
    };

    internal static void Register(ModServiceProvider provider, FileHandler fileHandler)
    {
        for (int i = 0; i < BackgroundInfoFiles.Length; i++)
        {
            string infoFile = BackgroundInfoFiles[i];
            try
            {
                provider.RegisterBackground(new MainMenuBackground(fileHandler, infoFile));
                ModLog.Info("[SERIES_FIXTURE] prepared file=" + infoFile);
            }
            catch (Exception exception)
            {
                // A fixture failure must not suppress the normal startup marker or other fixtures.
                ModLog.Error("[SERIES_FIXTURE] failed file=" + infoFile + " error=" + exception.GetType().Name + ": " + exception.Message);
            }
        }

        try
        {
            bool accepted = provider.RegisterBackgroundSeries(new BackgroundSeriesDefinition(
                RegisteredSeriesId,
                RegisteredSeriesName,
                SeriesCandidateSource.Explicit,
                RegisteredSeriesCandidates,
                SeriesSelectionRule.Random,
                SeriesPresentationRule.OncePerDisplay));
            ModLog.Info("[SERIES_FIXTURE] series id=" + RegisteredSeriesId + " accepted=" + accepted + " owner=" + ModInfo.ModId);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_FIXTURE] failed series id=" + RegisteredSeriesId + " error=" + exception.GetType().Name + ": " + exception.Message);
        }
    }
}
