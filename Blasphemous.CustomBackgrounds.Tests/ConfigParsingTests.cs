using Blasphemous.CustomBackgrounds.Series;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class ConfigParsingTests
{
    [Fact]
    public void Old_empty_config_is_readable_and_never_forces_a_series()
    {
        Config config = JsonConvert.DeserializeObject<Config>("{}")!;

        RuntimeHarness harness = new(JsonConvert.SerializeObject(config));

        Assert.Equal(0.5, harness.Runtime.FadeDurationSeconds);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Empty(harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu)
            .Where(entry => entry.Id == BuiltInBackgroundSeries.RandomModId));
        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomAllId
            },
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu).Select(entry => entry.Id));

        foreach (DisplayPosition position in AllPositions)
        {
            BackgroundSeriesState state = harness.Runtime.GetState(position);
            Assert.Null(state.EffectiveSeriesId);
            Assert.False(state.Usable);
            Assert.False(state.Active);
            Assert.Null(state.DisplayedCandidateId);
        }

        Assert.Empty(harness.Display.Instructions);
        Assert.Equal(0.5, harness.Runtime.FadeDurationSeconds);
        Assert.Empty(harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading)
            .Where(entry => entry.Id.StartsWith("player.", System.StringComparison.Ordinal)));
    }

    [Fact]
    public void Actual_config_object_roundtrips_valid_player_shape()
    {
        const string json = """
            {
              "fadeDuration": 0.75,
              "series": [
                {
                  "id": "player.mix",
                  "name": "My Mix",
                  "candidates": "All",
                  "selection": "Random",
                  "presentation": "OncePerDisplay"
                }
              ],
              "selections": { "loading": "player.mix" }
            }
            """;

        Config config = JsonConvert.DeserializeObject<Config>(json)!;
        RuntimeHarness harness = new(JsonConvert.SerializeObject(config));

        Assert.Equal(0.75, harness.Runtime.FadeDurationSeconds);
        Assert.Empty(harness.Diagnostics.Warnings);
        BackgroundSeriesDefinition definition = harness.Runtime.GetDefinition("player.mix");
        Assert.NotNull(definition);
        Assert.Equal("My Mix", definition.Name);
        Assert.Equal(BackgroundSeriesOwnership.Player, definition.Ownership);
        Assert.Equal(SeriesCandidateSource.All, definition.CandidateSource);
        Assert.Equal(SeriesSelectionRule.Random, definition.SelectionRule);
        Assert.Equal(SeriesPresentationRule.OncePerDisplay, definition.PresentationRule);
        Assert.Null(definition.RotationIntervalSeconds);
        Assert.Null(definition.OwnerModId);

        BackgroundSeriesState loading = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("player.mix", loading.EffectiveSeriesId);
        Assert.True(loading.Usable);
        Assert.False(loading.Active);
        Assert.Null(loading.DisplayedCandidateId);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
    }

    [Theory]
    [InlineData("{\"fadeDuration\":\"slow\"}")]
    [InlineData("{\"fadeDuration\":0}")]
    [InlineData("{\"fadeDuration\":-2.5}")]
    [InlineData("{\"fadeDuration\":null}")]
    public void Invalid_fade_falls_back_with_diagnostic(string json)
    {
        RuntimeHarness harness = new(json);

        Assert.Equal(0.5, harness.Runtime.FadeDurationSeconds);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
    }

    [Theory]
    [InlineData("0.25", 0.25)]
    [InlineData("1", 1.0)]
    [InlineData("2.75", 2.75)]
    public void Valid_fade_is_retained(string token, double expected)
    {
        RuntimeHarness harness = new("{\"fadeDuration\":" + token + "}");

        Assert.Equal(expected, harness.Runtime.FadeDurationSeconds);
        Assert.Empty(harness.Diagnostics.Warnings);
    }

    [Fact]
    public void One_malformed_definition_or_non_numeric_interval_does_not_hide_valid_definitions()
    {
        const string json = """
            {
              "fadeDuration": "slow",
              "series": [
                { "id": "bad.name", "name": "Bad", "candidates": "NotARule" },
                42,
                { "id": "bad.timed", "name": "Bad Timed", "candidates": "All",
                  "presentation": "TimedRotation", "intervalSeconds": "soon" },
                { "id": "bad.sequence", "name": "Bad Sequence", "candidates": "VanillaOnly",
                  "selection": "Sequential" },
                { "id": "good.explicit", "name": "Good Explicit", "candidates": "Explicit",
                  "explicitCandidates": ["vanilla.main-menu.3", "missing-mod", "vanilla.main-menu.3"],
                  "selection": "random", "presentation": "onceperdisplay", "intervalSeconds": 3.5 },
                { "id": "good.all", "name": "Good All", "candidates": "all",
                  "selection": "Random", "presentation": "OncePerDisplay" }
              ],
              "selections": {
                "loading": "good.all",
                "death": 42,
                "victory": "",
                "arcadeIntro": "player.unknown",
                "mainMenu": "good.explicit",
                "notAPosition": "good.explicit"
              }
            }
            """;

        RuntimeHarness harness = new(json);

        Assert.Equal(0.5, harness.Runtime.FadeDurationSeconds);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Null(harness.Runtime.GetDefinition("bad.name"));
        Assert.Null(harness.Runtime.GetDefinition("bad.timed"));
        Assert.Null(harness.Runtime.GetDefinition("bad.sequence"));
        Assert.NotNull(harness.Runtime.GetDefinition("good.explicit"));
        Assert.NotNull(harness.Runtime.GetDefinition("good.all"));
        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomAllId,
                "good.explicit",
                "good.all"
            },
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu).Select(entry => entry.Id));

        BackgroundSeriesState loading = harness.Runtime.GetState(DisplayPosition.Loading);
        Assert.Equal("good.all", loading.EffectiveSeriesId);
        Assert.True(loading.Usable);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.Victory).EffectiveSeriesId);
        BackgroundSeriesState unknown = harness.Runtime.GetState(DisplayPosition.ArcadeIntro);
        Assert.Equal("player.unknown", unknown.EffectiveSeriesId);
        Assert.False(unknown.Usable);
        Assert.False(unknown.Active);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
    }

    [Fact]
    public void Explicit_candidates_filter_forbidden_wrong_role_locked_unloaded_unknown_and_duplicates()
    {
        const string json = """
            {
              "fadeDuration": 0.5,
              "series": [
                {
                  "id": "player.picked",
                  "name": "Picked Originals And Mods",
                  "candidates": "Explicit",
                  "explicitCandidates": [
                    "vanilla.main-menu.2",
                    "locked-mod",
                    "wrong-role",
                    "unknown-mod",
                    "vanilla.main-menu.2",
                    "loaded-mod",
                    "vanilla.loading"
                  ],
                  "selection": "Random",
                  "presentation": "OncePerDisplay"
                }
              ]
            }
            """;

        RuntimeHarness harness = new(json);
        harness.Catalog
            .Add("locked-mod", DisplayPosition.MainMenu, unlocked: false)
            .Add("wrong-role", DisplayPosition.Loading)
            .Add("loaded-mod", DisplayPosition.MainMenu);
        harness.WithRandom(0, 0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "player.picked"));
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.NotEmpty(harness.Diagnostics.Warnings);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        BackgroundSeriesDisplayInstruction first = harness.Display.Instructions.Last();
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, first.Action);
        Assert.Equal(BackgroundCandidateIds.VanillaMainMenu2, first.CandidateId);
        Assert.True(first.IsOriginal);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        harness.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        BackgroundSeriesDisplayInstruction second = harness.Display.Instructions.Last();
        Assert.Equal("loaded-mod", second.CandidateId);
        Assert.False(second.IsOriginal);
        Assert.Equal(new[] { 2, 1 }, harness.Random.Bounds);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
    }

    [Fact]
    public void Explicit_non_menu_series_only_accepts_registered_candidates_for_that_role()
    {
        const string json = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.death", "name": "Death Pick", "candidates": "Explicit",
                  "explicitCandidates": ["vanilla.death", "death-a", "victory-a"] }
              ]
            }
            """;
        RuntimeHarness harness = new(json);
        harness.Catalog
            .Add("death-a", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory);
        harness.WithRandom(0);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, "player.death"));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));

        BackgroundSeriesDisplayInstruction instruction = harness.Display.Instructions.Single();
        Assert.Equal("death-a", instruction.CandidateId);
        Assert.False(instruction.IsOriginal);
        Assert.Empty(harness.Random.Bounds);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
    }

    private static readonly DisplayPosition[] AllPositions =
    [
        DisplayPosition.MainMenu,
        DisplayPosition.Loading,
        DisplayPosition.Death,
        DisplayPosition.Victory,
        DisplayPosition.ArcadeIntro,
        DisplayPosition.ArcadeLoading,
        DisplayPosition.ArcadeDeath
    ];
}
