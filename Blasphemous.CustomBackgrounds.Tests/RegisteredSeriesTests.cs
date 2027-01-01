using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Series;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class RegisteredSeriesTests
{
    private const string OwnerId = "mod.owner";
    private const string RegisteredId = "fixture.registered-kytarra-pair";
    private const string RegisteredName = "Registered Kytarra Pair";

    [Fact]
    public void Registration_validates_definition_and_supplied_owner()
    {
        RecordingDiagnostics diagnostics = new();
        BackgroundSeriesRegistry registry = new(diagnostics);
        List<string> authored = new() { "vanilla.main-menu.0", "series_fixture_a" };
        BackgroundSeriesDefinition original = new(
            "reg.valid",
            RegisteredName,
            SeriesCandidateSource.Explicit,
            authored,
            ownerModId: OwnerId);

        Assert.True(registry.TryRegister(original, OwnerId));
        authored.Add("series_fixture_b");

        BackgroundSeriesDefinition stored = Assert.Single(registry.Snapshot());
        Assert.NotSame(original, stored);
        Assert.Equal("reg.valid", stored.Id);
        Assert.Equal(RegisteredName, stored.Name);
        Assert.Equal(SeriesCandidateSource.Explicit, stored.CandidateSource);
        Assert.Equal(new[] { "vanilla.main-menu.0", "series_fixture_a" }, stored.ExplicitCandidates);
        Assert.Equal(SeriesSelectionRule.Random, stored.SelectionRule);
        Assert.Equal(SeriesPresentationRule.OncePerDisplay, stored.PresentationRule);
        Assert.Null(stored.RotationIntervalSeconds);
        Assert.Equal(BackgroundSeriesOwnership.Registered, stored.Ownership);
        Assert.Equal(OwnerId, stored.OwnerModId);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)stored.ExplicitCandidates).Add("series_fixture_b"));
        Assert.Empty(diagnostics.Warnings);
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public void Registration_rejects_malformed_and_unsupported_definitions_without_retaining_them()
    {
        RecordingDiagnostics diagnostics = new();
        BackgroundSeriesRegistry registry = new(diagnostics);
        int rejected = 0;

        void Reject(BackgroundSeriesDefinition? definition, string owner = OwnerId)
        {
            Assert.False(registry.TryRegister(definition!, owner));
            rejected++;
            Assert.Equal(rejected, diagnostics.Warnings.Count);
            Assert.Empty(registry.Snapshot());
        }

        Reject(null);
        Reject(Valid(null!, "valid name"));
        Reject(Valid("", name: "valid name"));
        Reject(Valid(" ", "valid name"));
        Reject(Valid(" reg.leading-space"));
        Reject(Valid("reg.trailing-space "));
        Reject(Valid("reg.null-name", name: null!));
        Reject(Valid("reg.empty-name", name: ""));
        Reject(Valid("reg.blank-name", name: " "));
        Reject(Valid("reg.unknown-source", source: (SeriesCandidateSource)999));
        Reject(Valid("reg.unknown-selection", selection: (SeriesSelectionRule)999));
        Reject(Valid("reg.sequential", selection: SeriesSelectionRule.Sequential));
        Reject(Valid("reg.unknown-presentation", presentation: (SeriesPresentationRule)999));
        Reject(Valid("reg.timed", presentation: SeriesPresentationRule.TimedRotation));
        Reject(Valid("reg.interval", interval: 2.5));
        Reject(Valid("reg.builtin-owner", ownership: BackgroundSeriesOwnership.BuiltIn));
        Reject(Valid("reg.player-owner", ownership: BackgroundSeriesOwnership.Player));
        Reject(Valid("reg.other-owner", ownerModId: "other.mod"));
        Reject(Valid("reg.missing-owner"), " ");
        Assert.Empty(registry.Snapshot());
        Assert.Empty(diagnostics.Errors);
    }

    [Fact]
    public void Builtin_and_registered_collisions_keep_the_first_definition_and_player_config_cannot_replace_it()
    {
        RecordingDiagnostics registryDiagnostics = new();
        BackgroundSeriesRegistry registry = new(registryDiagnostics);
        foreach (BackgroundSeriesDefinition builtIn in BuiltInBackgroundSeries.All)
        {
            Assert.StartsWith("builtin.", builtIn.Id);
            Assert.False(registry.TryRegister(Valid(builtIn.Id, "Attempted builtin replacement"), OwnerId));
        }

        Assert.True(registry.TryRegister(Valid("reg.first", "Same Display Name", ownerModId: OwnerId), OwnerId));
        Assert.True(registry.TryRegister(Valid("reg.second", "Same Display Name"), "other.mod"));
        Assert.False(registry.TryRegister(Valid("reg.first", "Later Attempt", SeriesCandidateSource.ModOnly), "later.mod"));
        BackgroundSeriesDefinition[] registered = registry.Snapshot();
        Assert.Equal(new[] { "reg.first", "reg.second" }, registered.Select(definition => definition.Id));
        Assert.Equal(SeriesCandidateSource.All, registered[0].CandidateSource);
        Assert.Equal(OwnerId, registered[0].OwnerModId);
        Assert.Equal("other.mod", registered[1].OwnerModId);
        Assert.Equal(BuiltInBackgroundSeries.All.Count + 1, registryDiagnostics.Warnings.Count);

        const string config = "{\"series\":["
            + "{\"id\":\"reg.first\",\"name\":\"Player Attempt To Replace\",\"candidates\":\"VanillaOnly\"},"
            + "{\"id\":\"builtin.random-mod\",\"name\":\"Player Builtin Attempt\",\"candidates\":\"All\"},"
            + "{\"id\":\"reg.player\",\"name\":\"Player Independent\",\"candidates\":\"All\"}]}";
        MutableCatalog catalog = new MutableCatalog().Add("menu-mod", DisplayPosition.MainMenu);
        RuntimeHarness harness = new(config, registry.SealAndSnapshot(), catalog: catalog);

        Assert.True(harness.Runtime.GetDefinition("reg.first").Name == "Same Display Name");
        Assert.Equal(SeriesCandidateSource.All, harness.Runtime.GetDefinition("reg.first").CandidateSource);
        Assert.Equal(OwnerId, harness.Runtime.GetDefinition("reg.first").OwnerModId);
        Assert.Equal(BackgroundSeriesOwnership.Registered, harness.Runtime.GetDefinition("reg.first").Ownership);
        Assert.Equal(BuiltInBackgroundSeries.All.Single(definition => definition.Id == "builtin.random-mod").Name,
            harness.Runtime.GetDefinition("builtin.random-mod").Name);
        Assert.Equal(BackgroundSeriesOwnership.Player, harness.Runtime.GetDefinition("reg.player").Ownership);
        Assert.Null(harness.Runtime.GetDefinition("reg.player").OwnerModId);
        Assert.Contains(harness.Diagnostics.Warnings, warning => warning.Contains("reg.first"));
        Assert.Contains(harness.Diagnostics.Warnings, warning => warning.Contains("builtin.random-mod"));

        IList<BackgroundSeriesEntry> entries = harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu);
        Assert.Equal(
            new[]
            {
                "builtin.random-vanilla", "builtin.random-mod", "builtin.random-all",
                "reg.first", "reg.second", "reg.player"
            },
            entries.Select(entry => entry.Id));
        Assert.Equal(
            new[]
            {
                "Random Vanilla Backgrounds", "Random Mod Backgrounds", "Random Backgrounds",
                "Same Display Name", "Same Display Name", "Player Independent"
            },
            entries.Select(entry => entry.DisplayName));
        string savedJson = InMemoryStore.Json(harness.Store.Saved);
        Assert.DoesNotContain(OwnerId, savedJson);
        Assert.DoesNotContain("Same Display Name", savedJson);
    }

    [Fact]
    public void Registered_series_select_and_draw_each_supported_candidate_source()
    {
        MutableCatalog catalog = new MutableCatalog()
            .Add("series_fixture_a", DisplayPosition.MainMenu)
            .Add("locked-fixture", DisplayPosition.MainMenu, unlocked: false)
            .Add("wrong-role", DisplayPosition.Loading)
            .Add("unloaded-fixture", DisplayPosition.MainMenu, loaded: false)
            .Add("series_fixture_c", DisplayPosition.MainMenu);
        RecordingDiagnostics registryDiagnostics = new();
        BackgroundSeriesRegistry registry = new(registryDiagnostics);
        List<string> explicitCandidates = new()
        {
            "vanilla.main-menu.2", "locked-fixture", "wrong-role", "unknown", "series_fixture_a",
            "series_fixture_a", "vanilla.main-menu.0"
        };
        Assert.True(registry.TryRegister(Valid("reg.all", source: SeriesCandidateSource.All), OwnerId));
        Assert.True(registry.TryRegister(Valid("reg.vanilla", source: SeriesCandidateSource.VanillaOnly), OwnerId));
        Assert.True(registry.TryRegister(Valid("reg.mods", source: SeriesCandidateSource.ModOnly), OwnerId));
        Assert.True(registry.TryRegister(Valid("reg.explicit", source: SeriesCandidateSource.Explicit, @explicit: explicitCandidates), OwnerId));
        BackgroundSeriesDefinition[] registered = registry.SealAndSnapshot();
        Assert.Equal(4, registered.Length);
        Assert.Empty(registryDiagnostics.Warnings);

        Dictionary<string, string[]> expectedBySeries = new()
        {
            ["reg.all"] = new[]
            {
                "vanilla.main-menu.0", "vanilla.main-menu.1", "vanilla.main-menu.2", "vanilla.main-menu.3",
                "series_fixture_a", "series_fixture_c"
            },
            ["reg.vanilla"] = new[]
            {
                "vanilla.main-menu.0", "vanilla.main-menu.1", "vanilla.main-menu.2", "vanilla.main-menu.3"
            },
            ["reg.mods"] = new[] { "series_fixture_a", "series_fixture_c" },
            ["reg.explicit"] = new[] { "vanilla.main-menu.2", "series_fixture_a", "vanilla.main-menu.0" }
        };
        foreach (KeyValuePair<string, string[]> pair in expectedBySeries)
        {
            for (int draw = 0; draw < pair.Value.Length; draw++)
            {
                RuntimeHarness harness = new("{\"fadeDuration\":0.5}", registered, catalog: catalog);
                harness.WithRandom(draw);

                Assert.True(harness.Runtime.TrySetSeries(DisplayPosition.MainMenu, pair.Key));
                Assert.True(harness.Runtime.OnPositionShown(DisplayPosition.MainMenu));

                BackgroundSeriesState state = harness.Runtime.GetState(DisplayPosition.MainMenu);
                Assert.Equal(pair.Key, state.EffectiveSeriesId);
                Assert.True(state.Usable);
                Assert.True(state.Active);
                Assert.Equal(pair.Value[draw], state.DisplayedCandidateId);
                Assert.Equal(pair.Value.Length, Assert.Single(harness.Random.Bounds));
                BackgroundSeriesDisplayInstruction instruction = Assert.Single(harness.Display.Instructions);
                Assert.Equal(BackgroundSeriesDisplayAction.ShowDirect, instruction.Action);
                Assert.Equal(DisplayPosition.MainMenu, instruction.Position);
                Assert.Equal(pair.Value[draw], instruction.CandidateId);
                Assert.Equal(pair.Value[draw].StartsWith("vanilla.", StringComparison.Ordinal), instruction.IsOriginal);
                Assert.Equal(pair.Value[draw], harness.Display.Outstanding[DisplayPosition.MainMenu]);
                Assert.Equal(pair.Key, harness.Store.Saved.MainMenu.SeriesId);
                Assert.Equal(BackgroundSeriesSaveModes.Series, harness.Store.Saved.MainMenu.Mode);
                Assert.Empty(harness.Diagnostics.Errors);
                if (pair.Key == "reg.explicit")
                {
                    Assert.Collection(
                        harness.Diagnostics.Warnings,
                        warning =>
                        {
                            Assert.Contains("reg.explicit", warning);
                            Assert.Contains("'locked-fixture'", warning);
                            Assert.Contains("is locked or has no valid loaded asset", warning);
                        },
                        warning =>
                        {
                            Assert.Contains("reg.explicit", warning);
                            Assert.Contains("'wrong-role'", warning);
                            Assert.Contains("targets a different display position", warning);
                        },
                        warning =>
                        {
                            Assert.Contains("reg.explicit", warning);
                            Assert.Contains("'unknown'", warning);
                            Assert.Contains("is not eligible", warning);
                        },
                        warning =>
                        {
                            Assert.Contains("reg.explicit", warning);
                            Assert.Contains("repeats candidate 'series_fixture_a'", warning);
                        });
                }
                else
                {
                    Assert.Empty(harness.Diagnostics.Warnings);
                }
            }
        }
    }

    [Fact]
    public void Registered_selection_persists_only_identity_and_restores_fresh_progress_after_restart()
    {
        const string config = "{\"fadeDuration\":0.5,\"series\":[{\"id\":\"player.main\",\"name\":\"Player Main Choice\",\"candidates\":\"ModOnly\"}]}";
        MutableCatalog catalog = new MutableCatalog()
            .Add("series_fixture_a", DisplayPosition.MainMenu)
            .Add("series_fixture_b", DisplayPosition.MainMenu);
        RecordingDiagnostics registryDiagnostics = new();
        BackgroundSeriesRegistry registry = new(registryDiagnostics);
        Assert.True(registry.TryRegister(Valid(
            RegisteredId, RegisteredName, SeriesCandidateSource.Explicit,
            new[] { "series_fixture_a", "series_fixture_b" }), OwnerId));
        RuntimeHarness first = new(config, registry.SealAndSnapshot(), catalog: catalog);
        Assert.Empty(registryDiagnostics.Warnings);

        Assert.Equal(
            new[] { "builtin.random-vanilla", "builtin.random-mod", "builtin.random-all", RegisteredId, "player.main" },
            first.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu).Select(entry => entry.Id));
        Assert.Equal("Player Main Choice",
            first.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu).Single(entry => entry.Id == "player.main").DisplayName);
        BackgroundSeriesState initial = first.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(initial.EffectiveSeriesId);
        Assert.False(initial.Usable);
        Assert.False(initial.Active);
        Assert.Null(initial.DisplayedCandidateId);
        Assert.Empty(first.Display.Instructions);

        first.WithRandom(0, 0, 0);
        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.MainMenu, RegisteredId));
        BackgroundSeriesState armed = first.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(RegisteredId, armed.EffectiveSeriesId);
        Assert.True(armed.Usable);
        Assert.False(armed.Active);
        Assert.Null(armed.DisplayedCandidateId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, first.Store.Saved.MainMenu.Mode);
        Assert.Equal(RegisteredId, first.Store.Saved.MainMenu.SeriesId);
        string savedJson = InMemoryStore.Json(first.Store.Saved);
        Assert.DoesNotContain(RegisteredName, savedJson);
        Assert.DoesNotContain("series_fixture_a", savedJson);
        Assert.DoesNotContain("series_fixture_b", savedJson);
        Assert.DoesNotContain("Player Main Choice", savedJson);
        Assert.DoesNotContain("player.main", savedJson);
        int saveCount = first.Store.SaveCount;

        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("series_fixture_a", first.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(2, Assert.Single(first.Random.Bounds));
        Assert.Single(first.Display.Instructions);
        Assert.Equal(saveCount, first.Store.SaveCount);
        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.MainMenu, RegisteredId));
        Assert.Equal(saveCount, first.Store.SaveCount);
        Assert.Single(first.Random.Bounds);
        Assert.Single(first.Display.Instructions);

        first.Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        BackgroundSeriesState hidden = first.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(RegisteredId, hidden.EffectiveSeriesId);
        Assert.True(hidden.Usable);
        Assert.False(hidden.Active);
        Assert.Null(hidden.DisplayedCandidateId);
        Assert.Equal(RegisteredId, first.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesDisplayAction.RestoreOrdinary, first.Display.Instructions[1].Action);
        Assert.Empty(first.Display.Outstanding);

        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("series_fixture_b", first.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(new[] { 2, 1 }, first.Random.Bounds);
        Assert.Equal("series_fixture_b", first.Display.Instructions[2].CandidateId);
        Assert.False(first.Display.Instructions[2].IsOriginal);
        BackgroundSeriesSaveData persisted = first.Store.Saved;

        RuntimeHarness restarted = new(config, registry.Snapshot(), saved: persisted, catalog: catalog);
        BackgroundSeriesState remembered = restarted.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(RegisteredId, remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        Assert.Empty(restarted.Display.Instructions);
        Assert.Equal(RegisteredId, restarted.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, restarted.Store.Saved.MainMenu.Mode);

        restarted.WithRandom(0);
        Assert.True(restarted.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("series_fixture_a", restarted.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(2, Assert.Single(restarted.Random.Bounds));
        Assert.True(restarted.Runtime.SelectOrdinaryFromSelector(DisplayPosition.MainMenu));
        BackgroundSeriesState ordinary = restarted.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Null(ordinary.EffectiveSeriesId);
        Assert.False(ordinary.Usable);
        Assert.False(ordinary.Active);
        Assert.Null(ordinary.DisplayedCandidateId);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, restarted.Store.Saved.MainMenu.Mode);
        Assert.Equal("", restarted.Store.Saved.MainMenu.SeriesId);
        Assert.Empty(restarted.Display.Outstanding);
    }

    [Fact]
    public void Missing_registered_series_keeps_identity_but_falls_back_without_substitution()
    {
        const string config = "{\"series\":[{\"id\":\"player.independent\",\"name\":\"Independent Player Choice\",\"candidates\":\"All\"}]}";
        MutableCatalog catalog = new MutableCatalog()
            .Add("series_fixture_a", DisplayPosition.MainMenu)
            .Add("series_fixture_b", DisplayPosition.MainMenu);
        RecordingDiagnostics presentDiagnostics = new();
        BackgroundSeriesRegistry presentRegistry = new(presentDiagnostics);
        Assert.True(presentRegistry.TryRegister(Valid(
            RegisteredId, RegisteredName, SeriesCandidateSource.Explicit,
            new[] { "series_fixture_a", "series_fixture_b" }), OwnerId));
        RuntimeHarness first = new(config, presentRegistry.SealAndSnapshot(), catalog: catalog);
        first.WithRandom(1, 1);
        Assert.True(first.Runtime.TrySetSeries(DisplayPosition.MainMenu, RegisteredId));
        Assert.True(first.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("series_fixture_b", first.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        BackgroundSeriesSaveData persisted = first.Store.Saved;

        RecordingDiagnostics absentDiagnostics = new();
        BackgroundSeriesRegistry absentRegistry = new(absentDiagnostics);
        Assert.True(absentRegistry.TryRegister(Valid("reg.other", "Other Supplied Choice"), OwnerId));
        RuntimeHarness absent = new(config, absentRegistry.SealAndSnapshot(), saved: persisted, catalog: catalog);
        Assert.Null(absent.Runtime.GetDefinition(RegisteredId));
        BackgroundSeriesState state = absent.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(RegisteredId, state.EffectiveSeriesId);
        Assert.False(state.Usable);
        Assert.False(state.Active);
        Assert.Null(state.DisplayedCandidateId);
        Assert.Equal(RegisteredId, absent.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, absent.Store.Saved.MainMenu.Mode);
        Assert.Contains(absent.Diagnostics.Warnings, warning => warning.Contains(RegisteredId));
        Assert.Empty(absent.Display.Instructions);
        Assert.Empty(absent.Display.Outstanding);
        Assert.Equal(
            new[] { "builtin.random-vanilla", "builtin.random-mod", "builtin.random-all", "reg.other", "player.independent" },
            absent.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu).Select(entry => entry.Id));

        Assert.False(absent.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Empty(absent.Display.Instructions);
        Assert.Empty(absent.Display.Outstanding);
        Assert.Empty(absent.Random.Bounds);
        Assert.Equal(RegisteredId, absent.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(absent.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.False(absent.Runtime.TrySetSeries(DisplayPosition.MainMenu, RegisteredId));
        Assert.Equal(RegisteredId, absent.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(absent.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Empty(absent.Display.Instructions);
        Assert.Empty(absent.Display.Outstanding);

        RuntimeHarness suppliedAgain = new(config, presentRegistry.Snapshot(), saved: persisted, catalog: catalog);
        BackgroundSeriesState remembered = suppliedAgain.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(RegisteredId, remembered.EffectiveSeriesId);
        Assert.True(remembered.Usable);
        Assert.False(remembered.Active);
        Assert.Null(remembered.DisplayedCandidateId);
        suppliedAgain.WithRandom(0);
        Assert.True(suppliedAgain.Runtime.OnPositionShown(DisplayPosition.MainMenu));
        Assert.Equal("series_fixture_a", suppliedAgain.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Equal(2, Assert.Single(suppliedAgain.Random.Bounds));
    }

    [Fact]
    public void Public_registration_adapter_requires_an_owner_and_passes_bound_definitions_to_the_supplied_registry()
    {
        RecordingDiagnostics diagnostics = new();
        BackgroundSeriesRegistry registry = new(diagnostics);
        List<string> errors = new();
        Action<string> reportMissingOwner = message => errors.Add(message);

        BackgroundSeriesDefinition candidate = Valid("reg.adapter", ownerModId: OwnerId);
        Assert.False(BackgroundRegister.RegisterBackgroundSeriesCore(registry, null!, candidate, reportMissingOwner));
        Assert.False(BackgroundRegister.RegisterBackgroundSeriesCore(registry, "", candidate, reportMissingOwner));
        Assert.False(BackgroundRegister.RegisterBackgroundSeriesCore(registry, " ", candidate, reportMissingOwner));
        Assert.Equal(
            new[]
            {
                "no registering mod was supplied",
                "no registering mod was supplied",
                "no registering mod was supplied"
            },
            errors);
        Assert.Empty(registry.Snapshot());
        Assert.Empty(diagnostics.Warnings);

        Assert.True(BackgroundRegister.RegisterBackgroundSeriesCore(registry, OwnerId, candidate, reportMissingOwner));
        Assert.True(BackgroundRegister.RegisterBackgroundSeriesCore(
            registry, "other.mod", Valid("reg.adapter.other"), reportMissingOwner));
        Assert.False(BackgroundRegister.RegisterBackgroundSeriesCore(
            registry, "different.mod", candidate, reportMissingOwner));
        Assert.Equal(3, errors.Count);
        BackgroundSeriesDefinition[] accepted = registry.SealAndSnapshot();
        Assert.Equal(new[] { "reg.adapter", "reg.adapter.other" }, accepted.Select(definition => definition.Id));
        Assert.Equal(new[] { OwnerId, "other.mod" }, accepted.Select(definition => definition.OwnerModId));
        Assert.Contains("names a different registering mod", Assert.Single(diagnostics.Warnings));

        Assert.False(BackgroundRegister.RegisterBackgroundSeriesCore(
            registry, "late.mod", Valid("reg.late"), reportMissingOwner));
        Assert.Equal(new[] { "reg.adapter", "reg.adapter.other" }, registry.Snapshot().Select(definition => definition.Id));
        Assert.Equal(2, diagnostics.Warnings.Count);
        Assert.Contains("registration phase closed", diagnostics.Warnings[1]);
        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void Snapshot_is_closed_after_runtime_assembly_and_contains_no_late_registrations()
    {
        RecordingDiagnostics diagnostics = new();
        BackgroundSeriesRegistry registry = new(diagnostics);
        Assert.True(registry.TryRegister(Valid("reg.before-seal", "Before Seal"), OwnerId));

        BackgroundSeriesDefinition[] firstSnapshot = registry.SealAndSnapshot();
        BackgroundSeriesDefinition[] secondSnapshot = registry.SealAndSnapshot();
        Assert.Single(firstSnapshot);
        Assert.Single(secondSnapshot);
        Assert.NotSame(firstSnapshot, secondSnapshot);
        Assert.Equal("reg.before-seal", firstSnapshot[0].Id);
        Assert.False(registry.TryRegister(Valid("reg.after-seal", "After Seal"), "late.mod"));
        Assert.Single(registry.Snapshot());
        Assert.Equal("reg.before-seal", registry.Snapshot()[0].Id);
        string warning = Assert.Single(diagnostics.Warnings);
        Assert.Contains("reg.after-seal", warning);
        Assert.Empty(diagnostics.Errors);

        RuntimeHarness harness = new("{}", firstSnapshot);
        Assert.Null(harness.Runtime.GetDefinition("reg.after-seal"));
        Assert.Equal("Before Seal", harness.Runtime.GetDefinition("reg.before-seal").Name);
        Assert.DoesNotContain(harness.Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu), entry => entry.Id == "reg.after-seal");
    }

    private static BackgroundSeriesDefinition Valid(
        string id,
        string name = "Registered Series",
        SeriesCandidateSource source = SeriesCandidateSource.All,
        IEnumerable<string>? @explicit = null,
        SeriesSelectionRule selection = SeriesSelectionRule.Random,
        SeriesPresentationRule presentation = SeriesPresentationRule.OncePerDisplay,
        double? interval = null,
        BackgroundSeriesOwnership ownership = BackgroundSeriesOwnership.Registered,
        string? ownerModId = null)
    {
        return new BackgroundSeriesDefinition(
            id,
            name,
            source,
            @explicit ?? Array.Empty<string>(),
            selection,
            presentation,
            interval,
            ownership,
            ownerModId);
    }
}
