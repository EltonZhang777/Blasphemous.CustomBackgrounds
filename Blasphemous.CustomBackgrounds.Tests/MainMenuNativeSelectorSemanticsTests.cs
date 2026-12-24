using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

/// <summary>
/// Deterministic integration semantics for the production ordinary navigation coordinator and
/// the real series runtime. This is a model of the relevant native NewMainMenu behaviour, not a
/// Unity player: native parsing clamps appsettings to 0..3; Back reloads appsettings and paints
/// that original; Accept writes the current native bgIndex; a native move is relative to the
/// native field. The managed side invokes the same extracted BCL navigation, selection guard and
/// runtime that production uses. No Harmony patch or MonoBehaviour is instantiated here.
/// </summary>
internal sealed class NativeSemanticMainMenu : IBackgroundSeriesDisplay
{
    private readonly string[] _unlockedOrdinaryMods;
    private readonly HashSet<string> _modsDisablingCounterpart;
    private bool _visible;
    private bool _ordinaryOnlyAfterBack;
    private int _ordinaryRestoreSuppressionDepth;
    private int _nativeBgIndex;
    private int _ownerCursor;

    internal NativeSemanticMainMenu(
        int savedNativeOriginal,
        string[] unlockedOrdinaryMods,
        string rememberedOrdinaryMod = "",
        string[]? disablingCounterpartMods = null,
        int[]? randomResults = null)
    {
        if (savedNativeOriginal < 0 || savedNativeOriginal >= 4)
        {
            throw new ArgumentOutOfRangeException(nameof(savedNativeOriginal));
        }

        _unlockedOrdinaryMods = unlockedOrdinaryMods?.ToArray() ?? throw new ArgumentNullException(nameof(unlockedOrdinaryMods));
        if (_unlockedOrdinaryMods.Any(string.IsNullOrEmpty)
            || _unlockedOrdinaryMods.Distinct(StringComparer.Ordinal).Count() != _unlockedOrdinaryMods.Length)
        {
            throw new ArgumentException("Use unique non-empty names for the model's unlocked ordinary mods.", nameof(unlockedOrdinaryMods));
        }
        _modsDisablingCounterpart = new HashSet<string>(disablingCounterpartMods ?? Array.Empty<string>(), StringComparer.Ordinal);
        if (_modsDisablingCounterpart.Any(name => !_unlockedOrdinaryMods.Contains(name, StringComparer.Ordinal)))
        {
            throw new ArgumentException("Disabling counterpart mods must be unlocked ordinary mods.", nameof(disablingCounterpartMods));
        }

        Guard = new NativeBackgroundIndexGuard();
        Selection = new MainMenuOrdinarySelectionState(Guard);
        Navigator = new MainMenuOrdinaryNavigator(Selection);
        BackRecovery = new MainMenuBackRecovery(Selection);
        Diagnostics = new RecordingDiagnostics();
        Store = new InMemoryStore();
        Clock = new FixedClock();
        Catalog = new MutableCatalog();
        foreach (string modName in _unlockedOrdinaryMods)
        {
            Catalog.Add(modName, DisplayPosition.MainMenu);
        }

        Random = new ControlledRandom();
        Random.Configure(randomResults ?? Array.Empty<int>());
        Runtime = new BackgroundSeriesRuntime(
            Array.Empty<BackgroundSeriesDefinition>(),
            "{}",
            Clock,
            Random,
            this,
            Catalog,
            Diagnostics,
            Store);
        StartupStoreSaveCount = Store.SaveCount;

        AppSavedNativeOriginal = savedNativeOriginal;
        _nativeBgIndex = savedNativeOriginal;
        _ownerCursor = 0;
        GlobalSavedOrdinaryMod = rememberedOrdinaryMod ?? "";
        _ownerCursor = Selection.CalibrateFromNative(
            _nativeBgIndex,
            _unlockedOrdinaryMods,
            GlobalSavedOrdinaryMod);
        InitialOrdinaryBaseline = Guard.OrdinaryIndex;
        DisplayedCandidateId = OriginalCandidateId(_nativeBgIndex);
        Label = OriginalLabel(_nativeBgIndex);

        // Model OnMenuAwake after calibration: the native menu is active, so the controller
        // shows the remembered series or presents the calibrated ordinary choice.
        _visible = true;
        if (!Runtime.OnPositionShown(DisplayPosition.MainMenu))
        {
            ApplyOrdinaryPresentation();
        }
        else
        {
            SyncCursorFromRuntime();
            ApplySeriesLabelFromRuntime();
        }
    }

    internal NativeBackgroundIndexGuard Guard { get; }

    internal MainMenuOrdinarySelectionState Selection { get; }

    internal MainMenuOrdinaryNavigator Navigator { get; }

    internal MainMenuBackRecovery BackRecovery { get; }

    internal RecordingDiagnostics Diagnostics { get; }

    internal InMemoryStore Store { get; }

    internal FixedClock Clock { get; }

    internal MutableCatalog Catalog { get; }

    internal ControlledRandom Random { get; }

    internal BackgroundSeriesRuntime Runtime { get; }

    internal int StartupStoreSaveCount { get; }

    internal int InitialOrdinaryBaseline { get; }

    internal int OwnerCursor => _ownerCursor;

    internal int NativeBgIndex => _nativeBgIndex;

    internal int OrdinaryBaseline => Guard.OrdinaryIndex;

    /// <summary>The original index in the real game's appsettings file.</summary>
    internal int AppSavedNativeOriginal { get; private set; }

    /// <summary>The legacy currentModMainMenuBg value in global save data.</summary>
    internal string GlobalSavedOrdinaryMod { get; private set; }

    internal int LegacyPreferenceSaveCount { get; private set; }

    internal int LegacyPreferenceSaveAttempts { get; private set; }

    /// <summary>Test-only simulation of a persisted legacy value differing from the highlighted one.</summary>
    internal bool ForceNextLegacyPreferenceWrite { get; set; }

    internal string DisplayedCandidateId { get; private set; }

    internal string? ActiveModName { get; private set; }

    internal string Label { get; private set; }

    internal bool ShowsManagedSeries { get; private set; }

    internal bool VanillaCounterpartActive { get; private set; } = true;

    internal bool? FailNextVanillaCounterpartUpdate { get; set; }

    internal string? FailNextOrdinaryModActivation { get; set; }

    internal int OrdinaryPresentationCount { get; private set; }

    internal int? FailNextLegacyPreferenceSave { get; set; }

    internal List<string> MoveSounds { get; } = new();

    internal List<int> NativeRenders { get; } = new();

    internal List<BackgroundSeriesDisplayInstruction> SeriesShowInstructions { get; } = new();

    internal Exception? FailNextSeriesShow { get; set; }

    internal IList<BackgroundSeriesEntry> AvailableSeriesEntries =>
        Runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu);

    internal static string OriginalCandidateId(int index)
    {
        return BackgroundCandidateIds.GetOriginals(DisplayPosition.MainMenu)[index];
    }

    internal static string OriginalLabel(int index)
    {
        return "Original label " + index;
    }

    internal static string ModLabel(string name)
    {
        return "Colored mod label " + name;
    }

    internal int OrdinaryEntryCount => 4 + _unlockedOrdinaryMods.Length;

    internal bool MoveRight()
    {
        return Move(true);
    }

    internal bool MoveLeft()
    {
        return Move(false);
    }

    internal bool Move(bool movingRight)
    {
        MainMenuSelectorMove move = MainMenuSelectorNavigation.Resolve(
            _ownerCursor,
            movingRight,
            OrdinaryEntryCount,
            _ordinaryOnlyAfterBack ? 0 : AvailableSeriesEntries.Count);
        if (move.IsSeries)
        {
            return MoveToSeries(move);
        }

        bool applied = Navigator.ApplyOrdinaryMove(
            move,
            _unlockedOrdinaryMods,
            PrepareOrdinaryMovePreference,
            () => MoveSounds.Add("move"),
            _ =>
            {
                ApplyOrdinaryPresentation();
                return Selection.OrdinaryModName;
            },
            Diagnostics.Error);
        if (applied)
        {
            _ordinaryOnlyAfterBack = false;
        }

        return applied;
    }

    private bool MoveToSeries(MainMenuSelectorMove move)
    {
        BackgroundSeriesEntry target = AvailableSeriesEntries[move.EntryIndex];
        if (move.PreviousCursor >= 0 && move.PreviousCursor < OrdinaryEntryCount)
        {
            // Mirror the adapter's non-authoritative hand-off before entering a managed series.
            string remembered = Selection.DescribeRememberedOrdinaryBeforeSeries(
                move.PreviousCursor,
                _unlockedOrdinaryMods);
            if (!TryPersistLegacyPreference(remembered))
            {
                return false;
            }

            Selection.RememberOrdinaryBeforeSeries(move.PreviousCursor, _unlockedOrdinaryMods);
        }

        bool selected = SelectSeriesFromSelector(target.Id);
        if (selected)
        {
            MoveSounds.Add("move");
        }

        return selected;
    }

    private bool SelectSeriesFromSelector(string seriesId)
    {
        if (!Runtime.TrySetSeries(DisplayPosition.MainMenu, seriesId))
        {
            if (_visible)
            {
                BackgroundSeriesState restored = Runtime.GetState(DisplayPosition.MainMenu);
                if (restored.Active && restored.EffectiveSeriesId != null)
                {
                    SyncCursorFromRuntime();
                    ApplySeriesLabelFromRuntime();
                }
                else
                {
                    ApplyOrdinaryPresentation();
                }
            }

            return false;
        }

        BackgroundSeriesState state = Runtime.GetState(DisplayPosition.MainMenu);
        if (!_visible || !state.Active)
        {
            if (_visible)
            {
                ApplyOrdinaryPresentation();
            }

            return false;
        }

        SyncCursorFromRuntime();
        ApplySeriesLabelFromRuntime();
        return true;
    }

    private void EndSeriesForOrdinary()
    {
        _ordinaryRestoreSuppressionDepth++;
        try
        {
            Runtime.SelectOrdinaryFromSelector(DisplayPosition.MainMenu);
        }
        finally
        {
            _ordinaryRestoreSuppressionDepth--;
        }
    }

    private void PersistOrdinaryPreference(string modName)
    {
        GlobalSavedOrdinaryMod = modName;
        LegacyPreferenceSaveCount++;
    }

    private bool TryPersistLegacyPreference(string modName)
    {
        if (!ForceNextLegacyPreferenceWrite
            && string.Equals(GlobalSavedOrdinaryMod, modName, StringComparison.Ordinal))
        {
            return true;
        }

        ForceNextLegacyPreferenceWrite = false;
        if (FailNextLegacyPreferenceSave.HasValue)
        {
            LegacyPreferenceSaveAttempts++;
            int remaining = FailNextLegacyPreferenceSave.Value - 1;
            FailNextLegacyPreferenceSave = remaining > 0 ? remaining : null;
            Diagnostics.Error("model legacy preference save failure");
            return false;
        }

        LegacyPreferenceSaveAttempts++;
        PersistOrdinaryPreference(modName);
        return true;
    }

    /// <summary>
    /// Mirrors the adapter's staged single-save transition: ending a remembered display batches its
    /// ClearsSeries persistence with the legacy ordinary field; without a series it is one legacy
    /// write. Failure restores the staged preference and leaves runtime ownership untouched.
    /// </summary>
    private bool PrepareOrdinaryMovePreference(string modName)
    {
        bool endsRememberedSeries = Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId != null;
        if (!endsRememberedSeries)
        {
            return TryPersistLegacyPreference(modName);
        }

        string previous = GlobalSavedOrdinaryMod;
        GlobalSavedOrdinaryMod = modName;
        LegacyPreferenceSaveAttempts++;
        _ordinaryRestoreSuppressionDepth++;
        bool cleared;
        try
        {
            cleared = Runtime.ClearSeries(DisplayPosition.MainMenu);
        }
        finally
        {
            _ordinaryRestoreSuppressionDepth--;
        }

        if (!cleared)
        {
            GlobalSavedOrdinaryMod = previous;
            return false;
        }

        // ClearSeries persisted the shared global once, including the staged legacy field.
        LegacyPreferenceSaveCount++;
        return true;
    }

    private void ApplyOrdinaryPresentation()
    {
        OrdinaryPresentationCount++;
        ActiveModName = null;
        ShowsManagedSeries = false;
        SetVanillaCounterpart(true);
        string modName = Selection.OrdinaryModName;
        int modIndex = Array.FindIndex(
            _unlockedOrdinaryMods,
            candidate => string.Equals(candidate, modName, StringComparison.Ordinal));
        if (modIndex < 0)
        {
            ApplyOriginalOrdinaryPresentation();
            return;
        }

        _ownerCursor = 4 + modIndex;
        if (_modsDisablingCounterpart.Contains(modName))
        {
            SetVanillaCounterpart(false);
        }

        if (string.Equals(FailNextOrdinaryModActivation, modName, StringComparison.Ordinal))
        {
            FailNextOrdinaryModActivation = null;
            Diagnostics.Error("Background series ordinary restore could not activate the saved mod background: model activation failure");
            SetVanillaCounterpart(true);
            ApplyOriginalOrdinaryPresentation();
            return;
        }

        ActiveModName = _unlockedOrdinaryMods[modIndex];
        DisplayedCandidateId = ActiveModName;
        Guard.EnsureOrdinary(index => _nativeBgIndex = index);
        // RefreshNativeOrdinaryBackingBestEffort paints the baseline beneath an ordinary mod.
        NativeRenders.Add(_nativeBgIndex);
        Label = ModLabel(ActiveModName);
    }

    private void ApplyOriginalOrdinaryPresentation()
    {
        Selection.ForgetOrdinaryMod();
        ShowsManagedSeries = false;
        SetVanillaCounterpart(true);
        int originalIndex = Guard.OrdinaryIndex;
        Guard.EnsureOrdinary(index => _nativeBgIndex = index);
        _ownerCursor = originalIndex;
        ActiveModName = null;
        DisplayedCandidateId = OriginalCandidateId(originalIndex);
        NativeRenders.Add(_nativeBgIndex);
        Label = OriginalLabel(originalIndex);
    }

    private void SetVanillaCounterpart(bool active)
    {
        if (FailNextVanillaCounterpartUpdate.HasValue)
        {
            bool fail = FailNextVanillaCounterpartUpdate.Value;
            FailNextVanillaCounterpartUpdate = null;
            if (fail)
            {
                return;
            }
        }

        VanillaCounterpartActive = active;
    }

    /// <summary>Accepts by writing the native field, exactly as native WriteFileAppSettings does.</summary>
    internal void Accept()
    {
        AppSavedNativeOriginal = _nativeBgIndex;
    }

    /// <summary>
    /// Models the native Back handler followed by its Harmony postfix. Native code ONLY reloads
    /// appsettings into its field, repaints its underlying sprite and exits choosing. It does not
    /// deactivate ordinary mods or update the label. The production recovery path is solely
    /// responsible for the final visible layer, label, remembered choice and owner cursor.
    /// </summary>
    internal bool Back()
    {
        if (!_visible)
        {
            return false;
        }

        _nativeBgIndex = AppSavedNativeOriginal;
        NativeRenders.Add(_nativeBgIndex);

        try
        {
            MainMenuBackResult result = BackRecovery.Complete(
                _nativeBgIndex,
                _unlockedOrdinaryMods,
                () => Runtime.ReapplyCurrentPresentationDetailed(DisplayPosition.MainMenu),
                () => Diagnostics.Error($"Native BACK left invalid ordinary background index '{_nativeBgIndex}'; the remembered ordinary original remains unchanged."),
                () =>
                {
                    BackgroundSeriesState state = Runtime.GetState(DisplayPosition.MainMenu);
                    if (state.Active && state.EffectiveSeriesId != null)
                    {
                        SyncCursorFromRuntime();
                        ApplySeriesLabelFromRuntime();
                    }
                },
                originalIndex => _ownerCursor = originalIndex,
                ApplyOrdinaryPresentation);
            _ordinaryOnlyAfterBack = result != MainMenuBackResult.ManagedSeriesReplayed;
            return result == MainMenuBackResult.ManagedSeriesReplayed;
        }
        catch (Exception exception)
        {
            Diagnostics.Error($"Background series could not repair presentation after native BACK: {exception.Message}");
            return false;
        }
    }

    /// <summary>Reopening native background choosing restores the full ordinary-plus-series ring.</summary>
    internal void OpenChooseBackground()
    {
        _ordinaryOnlyAfterBack = false;
    }

    internal void Hide()
    {
        if (!_visible)
        {
            return;
        }

        _visible = false;
        _ordinaryRestoreSuppressionDepth++;
        try
        {
            Runtime.OnPositionHidden(DisplayPosition.MainMenu);
        }
        finally
        {
            _ordinaryRestoreSuppressionDepth--;
        }
    }

    internal void Show()
    {
        if (_visible)
        {
            return;
        }

        _visible = true;
        if (!Runtime.OnPositionShown(DisplayPosition.MainMenu))
        {
            ApplyOrdinaryPresentation();
            return;
        }

        SyncCursorFromRuntime();
        ApplySeriesLabelFromRuntime();
    }

    internal void Tick()
    {
        Runtime.Tick();
        if (!_visible)
        {
            return;
        }

        BackgroundSeriesState state = Runtime.GetState(DisplayPosition.MainMenu);
        if (state.Active && state.EffectiveSeriesId != null)
        {
            SyncCursorFromRuntime();
            ApplySeriesLabelFromRuntime();
        }
        else if (_ownerCursor >= OrdinaryEntryCount)
        {
            ApplyOrdinaryPresentation();
        }
    }

    public void Apply(BackgroundSeriesDisplayInstruction instruction)
    {
        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            if (_ordinaryRestoreSuppressionDepth == 0 && _visible)
            {
                ApplyOrdinaryPresentation();
            }

            return;
        }

        if (instruction.Action != BackgroundSeriesDisplayAction.ShowDirect
            || !_visible
            || _ordinaryRestoreSuppressionDepth > 0)
        {
            throw new InvalidOperationException("The semantic model only accepts direct series presentation while visible.");
        }

        if (FailNextSeriesShow != null)
        {
            Exception failure = FailNextSeriesShow;
            FailNextSeriesShow = null;
            throw failure;
        }

        SeriesShowInstructions.Add(instruction);
        if (instruction.IsOriginal)
        {
            ShowSeriesOriginal(instruction);
        }
        else
        {
            ShowSeriesMod(instruction);
        }
    }

    private void ShowSeriesOriginal(BackgroundSeriesDisplayInstruction instruction)
    {
        int originalIndex = Array.IndexOf(
            BackgroundCandidateIds.GetOriginals(DisplayPosition.MainMenu),
            instruction.CandidateId);
        if (originalIndex < 0)
        {
            throw new InvalidOperationException("Unknown original candidate in the semantic model.");
        }

        SyncCursorFromRuntime();
        ActiveModName = null;
        Guard.DrawOriginalCandidate(
            originalIndex,
            index => _nativeBgIndex = index,
            () => NativeRenders.Add(_nativeBgIndex));
        DisplayedCandidateId = instruction.CandidateId;
        ShowsManagedSeries = true;
        Label = SeriesDisplayName(Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
    }

    private void ShowSeriesMod(BackgroundSeriesDisplayInstruction instruction)
    {
        if (!_unlockedOrdinaryMods.Contains(instruction.CandidateId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Unknown mod candidate in the semantic model.");
        }

        SyncCursorFromRuntime();
        ActiveModName = null;
        Guard.EnsureOrdinary(index => _nativeBgIndex = index);
        ActiveModName = instruction.CandidateId;
        DisplayedCandidateId = instruction.CandidateId;
        ShowsManagedSeries = true;
        Label = SeriesDisplayName(Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
    }

    private void SyncCursorFromRuntime()
    {
        string seriesId = Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId
            ?? throw new InvalidOperationException("No effective series to synchronize.");
        IList<BackgroundSeriesEntry> entries = AvailableSeriesEntries;
        for (int index = 0; index < entries.Count; index++)
        {
            if (string.Equals(entries[index].Id, seriesId, StringComparison.Ordinal))
            {
                _ownerCursor = OrdinaryEntryCount + index;
                return;
            }
        }

        throw new InvalidOperationException("The effective series is not in the selector.");
    }

    private string SeriesDisplayName(string? seriesId)
    {
        if (seriesId == null)
        {
            throw new InvalidOperationException("No series label is available for ordinary presentation.");
        }

        foreach (BackgroundSeriesEntry entry in AvailableSeriesEntries)
        {
            if (string.Equals(entry.Id, seriesId, StringComparison.Ordinal))
            {
                return entry.DisplayName;
            }
        }

        throw new InvalidOperationException("The effective series has no selector entry.");
    }

    private void ApplySeriesLabelFromRuntime()
    {
        BackgroundSeriesState state = Runtime.GetState(DisplayPosition.MainMenu);
        if (state.Active && state.EffectiveSeriesId != null)
        {
            Label = SeriesDisplayName(state.EffectiveSeriesId);
        }
    }
}

public sealed class MainMenuNativeSelectorSemanticsTests
{
    private static NativeSemanticMainMenu NewMenu(
        int savedNativeOriginal,
        string[]? mods = null,
        string rememberedMod = "",
        params int[] randomResults)
    {
        return new NativeSemanticMainMenu(
            savedNativeOriginal,
            mods ?? Array.Empty<string>(),
            rememberedMod,
            null,
            randomResults);
    }

    [Fact]
    public void Saved_native_three_left_back_right_wraps_from_the_real_original_and_accepts_that_baseline()
    {
        NativeSemanticMainMenu menu = NewMenu(3);

        Assert.Equal(3, menu.OwnerCursor);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(3), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(3), menu.Label);

        Assert.True(menu.MoveLeft());
        Assert.Equal(2, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(2), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);

        // Native Back returns to appsettings original 3. No managed series is active, so the
        // controller presents that ordinary original and aligns the owner cursor with it.
        Assert.False(menu.Back());
        Assert.Equal(3, menu.OwnerCursor);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(3), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(3), menu.Label);
        Assert.Equal(3, menu.OrdinaryPresentationCount);

        // Continuing from the displayed original 3 wraps Right to original 0.
        Assert.True(menu.MoveRight());
        Assert.Equal(0, menu.OwnerCursor);
        Assert.Equal(0, menu.NativeBgIndex);
        Assert.Equal(0, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(0), menu.Label);

        menu.Accept();
        Assert.Equal(0, menu.AppSavedNativeOriginal);
        Assert.Empty(menu.Random.Bounds);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, menu.Store.Saved.MainMenu.Mode);
    }

    [Fact]
    public void Saved_native_zero_right_back_right_continues_from_displayed_original_and_accepts_it()
    {
        NativeSemanticMainMenu menu = NewMenu(0);

        Assert.Equal(0, menu.OwnerCursor);
        Assert.True(menu.MoveRight());
        Assert.Equal(1, menu.OwnerCursor);
        Assert.Equal(1, menu.NativeBgIndex);
        Assert.Equal(1, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);

        Assert.False(menu.Back());
        Assert.Equal(0, menu.OwnerCursor);
        Assert.Equal(0, menu.NativeBgIndex);
        Assert.Equal(0, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(0), menu.Label);

        // The owner was aligned to the ordinary original 0 shown by Back, so Right is original 1.
        Assert.True(menu.MoveRight());
        Assert.Equal(1, menu.OwnerCursor);
        Assert.Equal(1, menu.NativeBgIndex);
        Assert.Equal(1, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(1), menu.Label);
        menu.Accept();
        Assert.Equal(1, menu.AppSavedNativeOriginal);
        Assert.Empty(menu.Random.Bounds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Legacy_saved_single_mod_displays_mod_without_losing_native_baseline_and_explicit_originals_match(
        int savedNativeOriginal)
    {
        NativeSemanticMainMenu awake = NewMenu(savedNativeOriginal, new[] { "beta" }, "beta");
        Assert.Equal(4, awake.OwnerCursor);
        Assert.Equal(savedNativeOriginal, awake.NativeBgIndex);
        Assert.Equal(savedNativeOriginal, awake.OrdinaryBaseline);
        Assert.Equal("beta", awake.DisplayedCandidateId);
        Assert.Equal("beta", awake.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), awake.Label);
        Assert.Equal("beta", awake.GlobalSavedOrdinaryMod);
        Assert.Equal(0, awake.LegacyPreferenceSaveCount);
        awake.Accept();
        Assert.Equal(savedNativeOriginal, awake.AppSavedNativeOriginal);

        // With only beta unlocked, owner 4 Left is original 3 on every native baseline.
        NativeSemanticMainMenu left = NewMenu(savedNativeOriginal, new[] { "beta" }, "beta");
        Assert.True(left.MoveLeft());
        Assert.Equal(3, left.OwnerCursor);
        Assert.Equal(3, left.NativeBgIndex);
        Assert.Equal(3, left.OrdinaryBaseline);
        Assert.Null(left.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(3), left.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(3), left.Label);
        Assert.Equal("", left.GlobalSavedOrdinaryMod);
        left.Accept();
        Assert.Equal(3, left.AppSavedNativeOriginal);

        // Walking left from the same saved mod reaches original 0 without drift.
        NativeSemanticMainMenu zero = NewMenu(savedNativeOriginal, new[] { "beta" }, "beta");
        for (int expected = 3; expected >= 0; expected--)
        {
            Assert.True(zero.MoveLeft());
            Assert.Equal(expected, zero.OwnerCursor);
            Assert.Equal(expected, zero.NativeBgIndex);
            Assert.Equal(expected, zero.OrdinaryBaseline);
            Assert.Null(zero.ActiveModName);
            Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(expected), zero.DisplayedCandidateId);
            Assert.Equal(NativeSemanticMainMenu.OriginalLabel(expected), zero.Label);
            Assert.Equal("", zero.GlobalSavedOrdinaryMod);
        }

        zero.Accept();
        Assert.Equal(0, zero.AppSavedNativeOriginal);
        Assert.Empty(zero.Random.Bounds);
    }

    [Fact]
    public void Multiple_saved_ordinary_mods_keep_their_real_cursor_positions_and_never_replace_the_underlying_original()
    {
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "beta");
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);

        // owner 5 Left is alpha at mod index 0 (cursor 4), not original 3.
        Assert.True(menu.MoveLeft());
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal("alpha", menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("alpha"), menu.Label);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal("alpha", menu.GlobalSavedOrdinaryMod);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);

        Assert.True(menu.MoveLeft());
        Assert.Equal(3, menu.OwnerCursor);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(3), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(3), menu.Label);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        menu.Accept();
        Assert.Equal(3, menu.AppSavedNativeOriginal);

        // Right from original 3 picks alpha then beta; both mods leave baseline 3 intact.
        Assert.True(menu.MoveRight());
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal("alpha", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("alpha"), menu.Label);

        Assert.True(menu.MoveRight());
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        menu.Accept();
        Assert.Equal(3, menu.AppSavedNativeOriginal);
        Assert.Equal(4, menu.LegacyPreferenceSaveCount);
        Assert.Empty(menu.Random.Bounds);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Back_from_legacy_ordinary_mod_aligns_owner_with_reloaded_original_and_next_right_reaches_its_real_neighbor(
        int savedNativeOriginal)
    {
        NativeSemanticMainMenu menu = NewMenu(savedNativeOriginal, new[] { "beta" }, "beta");
        Assert.False(menu.Back());

        Assert.Equal(savedNativeOriginal, menu.OwnerCursor);
        Assert.Equal(savedNativeOriginal, menu.NativeBgIndex);
        Assert.Equal(savedNativeOriginal, menu.OrdinaryBaseline);
        Assert.Null(menu.ActiveModName);
        Assert.False(menu.ShowsManagedSeries);
        Assert.True(menu.VanillaCounterpartActive);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(savedNativeOriginal), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(savedNativeOriginal), menu.Label);
        // Back presents the reloaded native original without a persistence write. The legacy file
        // still contains beta until an explicit ordinary choice replaces it.
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(0, menu.LegacyPreferenceSaveAttempts);
        menu.Accept();
        Assert.Equal(savedNativeOriginal, menu.AppSavedNativeOriginal);

        // Right starts at the owner aligned to the visible ordinary original. On the last original
        // it reaches the first ordinary mod, beta at cursor 4 (with only that mod unlocked).
        Assert.True(menu.MoveRight());
        if (savedNativeOriginal < 3)
        {
            int target = savedNativeOriginal + 1;
            Assert.Equal(target, menu.OwnerCursor);
            Assert.Equal(target, menu.NativeBgIndex);
            Assert.Equal(target, menu.OrdinaryBaseline);
            Assert.Null(menu.ActiveModName);
            Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(target), menu.DisplayedCandidateId);
            Assert.Equal(NativeSemanticMainMenu.OriginalLabel(target), menu.Label);
            Assert.Equal("", menu.GlobalSavedOrdinaryMod);
            Assert.Equal(1, menu.LegacyPreferenceSaveCount);
        }
        else
        {
            Assert.Equal(4, menu.OwnerCursor);
            Assert.Equal(3, menu.NativeBgIndex);
            Assert.Equal(3, menu.OrdinaryBaseline);
            Assert.Equal("beta", menu.ActiveModName);
            Assert.Equal("beta", menu.DisplayedCandidateId);
            Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
            Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
            // The already-persisted preference is not rewritten.
            Assert.Equal(0, menu.LegacyPreferenceSaveCount);
            Assert.Equal(0, menu.LegacyPreferenceSaveAttempts);
        }

        menu.Accept();
        Assert.Equal(savedNativeOriginal < 3 ? savedNativeOriginal + 1 : savedNativeOriginal, menu.AppSavedNativeOriginal);
        Assert.Empty(menu.Random.Bounds);
    }

    [Fact]
    public void Ordinary_mods_series_entry_traversal_exit_and_reentry_use_real_runtime_without_accidental_redraw_or_ordinary_overwrite()
    {
        // RandomVanilla picks original 1; RandomMod picks alpha; RandomAll excludes alpha and
        // picks original 0; after explicit ordinary exit a new RandomAll lifetime picks beta.
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "beta", 1, 0, 0, 5);
        IList<BackgroundSeriesEntry> entries = menu.AvailableSeriesEntries;
        Assert.Equal(
            new[]
            {
                BuiltInBackgroundSeries.RandomVanillaId,
                BuiltInBackgroundSeries.RandomModId,
                BuiltInBackgroundSeries.RandomAllId
            },
            entries.Select(entry => entry.Id));
        Assert.Equal(6, menu.OrdinaryEntryCount);
        Assert.Equal(9, menu.OrdinaryEntryCount + entries.Count);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal(2, menu.OrdinaryBaseline);

        // Right from the last ordinary entry (beta) enters RandomVanilla through the runtime.
        Assert.True(menu.MoveRight());
        Assert.Equal(6, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(menu.StartupStoreSaveCount + 1, menu.Store.SaveCount);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(entries[0].DisplayName, menu.Label);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, menu.Store.Saved.MainMenu.Mode);
        BackgroundSeriesDisplayInstruction firstShow = Assert.Single(menu.SeriesShowInstructions);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), firstShow.CandidateId);
        Assert.True(firstShow.IsOriginal);

        // Accept while managed series is visible writes only the native ordinary backing.
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);

        // Right to RandomMod picks from its two real mod candidates without another ordinary save.
        Assert.True(menu.MoveRight());
        Assert.Equal(7, menu.OwnerCursor);
        Assert.Equal(new[] { 4, 2 }, menu.Random.Bounds);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal("alpha", menu.DisplayedCandidateId);
        Assert.Equal(entries[1].DisplayName, menu.Label);
        Assert.Equal(BuiltInBackgroundSeries.RandomModId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);

        // Switching to a different random series starts its own lifetime. RandomAll draws from
        // all six eligible candidates (four originals plus alpha and beta) and picks original 0.
        Assert.True(menu.MoveRight());
        Assert.Equal(8, menu.OwnerCursor);
        Assert.Equal(new[] { 4, 2, 6 }, menu.Random.Bounds);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), menu.DisplayedCandidateId);
        Assert.Equal(entries[2].DisplayName, menu.Label);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(3, menu.SeriesShowInstructions.Count);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);

        // Right from the final series wraps to original 0. It ends runtime ownership explicitly,
        // restores ordinary without a random draw, commits/saves that target, and keeps audio once.
        Assert.True(menu.MoveRight());
        Assert.Equal(0, menu.OwnerCursor);
        Assert.Equal(0, menu.NativeBgIndex);
        Assert.Equal(0, menu.OrdinaryBaseline);
        Assert.Null(menu.ActiveModName);
        Assert.False(menu.ShowsManagedSeries);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(0), menu.Label);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(1, menu.LegacyPreferenceSaveCount);
        Assert.Equal(new[] { 4, 2, 6 }, menu.Random.Bounds);
        Assert.Equal(3, menu.SeriesShowInstructions.Count);
        Assert.Null(menu.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, menu.Store.Saved.MainMenu.Mode);
        Assert.Equal("", menu.Store.Saved.MainMenu.SeriesId);
        menu.Accept();
        Assert.Equal(0, menu.AppSavedNativeOriginal);
        Assert.Equal(4, menu.MoveSounds.Count);

        // Left from original 0 wraps to the final series. The ordinary exit ended its prior
        // lifetime, so this explicit entry draws once from all six RandomAll candidates again.
        Assert.True(menu.MoveLeft());
        Assert.Equal(8, menu.OwnerCursor);
        Assert.Equal(new[] { 4, 2, 6, 6 }, menu.Random.Bounds);
        Assert.Equal(0, menu.NativeBgIndex);
        Assert.Equal(0, menu.OrdinaryBaseline);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.DisplayedCandidateId);
        Assert.Equal(entries[2].DisplayName, menu.Label);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        // Entering after the explicit original choice left the remembered preference empty:
        // it is already equal to persisted "", so no redundant legacy write is made.
        Assert.Equal(1, menu.LegacyPreferenceSaveCount);
        Assert.Equal(BuiltInBackgroundSeries.RandomAllId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, menu.Store.Saved.MainMenu.Mode);
        Assert.Equal(4, menu.SeriesShowInstructions.Count);
        BackgroundSeriesDisplayInstruction fresh = menu.SeriesShowInstructions.Last();
        Assert.Equal("beta", fresh.CandidateId);
        Assert.False(fresh.IsOriginal);
        Assert.True(fresh.SessionVersion > firstShow.SessionVersion);
        Assert.Equal(5, menu.MoveSounds.Count);
        menu.Accept();
        Assert.Equal(0, menu.AppSavedNativeOriginal);
    }

    [Fact]
    public void Back_while_series_is_visible_reapplies_same_candidate_with_new_version_and_no_random_save_or_ordinary_change()
    {
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "beta", 1);
        Assert.Equal(5, menu.OwnerCursor);
        Assert.True(menu.MoveRight());
        Assert.Equal(6, menu.OwnerCursor);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        BackgroundSeriesDisplayInstruction original = Assert.Single(menu.SeriesShowInstructions);
        int storeSavesBefore = menu.Store.SaveCount;
        string seriesSaveBefore = menu.Store.Saved.MainMenu.SeriesId;
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);

        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);
        Assert.True(menu.Back());

        Assert.Equal(6, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal(2, menu.AppSavedNativeOriginal);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(original.CandidateId, menu.DisplayedCandidateId);
        Assert.Equal(menu.AvailableSeriesEntries[0].DisplayName, menu.Label);
        Assert.Equal(2, menu.SeriesShowInstructions.Count);
        BackgroundSeriesDisplayInstruction repainted = menu.SeriesShowInstructions.Last();
        Assert.Equal(original.CandidateId, repainted.CandidateId);
        Assert.Equal(original.IsOriginal, repainted.IsOriginal);
        Assert.True(repainted.SessionVersion > original.SessionVersion);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Equal(storeSavesBefore, menu.Store.SaveCount);
        Assert.Equal(seriesSaveBefore, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        BackgroundSeriesState state = menu.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.True(state.Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, state.EffectiveSeriesId);
        Assert.Equal(original.CandidateId, state.DisplayedCandidateId);
    }

    [Fact]
    public void Back_reapply_failure_falls_back_to_reloaded_ordinary_without_auto_reclaim_and_explicit_reselection_retries()
    {
        NativeSemanticMainMenu menu = NewMenu(2, null, "", 1, 0);
        // Awake baseline 2. Right commits original 3, then Right enters RandomVanilla.
        Assert.True(menu.MoveRight());
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.True(menu.MoveRight());
        Assert.Equal(4, menu.OwnerCursor);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        BackgroundSeriesDisplayInstruction beforeBack = Assert.Single(menu.SeriesShowInstructions);
        int storeSavesBefore = menu.Store.SaveCount;
        menu.FailNextSeriesShow = new InvalidOperationException("model display failure");

        // Accept might have saved an older native original. Here it is still appsettings 2;
        // the active series is at native baseline 3 until Back reloads appsettings 2.
        Assert.False(menu.Back());
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal(2, menu.OwnerCursor);
        Assert.False(menu.ShowsManagedSeries);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(2), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        BackgroundSeriesState failed = menu.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, failed.EffectiveSeriesId);
        Assert.False(failed.Active);
        Assert.Null(failed.DisplayedCandidateId);
        Assert.Contains("failed to reapply", Assert.Single(menu.Diagnostics.Errors));
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.True(menu.Store.SaveCount >= storeSavesBefore);

        // Tick observes the failed lifetime but never reclaims it or redraws randomly.
        menu.Tick();
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        Assert.False(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);

        // Ordinary selection is explicit and clears the remembered identity. Re-entering that
        // same series is an explicit fresh draw, using the next controlled random result.
        Assert.True(menu.MoveRight());
        Assert.Equal(3, menu.OwnerCursor);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.False(menu.ShowsManagedSeries);
        Assert.Null(menu.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.True(menu.MoveRight());
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), menu.DisplayedCandidateId);
        Assert.Equal(new[] { 4, 4 }, menu.Random.Bounds);
        Assert.Equal(4, menu.OwnerCursor);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        Assert.Equal(menu.AvailableSeriesEntries[0].DisplayName, menu.Label);
        BackgroundSeriesState retried = menu.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.True(retried.Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, retried.EffectiveSeriesId);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(0), retried.DisplayedCandidateId);
        BackgroundSeriesDisplayInstruction retryShow = menu.SeriesShowInstructions.Last();
        Assert.True(retryShow.SessionVersion > beforeBack.SessionVersion);
    }

    [Fact]
    public void Back_from_legacy_mod_that_disabled_the_native_counterpart_repaints_ordinary_and_removes_every_stale_managed_layer()
    {
        NativeSemanticMainMenu menu = new(
            1,
            new[] { "beta" },
            "beta",
            new[] { "beta" },
            Array.Empty<int>());
        Assert.Equal("beta", menu.ActiveModName);
        Assert.False(menu.VanillaCounterpartActive);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal(1, menu.NativeBgIndex);
        int storeSavesBefore = menu.Store.SaveCount;

        // Native Back only reloads appsettings index 1 and repaints the hidden native layer. It
        // leaves beta active with its disabled counterpart and leaves the beta label stale. The
        // real recovery coordinator must repair all of that after the native handler returns.
        menu.NativeRenders.Clear();
        Assert.False(menu.Back());
        Assert.Equal(1, menu.OwnerCursor);
        Assert.Equal(1, menu.NativeBgIndex);
        Assert.Equal(1, menu.OrdinaryBaseline);
        Assert.Null(menu.ActiveModName);
        Assert.False(menu.ShowsManagedSeries);
        Assert.True(menu.VanillaCounterpartActive);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(1), menu.Label);
        Assert.Equal("", menu.Selection.OrdinaryModName);
        Assert.Equal(2, menu.OrdinaryPresentationCount);
        Assert.Equal(2, menu.NativeRenders.Count);
        Assert.Equal(1, menu.NativeRenders.Last());
        // Repair itself paints, it does not add a legacy write or a series draw/save.
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(storeSavesBefore, menu.Store.SaveCount);
        Assert.Empty(menu.Random.Bounds);
        Assert.False(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Null(menu.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        menu.Accept();
        Assert.Equal(1, menu.AppSavedNativeOriginal);

        // Tick cannot resurrect beta or its disabled counterpart. The first explicit move after
        // Back cycles ordinary originals (series is not entered at this boundary).
        menu.Tick();
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(1), menu.Label);
        Assert.True(menu.MoveRight());
        Assert.Equal(2, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        Assert.Null(menu.ActiveModName);
        Assert.True(menu.VanillaCounterpartActive);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(1, menu.LegacyPreferenceSaveCount);
    }

    [Fact]
    public void Ordinary_navigation_persistence_failure_rolls_back_highlight_and_has_no_visual_or_audio_side_effects_until_retry()
    {
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "beta");
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        BackgroundSeriesState before = menu.Runtime.GetState(DisplayPosition.MainMenu);
        int savesBefore = menu.Store.SaveCount;
        menu.FailNextLegacyPreferenceSave = 1;

        // Left from beta targets alpha. Persistence fails before guard/preference commit, sound or
        // presentation, and the production navigator reports failure instead of throwing.
        Assert.False(menu.MoveLeft());
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        Assert.True(menu.VanillaCounterpartActive);
        Assert.Equal("beta", menu.Selection.OrdinaryModName);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(1, menu.LegacyPreferenceSaveAttempts);
        Assert.Empty(menu.MoveSounds);
        Assert.Equal(1, menu.OrdinaryPresentationCount);
        Assert.Equal(savesBefore, menu.Store.SaveCount);
        Assert.Equal(before.DisplayedCandidateId, menu.Runtime.GetState(DisplayPosition.MainMenu).DisplayedCandidateId);
        Assert.Contains("save failure", Assert.Single(menu.Diagnostics.Errors));

        // A later explicit move starts over and atomically saves the actual ordinary target.
        Assert.True(menu.MoveLeft());
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("alpha"), menu.Label);
        Assert.Equal("alpha", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(1, menu.LegacyPreferenceSaveCount);
        Assert.Equal(2, menu.LegacyPreferenceSaveAttempts);
        Assert.Single(menu.MoveSounds);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);
        Assert.Empty(menu.Random.Bounds);
    }

    [Fact]
    public void Entering_a_series_persistence_exception_is_reported_without_commit_and_an_explicit_retry_can_enter()
    {
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "beta", 1);
        int savesBefore = menu.Store.SaveCount;
        // Force the write even though the value is unchanged so the exception boundary itself is
        // exercised. Production normally suppresses this redundant write (P3).
        menu.ForceNextLegacyPreferenceWrite = true;
        menu.FailNextLegacyPreferenceSave = 1;

        Assert.False(menu.MoveRight());
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        Assert.Equal("beta", menu.Selection.OrdinaryModName);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Null(menu.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        Assert.False(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Equal(savesBefore, menu.Store.SaveCount);
        Assert.Empty(menu.MoveSounds);
        Assert.Empty(menu.Random.Bounds);
        Assert.Empty(menu.SeriesShowInstructions);
        Assert.Contains("save failure", Assert.Single(menu.Diagnostics.Errors));

        Assert.True(menu.MoveRight());
        Assert.Equal(6, menu.OwnerCursor);
        Assert.True(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Single(menu.MoveSounds);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
    }

    [Fact]
    public void Leaving_an_active_series_when_its_single_shared_save_fails_keeps_series_visible_and_retry_persists_the_mod_choice()
    {
        NativeSemanticMainMenu menu = new(
            2,
            new[] { "alpha", "beta" },
            "beta",
            new[] { "beta" },
            new[] { 1 });
        Assert.Equal(5, menu.OwnerCursor);
        Assert.True(menu.MoveRight());
        Assert.Equal(6, menu.OwnerCursor);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, menu.Store.Saved.MainMenu.SeriesId);
        Assert.Null(menu.ActiveModName);
        int savesBefore = menu.Store.SaveCount;
        menu.Store.FailSave = true;

        // Leaving RandomVanilla to beta requires the runtime ClearSeries save. Its failure happens
        // after the legacy value was staged, so both fields must roll back together and the real
        // runtime must keep its displayed series and anti-repeat lifetime.
        Assert.False(menu.MoveLeft());
        Assert.Equal(6, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.True(menu.ShowsManagedSeries);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(1), menu.DisplayedCandidateId);
        Assert.Equal(menu.AvailableSeriesEntries[0].DisplayName, menu.Label);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal("beta", menu.Selection.OrdinaryModName);
        Assert.Equal(0, menu.LegacyPreferenceSaveCount);
        Assert.Equal(1, menu.LegacyPreferenceSaveAttempts);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Equal(savesBefore, menu.Store.SaveCount);
        BackgroundSeriesState retained = menu.Runtime.GetState(DisplayPosition.MainMenu);
        Assert.True(retained.Active);
        Assert.Equal(BuiltInBackgroundSeries.RandomVanillaId, retained.EffectiveSeriesId);
        Assert.Equal(BackgroundSeriesSaveModes.Series, menu.Store.Saved.MainMenu.Mode);
        Assert.NotEmpty(menu.Diagnostics.Errors);

        // Retry commits ordinary beta (restoring its disabled native counterpart behavior), with
        // one successful shared write containing both the cleared runtime mode and legacy mod.
        menu.Store.FailSave = false;
        Assert.True(menu.MoveLeft());
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.False(menu.ShowsManagedSeries);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.DisplayedCandidateId);
        Assert.False(menu.VanillaCounterpartActive);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(1, menu.LegacyPreferenceSaveCount);
        Assert.Equal(2, menu.LegacyPreferenceSaveAttempts);
        Assert.Equal(2, menu.MoveSounds.Count);
        Assert.Equal(new[] { 4 }, menu.Random.Bounds);
        Assert.Equal(savesBefore + 1, menu.Store.SaveCount);
        Assert.Equal(BackgroundSeriesSaveModes.Ordinary, menu.Store.Saved.MainMenu.Mode);
        Assert.Equal("", menu.Store.Saved.MainMenu.SeriesId);
        Assert.False(menu.Runtime.GetState(DisplayPosition.MainMenu).Active);
        Assert.Null(menu.Runtime.GetState(DisplayPosition.MainMenu).EffectiveSeriesId);
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);
    }

    [Fact]
    public void Failed_mod_activation_falls_back_to_native_original_and_persists_the_actual_fallback_not_the_failed_target()
    {
        NativeSemanticMainMenu menu = NewMenu(2, new[] { "alpha", "beta" }, "alpha");
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal("alpha", menu.GlobalSavedOrdinaryMod);
        menu.FailNextOrdinaryModActivation = "beta";

        // The target beta is persisted before presentation. Activation then fails, production
        // forgets it and paints original 2. The navigator observes the actual displayed choice
        // and immediately corrects persistence to that legal fallback instead of leaving beta.
        Assert.True(menu.MoveRight());
        Assert.Equal(2, menu.OwnerCursor);
        Assert.Equal(2, menu.NativeBgIndex);
        Assert.Equal(2, menu.OrdinaryBaseline);
        Assert.Null(menu.ActiveModName);
        Assert.True(menu.VanillaCounterpartActive);
        Assert.Equal(NativeSemanticMainMenu.OriginalCandidateId(2), menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        Assert.Equal("", menu.Selection.OrdinaryModName);
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(2, menu.LegacyPreferenceSaveCount);
        Assert.Single(menu.MoveSounds);
        Assert.Empty(menu.Random.Bounds);
        Assert.Contains("ordinary restore could not activate", Assert.Single(menu.Diagnostics.Errors));
        menu.Accept();
        Assert.Equal(2, menu.AppSavedNativeOriginal);

        // The fallback is recoverable by explicit navigation; beta itself was not permanently
        // disabled. No automatic retry occurs during Tick or Accept.
        menu.Tick();
        Assert.Equal("", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(2), menu.Label);
        Assert.True(menu.MoveRight());
        Assert.Equal(3, menu.OwnerCursor);
        Assert.Null(menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.OriginalLabel(3), menu.Label);
        Assert.True(menu.MoveRight());
        Assert.Equal(4, menu.OwnerCursor);
        Assert.Equal("alpha", menu.ActiveModName);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("alpha"), menu.Label);
        Assert.True(menu.MoveRight());
        Assert.Equal(5, menu.OwnerCursor);
        Assert.Equal("beta", menu.ActiveModName);
        Assert.Equal("beta", menu.DisplayedCandidateId);
        Assert.Equal(NativeSemanticMainMenu.ModLabel("beta"), menu.Label);
        Assert.Equal("beta", menu.GlobalSavedOrdinaryMod);
        Assert.Equal(4, menu.LegacyPreferenceSaveCount);
        // Walking through explicit ordinary original 3 made that the real native baseline. Both
        // later ordinary mods leave it untouched, so Accept records original 3 for beta too.
        Assert.Equal(3, menu.NativeBgIndex);
        Assert.Equal(3, menu.OrdinaryBaseline);
        menu.Accept();
        Assert.Equal(3, menu.AppSavedNativeOriginal);
        Assert.Empty(menu.Random.Bounds);
    }
}
