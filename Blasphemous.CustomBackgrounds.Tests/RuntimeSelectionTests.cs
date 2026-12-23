using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RuntimeSelectionTests
{
    [Fact]
    public void Built_in_definitions_are_immutable_and_entries_keep_fixed_order_labels_and_no_default()
    {
        RuntimeHarness harness = new();
        harness.Catalog.Add("menu-mod", DisplayPosition.MainMenu);

        IList<BackgroundSeriesEntry> entries = harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu);

        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomModId,
                BuiltInBackgroundSeries.RandomAllId
            },
            entries.Select(entry => entry.Id));
        Assert.Equal(
            new[]
            {
                "Random Vanilla Backgrounds",
                "Random Mod Backgrounds",
                "Random Backgrounds"
            },
            entries.Select(entry => entry.DisplayName));
        Assert.All(entries, entry => Assert.Equal(entry.DisplayName, entry.Label));

        BackgroundSeriesDefinition vanilla = harness.Runtime.GetDefinition(BuiltInBackgroundSeries.RandomVanillaId);
        BackgroundSeriesDefinition mods = harness.Runtime.GetDefinition(BuiltInBackgroundSeries.RandomModId);
        BackgroundSeriesDefinition all = harness.Runtime.GetDefinition(BuiltInBackgroundSeries.RandomAllId);
        Assert.Equal(SeriesCandidateSource.VanillaOnly, vanilla.CandidateSource);
        Assert.Equal(SeriesCandidateSource.ModOnly, mods.CandidateSource);
        Assert.Equal(SeriesCandidateSource.All, all.CandidateSource);
        foreach (BackgroundSeriesDefinition definition in new[] { vanilla, mods, all })
        {
            Assert.Equal(BackgroundSeriesOwnership.BuiltIn, definition.Ownership);
            Assert.Equal(SeriesSelectionRule.Random, definition.SelectionRule);
            Assert.Equal(SeriesPresentationRule.OncePerDisplay, definition.PresentationRule);
            Assert.Null(definition.RotationIntervalSeconds);
            Assert.Null(definition.OwnerModId);
            Assert.Empty(definition.ExplicitCandidates);
            Assert.Throws<NotSupportedException>(() => definition.ExplicitCandidates.Add("changed"));
        }

        Assert.Equal(
            new[] { BuiltInBackgroundSeries.RandomVanillaId, BuiltInBackgroundSeries.RandomAllId },
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.Loading).Select(entry => entry.Id));
        BackgroundSeriesState initial = harness.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(initial.EffectiveSeriesId);
        Assert.False(initial.Usable);
        Assert.False(initial.Active);
        Assert.Null(initial.DisplayedCandidateId);
        Assert.Empty(harness.Display.Instructions);
    }

    [Fact]
    public void Role_eligibility_uses_live_unloaded_unlocked_and_registration_order()
    {
        RuntimeHarness harness = new();
        harness.Catalog
            .Add("locked-loading", DisplayPosition.Loading, unlocked: false)
            .Add("victory-only", DisplayPosition.Victory)
            .Add("unloaded-loading", DisplayPosition.Loading, loaded: false)
            .Add("first-loading", DisplayPosition.Loading)
            .Add("second-loading", DisplayPosition.Loading);
        harness.WithRandom(1);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Loading, BuiltInBackgroundSeries.RandomModId));
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));

        BackgroundSeriesDisplayInstruction instruction = Assert.Single(harness.Display.Instructions);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, instruction.Action);
        Assert.Equal(DisplayPosition.Loading, instruction.Position);
        Assert.Equal("second-loading", instruction.CandidateId);
        Assert.False(instruction.IsOriginal);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal("second-loading", harness.Display.Outstanding[DisplayPosition.Loading]);

        harness.Catalog.SetUnlocked("second-loading", false);
        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("first-loading", harness.Display.Instructions.Last().CandidateId);
        Assert.Empty(harness.Random.Bounds);

        harness.Catalog.Remove("first-loading");
        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal(
            DisplayPosition.Loading,
            harness.Display.Instructions.Last().Position);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.DoesNotContain(DisplayPosition.Loading, harness.Display.Outstanding.Keys);
    }

    [Theory]
    [InlineData(DisplayPosition.MainMenu, BackgroundCandidateIds.VanillaMainMenu0)]
    [InlineData(DisplayPosition.Loading, BackgroundCandidateIds.VanillaLoading)]
    [InlineData(DisplayPosition.Death, BackgroundCandidateIds.VanillaDeath)]
    [InlineData(DisplayPosition.Victory, BackgroundCandidateIds.VanillaVictory)]
    [InlineData(DisplayPosition.ArcadeIntro, BackgroundCandidateIds.VanillaArcadeIntro)]
    [InlineData(DisplayPosition.ArcadeLoading, BackgroundCandidateIds.VanillaArcadeLoading)]
    [InlineData(DisplayPosition.ArcadeDeath, BackgroundCandidateIds.VanillaArcadeDeath)]
    public void Each_position_has_its_real_original_candidate(DisplayPosition position, string expectedOriginal)
    {
        RuntimeHarness harness = new();
        harness.WithRandom(0);

        Assert.True(harness.Runtime.TrySetSeries(position, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.True(harness.Runtime.OnPositionShown(position));

        BackgroundSeriesDisplayInstruction instruction = Assert.Single(harness.Display.Instructions);
        Assert.Equal(expectedOriginal, instruction.CandidateId);
        Assert.True(instruction.IsOriginal);
        Assert.Equal(position == DisplayPosition.MainMenu ? new[] { 4 } : Array.Empty<int>(), harness.Random.Bounds);
        Assert.Equal(expectedOriginal, harness.Display.Outstanding[position]);
    }

    [Theory]
    [InlineData(0, BackgroundCandidateIds.VanillaMainMenu0)]
    [InlineData(1, BackgroundCandidateIds.VanillaMainMenu1)]
    [InlineData(2, BackgroundCandidateIds.VanillaMainMenu2)]
    [InlineData(3, BackgroundCandidateIds.VanillaMainMenu3)]
    [InlineData(4, "menu-a")]
    [InlineData(5, "menu-b")]
    public void Automatic_all_offers_originals_then_live_mods_in_order_and_maps_every_index(
        int controlledIndex,
        string expectedCandidate)
    {
        RuntimeHarness harness = new();
        harness.Catalog
            .Add("locked-menu", DisplayPosition.MainMenu, unlocked: false)
            .Add("menu-a", DisplayPosition.MainMenu)
            .Add("other-role", DisplayPosition.Loading)
            .Add("menu-b", DisplayPosition.MainMenu);
        harness.WithRandom(controlledIndex);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

        BackgroundSeriesDisplayInstruction instruction = Assert.Single(harness.Display.Instructions);
        Assert.Equal(expectedCandidate, instruction.CandidateId);
        Assert.Equal(controlledIndex < 4, instruction.IsOriginal);
        Assert.Equal(new[] { 6 }, harness.Random.Bounds);
    }

    [Fact]
    public void Registered_then_configured_entries_follow_built_ins_and_invalid_or_duplicate_definitions_are_isolated()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "reg-first", "name": "Tries To Replace Registered", "candidates": "All" },
                { "id": "player-z", "name": "Player Z", "candidates": "All" },
                { "id": "player-dup", "name": "Player Duplicate", "candidates": "All" },
                { "id": "player-dup", "name": "Later Duplicate", "candidates": "All" },
                { "id": "player-a", "name": "Player A", "candidates": "All" }
              ]
            }
            """;
        BackgroundSeriesDefinition[] registered =
        [
            new("reg-first", "Registered First", SeriesCandidateSource.All, []),
            new("", "Missing Identity", SeriesCandidateSource.All, []),
            new("reg-second", "Registered Second", SeriesCandidateSource.All, []),
            new("reg-duplicate", "First Registered Duplicate", SeriesCandidateSource.All, []),
            new("reg-duplicate", "Later Registered Duplicate", SeriesCandidateSource.All, []),
            new("reg-missing-name", " ", SeriesCandidateSource.All, []),
            new("reg-sequential", "Unsupported", SeriesCandidateSource.All, [], SeriesSelectionRule.Sequential),
            new(BuiltInBackgroundSeries.RandomAllId, "Cannot Replace Built In", SeriesCandidateSource.All, [])
        ];
        RuntimeHarness harness = new(config, registered);
        harness.Catalog.Add("menu-mod", DisplayPosition.MainMenu);

        IList<BackgroundSeriesEntry> entries = harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu);

        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomModId,
                BuiltInBackgroundSeries.RandomAllId,
                "reg-first",
                "reg-second",
                "reg-duplicate",
                "player-z",
                "player-dup",
                "player-a"
            },
            entries.Select(entry => entry.Id));
        Assert.Equal(
            new[]
            {
                "Random Vanilla Backgrounds",
                "Random Mod Backgrounds",
                "Random Backgrounds",
                "Registered First",
                "Registered Second",
                "First Registered Duplicate",
                "Player Z",
                "Player Duplicate",
                "Player A"
            },
            entries.Select(entry => entry.Label));
        Assert.Equal(BackgroundSeriesOwnership.Registered, harness.Runtime.GetDefinition("reg-first").Ownership);
        Assert.Equal(BackgroundSeriesOwnership.Player, harness.Runtime.GetDefinition("player-z").Ownership);
        Assert.Equal("Player Duplicate", harness.Runtime.GetDefinition("player-dup").Name);
        Assert.Null(harness.Runtime.GetDefinition("reg-sequential"));
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Empty(harness.Diagnostics.Errors);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
    }

    [Fact]
    public void Empty_pool_is_unavailable_reports_and_never_mutates_or_forces_a_default()
    {
        RuntimeHarness harness = new();
        harness.WithRandom(0);
        int savesBefore = harness.Store.SaveCount;

        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomModId));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, "not-defined"));
        Assert.False(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, " "));
        Assert.Equal(savesBefore, harness.Store.SaveCount);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Empty(harness.Random.Bounds);
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, harness.Store.Saved.MainMenu.Mode);
        Assert.Empty(harness.Store.Saved.MainMenu.SeriesId);

        harness.Catalog.Add("new-menu-mod", DisplayPosition.MainMenu);
        Assert.Contains(
            harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu),
            entry => entry.Id == BuiltInBackgroundSeries.RandomModId);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.Empty(harness.Display.Instructions);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("new-menu-mod", harness.Display.Instructions.Single().CandidateId);
        Assert.Empty(harness.Random.Bounds);
    }

    [Fact]
    public void Positions_have_independent_effective_state_memory_and_restores()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [
                { "id": "player.parallel", "name": "Parallel Choices", "candidates": "ModOnly" }
              ],
              "selections": { "loading": "player.parallel", "death": "player.parallel" }
            }
            """;
        MutableCatalog catalog = new MutableCatalog()
            .Add("loading-a", DisplayPosition.Loading)
            .Add("loading-b", DisplayPosition.Loading)
            .Add("death-a", DisplayPosition.Death)
            .Add("death-b", DisplayPosition.Death);
        RuntimeHarness harness = new(config, catalog: catalog);
        harness.WithRandom(0, 1, 0, 0);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Death).Active);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Death).Usable);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.MainMenu).Usable);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal("death-b", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Equal("loading-a", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);

        harness.Runtime.OnPositionHidden(DisplayPosition.Loading);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Loading).Active);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Loading).Usable);
        Assert.Equal("death-b", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.DoesNotContain(DisplayPosition.Loading, harness.Display.Outstanding.Keys);
        Assert.Equal("death-b", harness.Display.Outstanding[DisplayPosition.Death]);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Loading));
        Assert.Equal("loading-b", harness.Runtime.GetState(DisplayPosition.Loading).DisplayedCandidateId);
        Assert.Equal("death-b", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);

        harness.Runtime.OnPositionHidden(DisplayPosition.Death);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal("death-a", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 2, 1, 1 }, harness.Random.Bounds);
    }
}
