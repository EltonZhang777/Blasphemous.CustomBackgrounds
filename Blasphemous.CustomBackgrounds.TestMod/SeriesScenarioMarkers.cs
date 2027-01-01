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
        ModLog.Info("[SERIES_SCENARIO] setup operator-applied-player-config=true readonly-observer=true api-controls=LeftControl+Alpha1..0 fixture-backgrounds=main:series_fixture_a,series_fixture_b loading:series_loading_fixture_a,series_loading_fixture_b code-registered-series=fixture.registered-kytarra-pair,fixture.registered-loading-pair");
        ModLog.Info("[SERIES_SCENARIO] expect-available order=builtin.random-vanilla:Random Vanilla Backgrounds,before builtin.random-mod:Random Mod Backgrounds,before builtin.random-all:Random Backgrounds,before registered definitions in registration order,before player-defined series; omit any series whose live eligible pool is empty");
        ModLog.Info("[SERIES_SCENARIO] expect-registered fixture.registered-kytarra-pair:Test Registered Fixture Pair owner=Blasphemous.CustomBackgrounds.TestMod candidates=series_fixture_a|series_fixture_b managed=True read-only=True absent-from-player-config; appears after built-ins and before any configured player fixture");
        ModLog.Info("[SERIES_SCENARIO] expect-builtin-candidates random-vanilla=vanilla.main-menu.0..3; random-mod=eligible-unlocked-loaded-main-menu-mod-ids including fixture ids when prepared; random-all=originals followed by eligible registered mod ids");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-A fixture.player-vanilla-pair:Test Player Vanilla Pair managed=True candidates=vanilla.main-menu.0|vanilla.main-menu.1; with both eligible, first appearance draws one and next appearance draws the other");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-B fixture.player-mod-pair:Test Player Mod Pair managed=True candidates=series_fixture_a|series_fixture_b; with both eligible, first appearance draws one and next appearance draws the other, directly presenting that fixture background");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-C fixture.player-loading-pair:Test Player Loading Pair managed=True candidates=series_loading_fixture_a|series_loading_fixture_b; configured selections.loading selects it and its first appearance directly presents one of those loading fixtures");
        ModLog.Info("[SERIES_SCENARIO] expect-profile-D no-player-series definitions with selections.loading naming fixture.player-loading-pair; a saved effective fixture.player-loading-pair is unavailable, retains effective=<id> usable=False active=False displayed=<none> original=False, and ordinary native loading remains visible");
        ModLog.Info("[SERIES_SCENARIO] expect-loading-sources singleton-original=vanilla.loading selectable-by-random-vanilla-and-random-all original=True when directly displayed; random-mod and Explicit exclude originals and directly display an eligible loading mod id original=False");
        ModLog.Info("[SERIES_SCENARIO] expect-api-main Ctrl+1 registered-direct/visible Test Registered Fixture Pair original=False; Ctrl+2 native-original-direct original=True; Ctrl+3 clear=ordinary-visible-immediately; API and manual selection share one effective persisted displayed choice");
        ModLog.Info("[SERIES_SCENARIO] expect-api-loading Ctrl+4 player-pair-mod; Ctrl+5 registered-pair-mod; Ctrl+6 native-original; Ctrl+7 random-mod-candidate; Ctrl+8 clear=ordinary-and-native-restored-immediately when visible; Ctrl+9 invalid=accepted=False state-and-display-unchanged; Ctrl+0 read-only-query-both-positions");
        ModLog.Info("[SERIES_SCENARIO] expect-persistence authored-player-config-never-rewritten-by-API; unchanged-config-on-relaunch-does-not-override-newer-API-set-or-clear; changed-or-removed-config-replaces-choice; saved-selection-restores-after-process-restart-with-fresh-progress");
        ModLog.Info("[SERIES_SCENARIO] expect-selection series-label=series-display-name while displayed-candidate-stays-fixed-until-hidden; ordinary-choice ends-managed-selection; normal-relaunch restores remembered-id-with-fresh-runtime-progress");
    }
}
