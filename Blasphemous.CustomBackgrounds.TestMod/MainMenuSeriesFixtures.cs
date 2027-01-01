using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Blasphemous.ModdingAPI.Files;
using System;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Registers the verification plugin's own real main-menu and loading backgrounds through the
/// ordinary public registration contract. They exercise random-mod and explicit-mod pools in a
/// manual run without implementing any product selection, presentation or persistence rules.
/// </summary>
internal static class MainMenuSeriesFixtures
{
    internal const string RegisteredSeriesId = "fixture.registered-kytarra-pair";
    internal const string RegisteredSeriesName = "Test Registered Fixture Pair";
    internal const string RegisteredLoadingSeriesId = "fixture.registered-loading-pair";
    internal const string RegisteredLoadingSeriesName = "Test Registered Loading Pair";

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

    internal static readonly string[] LoadingBackgroundInfoFiles = new[]
    {
        "series_loading_fixture_a.json",
        "series_loading_fixture_b.json"
    };

    internal static readonly string[] RegisteredLoadingSeriesCandidates = new[]
    {
        "series_loading_fixture_a",
        "series_loading_fixture_b"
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

        for (int i = 0; i < LoadingBackgroundInfoFiles.Length; i++)
        {
            string infoFile = LoadingBackgroundInfoFiles[i];
            try
            {
                provider.RegisterBackground(new LoadingBackground(fileHandler, infoFile));
                ModLog.Info("[SERIES_FIXTURE] loading-prepared file=" + infoFile);
            }
            catch (Exception exception)
            {
                ModLog.Error("[SERIES_FIXTURE] loading-failed file=" + infoFile + " error=" + exception.GetType().Name + ": " + exception.Message);
            }
        }

        RegisterSeries(provider, RegisteredSeriesId, RegisteredSeriesName, RegisteredSeriesCandidates);
        RegisterSeries(provider, RegisteredLoadingSeriesId, RegisteredLoadingSeriesName, RegisteredLoadingSeriesCandidates);
    }

    private static void RegisterSeries(
        ModServiceProvider provider,
        string seriesId,
        string displayName,
        string[] candidates)
    {
        try
        {
            bool accepted = provider.RegisterBackgroundSeries(new BackgroundSeriesDefinition(
                seriesId,
                displayName,
                SeriesCandidateSource.Explicit,
                candidates,
                SeriesSelectionRule.Random,
                SeriesPresentationRule.OncePerDisplay));
            ModLog.Info("[SERIES_FIXTURE] series id=" + seriesId + " accepted=" + accepted + " owner=" + ModInfo.ModId);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_FIXTURE] failed series id=" + seriesId + " error=" + exception.GetType().Name + ": " + exception.Message);
        }
    }
}
