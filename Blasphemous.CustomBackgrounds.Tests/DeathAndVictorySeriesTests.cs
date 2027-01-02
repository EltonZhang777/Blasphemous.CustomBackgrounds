using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class DeathAndVictorySeriesTests
{
    private const string ConfiguredPositions = """
        {
          "fadeDuration": 0.5,
          "series": [
            {
              "id": "player.death-pair",
              "name": "Death Pair",
              "candidates": "Explicit",
              "explicitCandidates": [ "death-a", "death-b", "victory-a", "vanilla.death", "locked-death", "missing-death" ]
            },
            {
              "id": "player.victory-pair",
              "name": "Victory Pair",
              "candidates": "Explicit",
              "explicitCandidates": [ "victory-a", "victory-b", "death-a", "vanilla.victory" ]
            }
          ],
          "selections": {
            "death": "player.death-pair",
            "victory": "player.victory-pair"
          }
        }
        """;

    [Fact]
    public void Configured_death_and_victory_resolve_only_their_own_eligible_mods_and_draw_independently()
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("death-a", DisplayPosition.Death)
            .Add("death-b", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory)
            .Add("victory-b", DisplayPosition.Victory)
            .Add("locked-death", DisplayPosition.Death, unlocked: false);
        RuntimeHarness harness = new(ConfiguredPositions, catalog: catalog);
        harness.WithRandom(0, 1);

        Assert.Equal("player.death-pair", harness.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.Equal("player.victory-pair", harness.Runtime.GetState(DisplayPosition.Victory).EffectiveSeriesId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Death).Usable);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).Usable);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Death).Active);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Victory).Active);
        Assert.Empty(harness.Display.Instructions);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Victory));

        BackgroundSeriesDisplayInstruction death = harness.Display.Instructions[0];
        Assert.Equal(DisplayPosition.Death, death.Position);
        Assert.Equal("death-a", death.CandidateId);
        Assert.False(death.IsOriginal);
        BackgroundSeriesDisplayInstruction victory = harness.Display.Instructions[1];
        Assert.Equal(DisplayPosition.Victory, victory.Position);
        Assert.Equal("victory-b", victory.CandidateId);
        Assert.False(victory.IsOriginal);
        Assert.Equal(new[] { 2, 2 }, harness.Random.Bounds);
        Assert.Equal("death-a", harness.Display.Outstanding[DisplayPosition.Death]);
        Assert.Equal("victory-b", harness.Display.Outstanding[DisplayPosition.Victory]);
        Assert.NotEmpty(harness.Diagnostics.Warnings);
        Assert.Empty(harness.Diagnostics.Errors);
    }

    [Fact]
    public void All_pools_start_with_each_positions_original_then_position_scoped_mods_and_anti_repeat_is_independent()
    {
        RuntimeHarness harness = new();
        harness.Catalog
            .Add("death-a", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory)
            .Add("death-b", DisplayPosition.Death)
            .Add("victory-b", DisplayPosition.Victory);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomAllId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomAllId));

        harness.WithRandom(0, 0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        Assert.Equal(BackgroundCandidateIds.VanillaDeath, harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateIsOriginal);
        Assert.Equal(BackgroundCandidateIds.VanillaVictory, harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateIsOriginal);
        Assert.Equal(new[] { 3, 3 }, harness.Random.Bounds);
        int victoryInstructions = harness.Display.Instructions.Count(instruction => instruction.Position == DisplayPosition.Victory);
        long victorySession = harness.Display.Instructions.Last(instruction => instruction.Position == DisplayPosition.Victory).SessionVersion;

        // Death's original is excluded on its next appearance. Index 1 then selects the second
        // eligible mod in registration order; Victory has not drawn again or changed candidate.
        harness.Runtime.OnPositionHidden(DisplayPosition.Death);
        harness.WithRandom(1);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        BackgroundSeriesState deathMod = harness.Runtime.GetState(DisplayPosition.Death);
        Assert.Equal("death-b", deathMod.DisplayedCandidateId);
        Assert.False(deathMod.DisplayedCandidateIsOriginal);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        // Death's previous mod is excluded too, so the original returns independently of the
        // still-displayed Victory original and of Victory's persisted anti-repeat memory.
        harness.Runtime.OnPositionHidden(DisplayPosition.Death);
        harness.WithRandom(0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal(BackgroundCandidateIds.VanillaDeath, harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal(BackgroundCandidateIds.VanillaVictory, harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).Active);
        Assert.Equal(victoryInstructions, harness.Display.Instructions.Count(instruction => instruction.Position == DisplayPosition.Victory));
        Assert.Equal(victorySession, harness.Display.Instructions.Last(instruction => instruction.Position == DisplayPosition.Victory).SessionVersion);
        Assert.Equal("vanilla.death", harness.Display.Outstanding[DisplayPosition.Death]);
        Assert.Equal("vanilla.victory", harness.Display.Outstanding[DisplayPosition.Victory]);
    }

    [Fact]
    public void Random_mod_uses_each_positions_live_pool_and_a_singleton_without_consuming_randomness()
    {
        RuntimeHarness harness = new();
        harness.Catalog
            .Add("death-only", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory)
            .Add("victory-b", DisplayPosition.Victory)
            .Add("locked-death", DisplayPosition.Death, unlocked: false)
            .Add("unloaded-victory", DisplayPosition.Victory, loaded: false);
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomModId));

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal("death-only", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Empty(harness.Random.Bounds);

        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        Assert.Equal("victory-b", harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);

        harness.Runtime.OnPositionHidden(DisplayPosition.Death);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal("death-only", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal("victory-b", harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
    }

    [Fact]
    public void Clearing_death_while_visible_only_affects_death_and_dynamic_loss_cleans_victory_without_automatic_reclaim()
    {
        RuntimeHarness harness = new();
        harness.Catalog
            .Add("death-a", DisplayPosition.Death)
            .Add("death-b", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory)
            .Add("victory-b", DisplayPosition.Victory);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomModId));
        harness.WithRandom(0, 0);
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        int randomDraws = harness.Random.Bounds.Count;
        int instructionsBeforeClear = harness.Display.Instructions.Count;

        Assert.True(harness.Runtime.ClearSeries(DisplayPosition.Death));
        Assert.Equal(instructionsBeforeClear + 1, harness.Display.Instructions.Count);
        BackgroundSeriesDisplayInstruction restoreDeath = harness.Display.Instructions.Last();
        Assert.Equal(DisplayPosition.Death, restoreDeath.Position);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, restoreDeath.Action);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Death).Active);
        Assert.Null(harness.Runtime.GetState(DisplayPosition.Death).EffectiveSeriesId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).Active);
        Assert.Equal("victory-a", harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.Equal("victory-a", harness.Display.Outstanding[DisplayPosition.Victory]);
        Assert.DoesNotContain(DisplayPosition.Death, harness.Display.Outstanding.Keys);
        Assert.Equal("", harness.Store.Saved.Positions["death"].EffectiveSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["victory"].EffectiveSeriesId);

        // Remove the whole live Victory pool while its mod layer is on screen. Tick must revoke
        // ownership immediately and emit ordinary restoration, retaining only the remembered id.
        harness.Catalog.SetUnlocked("victory-a", false).SetUnlocked("victory-b", false);
        harness.Runtime.Tick();
        BackgroundSeriesState lost = harness.Runtime.GetState(DisplayPosition.Victory);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, lost.EffectiveSeriesId);
        Assert.False(lost.Usable);
        Assert.False(lost.Active);
        Assert.Null(lost.DisplayedCandidateId);
        Assert.Empty(harness.Display.Outstanding);
        Assert.Equal(DisplayPosition.Victory, harness.Display.Instructions.Last().Position);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, harness.Display.Instructions.Last().Action);
        Assert.Equal(randomDraws, harness.Random.Bounds.Count);
        int instructionsAfterLoss = harness.Display.Instructions.Count;

        harness.Catalog.SetUnlocked("victory-a", true).SetUnlocked("victory-b", true);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).Usable);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Victory).Active);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        Assert.Equal(instructionsAfterLoss, harness.Display.Instructions.Count);
        Assert.Equal(randomDraws, harness.Random.Bounds.Count);

        // A hidden Death position also does not redraw until explicitly selected again.
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal(instructionsAfterLoss, harness.Display.Instructions.Count);

        harness.WithRandom(0);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).Active);
        Assert.Equal("victory-a", harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.Equal(new[] { 2 }, harness.Random.Bounds);
        Assert.Equal("victory-a", harness.Display.Outstanding[DisplayPosition.Victory]);
    }

    [Fact]
    public void Death_api_is_idempotent_persisted_and_display_failure_restores_ordinary_until_explicit_retry()
    {
        PartiallyMutatingDisplay display = new();
        RuntimeHarness harness = new(displayPort: display);
        harness.Catalog
            .Add("death-a", DisplayPosition.Death)
            .Add("death-b", DisplayPosition.Death)
            .Add("victory-a", DisplayPosition.Victory);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomModId));
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["death"].EffectiveSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["victory"].EffectiveSeriesId);
        int saves = harness.Store.SaveCount;
        int instructions = display.Instructions.Count;

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomModId));
        Assert.Equal(saves, harness.Store.SaveCount);
        Assert.Equal(instructions, display.Instructions.Count);

        display.RemoveLayersThenThrow = new InvalidOperationException("controlled death display failure");
        harness.WithRandom(0);
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        BackgroundSeriesState failed = harness.Runtime.GetState(DisplayPosition.Death);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, failed.EffectiveSeriesId);
        Assert.True(failed.Usable);
        Assert.False(failed.Active);
        Assert.Null(failed.DisplayedCandidateId);
        Assert.Empty(display.Outstanding);
        Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, display.Instructions[0].Action);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, display.Instructions[1].Action);
        Assert.Equal(DisplayPosition.Death, display.Instructions[1].Position);
        Assert.NotEmpty(harness.Diagnostics.Errors);
        int instructionsAfterFailure = display.Instructions.Count;

        // Reappearance alone cannot silently reclaim the failed managed lifetime.
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.Equal(instructionsAfterFailure, display.Instructions.Count);

        display.RemoveLayersThenThrow = null;
        harness.WithRandom(1);
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomModId));
        Assert.True(harness.Runtime.GetState(DisplayPosition.Death).Active);
        Assert.Equal("death-b", harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.Equal("death-b", display.Outstanding[DisplayPosition.Death]);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["death"].EffectiveSeriesId);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, harness.Store.Saved.Positions["victory"].EffectiveSeriesId);
        Assert.False(harness.Runtime.GetState(DisplayPosition.Victory).Active);
    }

    [Fact]
    public void Unavailable_configured_death_and_victory_leave_ordinary_in_charge_and_require_explicit_selection()
    {
        const string config = """
            {
              "fadeDuration": 0.5,
              "series": [],
              "selections": {
                "death": "fixture.missing-death",
                "victory": "fixture.missing-victory"
              }
            }
            """;
        RuntimeHarness harness = new(config);
        harness.WithRandom(0, 1);

        BackgroundSeriesState death = harness.Runtime.GetState(DisplayPosition.Death);
        BackgroundSeriesState victory = harness.Runtime.GetState(DisplayPosition.Victory);
        Assert.Equal("fixture.missing-death", death.EffectiveSeriesId);
        Assert.False(death.Usable);
        Assert.False(death.Active);
        Assert.Equal("fixture.missing-victory", victory.EffectiveSeriesId);
        Assert.False(victory.Usable);
        Assert.False(victory.Active);
        Assert.NotEmpty(harness.Diagnostics.Warnings);

        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.False(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        Assert.Empty(harness.Display.Instructions);
        Assert.Empty(harness.Random.Bounds);

        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Death, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.Victory, BuiltInBackgroundSeries.RandomVanillaId));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Death));
        Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.Victory));
        Assert.Equal(BackgroundCandidateIds.VanillaDeath, harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Death).DisplayedCandidateIsOriginal);
        Assert.Equal(BackgroundCandidateIds.VanillaVictory, harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateId);
        Assert.True(harness.Runtime.GetState(DisplayPosition.Victory).DisplayedCandidateIsOriginal);
        Assert.Empty(harness.Random.Bounds);
    }
}
