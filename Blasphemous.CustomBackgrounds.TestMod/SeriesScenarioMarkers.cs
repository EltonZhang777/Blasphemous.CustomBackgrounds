using Blasphemous.ModdingAPI;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Declares the manual scenario's expected observations. These static instructions are not
/// results: only the separate SERIES_OBSERVED lines report what the running product returned.
/// </summary>
internal static class SeriesScenarioMarkers
{
    internal static void EmitExpected()
    {
        ModLog.Info("[SERIES_SCENARIO] setup operator-applied-player-config=true readonly-observer=true fixture-backgrounds=series_fixture_a,series_fixture_b code-registered-series=fixture.registered-kytarra-pair");
        ModLog.Info("[SERIES_SCENARIO] expect-available order=builtin.random-vanilla:Random Vanilla Backgrounds,before builtin.random-mod:Random Mod Backgrounds,before builtin.random-all:Random Backgrounds,before registered definitions in registration order,before player-defined series; omit any series whose live eligible pool is empty");
        ModLog.Info("[SERIES_SCENARIO] expect-registered fixture.registered-kytarra-pair:Test Registered Fixture Pair owner=Blasphemous.CustomBackgrounds.TestMod candidates=series_fixture_a|series_fixture_b managed=True read-only=True absent-from-player-config; appears after built-ins and before any configured player fixture");
        ModLog.Info("[SERIES_SCENARIO] expect-builtin-candidates random-vanilla=vanilla.main-menu.0..3; random-mod=eligible-unlocked-loaded-main-menu-mod-ids including fixture ids when prepared; random-all=originals followed by eligible registered mod ids");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-A fixture.player-vanilla-pair:Test Player Vanilla Pair managed=True candidates=vanilla.main-menu.0|vanilla.main-menu.1; with both eligible, first appearance draws one and next appearance draws the other");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-B fixture.player-mod-pair:Test Player Mod Pair managed=True candidates=series_fixture_a|series_fixture_b; with both eligible, first appearance draws one and next appearance draws the other, directly presenting that fixture background");
        ModLog.Info("[SERIES_SCENARIO] expect-selection series-label=series-display-name while displayed-candidate-stays-fixed-until-hidden; ordinary-choice ends-managed-selection; normal-relaunch restores remembered-id-with-fresh-runtime-progress");
    }
}
