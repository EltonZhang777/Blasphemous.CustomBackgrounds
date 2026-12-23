using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Patches;
using Blasphemous.CustomBackgrounds.Persistence;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Gameplay.UI.Others.MenuLogic;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.MainMenu;

internal sealed class MainMenuSeriesClock : IBackgroundSeriesClock
{
    public double NowSeconds => Time.realtimeSinceStartup;
}

internal sealed class MainMenuSeriesRandom : IBackgroundSeriesRandom
{
    private readonly System.Random _random = new();

    public int Next(int exclusiveUpperBound)
    {
        if (exclusiveUpperBound <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(exclusiveUpperBound));
        }

        return _random.Next(exclusiveUpperBound);
    }
}

internal sealed class MainMenuSeriesDiagnostics : IBackgroundSeriesDiagnostics
{
    public void Warn(string message)
    {
        ModLog.Warn(message);
    }

    public void Error(string message)
    {
        ModLog.Error(message);
    }
}

internal sealed class GameBackgroundSeriesCatalog : IBackgroundSeriesCatalog
{
    public IEnumerable<BackgroundSeriesCatalogEntry> GetRegisteredBackgrounds()
    {
        List<BackgroundSeriesCatalogEntry> entries = new();
        foreach (BaseBackground background in BackgroundRegister.Backgrounds)
        {
            if (background == null || background.info == null)
            {
                continue;
            }

            DisplayPosition position;
            if (!TryMapPosition(background, out position))
            {
                continue;
            }

            entries.Add(new BackgroundSeriesCatalogEntry(
                background.info.name,
                position,
                background.HasValidLoadedAsset,
                background.isUnlocked));
        }

        return entries;
    }

    private static bool TryMapPosition(BaseBackground background, out DisplayPosition position)
    {
        if (background is MainMenuBackground)
        {
            position = DisplayPosition.MainMenu;
        }
        else if (background is LoadingBackground)
        {
            position = DisplayPosition.Loading;
        }
        else if (background is DeathBackground)
        {
            position = DisplayPosition.Death;
        }
        else if (background is VictoryBackground)
        {
            position = DisplayPosition.Victory;
        }
        else if (background is ArcadeIntroBackground)
        {
            position = DisplayPosition.ArcadeIntro;
        }
        else if (background is ArcadeLoadingBackground)
        {
            position = DisplayPosition.ArcadeLoading;
        }
        else if (background is ArcadeDeathBackground)
        {
            position = DisplayPosition.ArcadeDeath;
        }
        else
        {
            position = default;
            return false;
        }

        return true;
    }
}

internal sealed class GlobalSaveBackgroundSeriesStore : IBackgroundSeriesStore
{
    private readonly CustomBackgrounds _owner;

    internal GlobalSaveBackgroundSeriesStore(CustomBackgrounds owner)
    {
        _owner = owner;
    }

    public BackgroundSeriesSaveData Load()
    {
        return _owner.globalSaveData?.backgroundSeries ?? new BackgroundSeriesSaveData();
    }

    public void Save(BackgroundSeriesSaveData state)
    {
        if (_owner.globalSaveData == null)
        {
            throw new InvalidOperationException("Global save data has not been initialized.");
        }

        Commit(_owner.globalSaveData, state, _owner.SaveGlobalSave);
    }

    internal static void Commit(
        GlobalSaveData globalSaveData,
        BackgroundSeriesSaveData state,
        Action persist)
    {
        BackgroundSeriesSaveData previous = globalSaveData.backgroundSeries;
        globalSaveData.backgroundSeries = state;
        try
        {
            persist();
        }
        catch
        {
            globalSaveData.backgroundSeries = previous;
            throw;
        }
    }
}

/// <summary>
/// Production display and menu-lifecycle adapter. All selection rules, draw progress and the
/// persisted series choice stay in <see cref="BackgroundSeriesRuntime"/>.
/// </summary>
internal sealed class MainMenuBackgroundSeriesController : IBackgroundSeriesDisplay
{
    private readonly CustomBackgrounds _owner;
    private readonly BackgroundSeriesRuntime _runtime;
    private readonly MainMenuSeriesDiagnostics _diagnostics;
    private NewMainMenu _menu;
    private MainMenuSeriesVisibilityWatcher _watcher;
    private bool _visible;
    private bool _shutDown;
    private bool _ordinarySnapshotInitialized;
    private bool _suppressOrdinaryRestore;
    private string _ordinaryBackgroundName = "";
    private int _ordinaryVanillaIndex;

    internal MainMenuBackgroundSeriesController(CustomBackgrounds owner)
    {
        _owner = owner;
        _diagnostics = new MainMenuSeriesDiagnostics();
        string configJson = JsonConvert.SerializeObject(new
        {
            fadeDuration = owner.config?.fadeDuration,
            series = owner.config?.series,
            selections = owner.config?.selections
        });
        _runtime = new BackgroundSeriesRuntime(
            new BackgroundSeriesDefinition[0],
            configJson,
            new MainMenuSeriesClock(),
            new MainMenuSeriesRandom(),
            this,
            new GameBackgroundSeriesCatalog(),
            _diagnostics,
            new GlobalSaveBackgroundSeriesStore(owner));
    }

    internal BackgroundSeriesState State => _runtime.GetState(DisplayPosition.MainMenu);

    internal IList<BackgroundSeriesEntry> AvailableEntries =>
        _runtime.GetAvailableSeriesEntries(DisplayPosition.MainMenu);

    internal int AvailableEntryCount => AvailableEntries.Count;

    internal bool HasRememberedSeries => State.EffectiveSeriesId != null;

    internal bool HasUsableRememberedSeries
    {
        get
        {
            BackgroundSeriesState state = State;
            return state.EffectiveSeriesId != null && state.Usable;
        }
    }

    internal bool IsSeriesCursor()
    {
        return _owner.MainMenuBgIndex >= _owner.OrdinaryMainMenuEntryCount;
    }

    internal void OnMenuAwake(NewMainMenu menu)
    {
        if (_shutDown || menu == null)
        {
            return;
        }

        DetachCurrentMenu();
        _menu = menu;
        EnsureOrdinarySnapshot(menu);
        _watcher = menu.gameObject.AddComponent<MainMenuSeriesVisibilityWatcher>();
        _watcher.Controller = this;
        _visible = false;
        if (menu.gameObject.activeInHierarchy)
        {
            EnsureVisible();
        }
    }

    internal void OnWatcherEnabled(MainMenuSeriesVisibilityWatcher watcher)
    {
        if (!_shutDown && ReferenceEquals(watcher, _watcher))
        {
            EnsureVisible();
        }
    }

    internal void OnWatcherDisabled(MainMenuSeriesVisibilityWatcher watcher)
    {
        if (!_shutDown && ReferenceEquals(watcher, _watcher))
        {
            HideManagedPresentation();
        }
    }

    internal void OnWatcherDestroyed(MainMenuSeriesVisibilityWatcher watcher)
    {
        if (!ReferenceEquals(watcher, _watcher))
        {
            return;
        }

        HideManagedPresentation();
        _watcher = null;
        _menu = null;
    }

    internal void OnMenuStateChanged(NewMainMenu menu, NewMainMenu.MenuState state)
    {
        if (_shutDown || !ReferenceEquals(menu, _menu))
        {
            return;
        }

        if (state == NewMainMenu.MenuState.OFF || state == NewMainMenu.MenuState.FADEOUT)
        {
            HideManagedPresentation();
        }
        else
        {
            EnsureVisible();
        }
    }

    internal void OnLeaveMenuScene()
    {
        HideManagedPresentation();
        DetachCurrentMenu();
    }

    internal void Tick()
    {
        if (_shutDown)
        {
            return;
        }

        try
        {
            _runtime.Tick();
            if (_menu == null || !_visible)
            {
                return;
            }

            BackgroundSeriesState state = State;
            if (state.Active && state.EffectiveSeriesId != null)
            {
                SyncSeriesCursor(state.EffectiveSeriesId);
                ApplySeriesLabel();
            }
            else if (IsSeriesCursor())
            {
                ApplyOrdinaryPresentation();
            }
        }
        catch (Exception exception)
        {
            // Never let a broken presentation callback escape into the game's update loop.
            _diagnostics.Error($"Background series update could not synchronize menu presentation: {exception.Message}");
            ApplyOrdinaryPresentation();
        }
    }

    internal void Shutdown()
    {
        if (_shutDown)
        {
            return;
        }

        _shutDown = true;
        _visible = false;
        _runtime.Shutdown();
        DetachCurrentMenu();
    }

    /// <summary>
    /// Selects a series through the shared runtime. After rejection, the selector mirrors the
    /// runtime's recovery state: a random failure keeps the previous presentation, while a display
    /// failure may leave only a remembered inactive identity and therefore restores ordinary
    /// visuals. If the runtime accepted a hidden/idempotent choice without an active visual,
    /// ordinary presentation is restored while that remembered choice stays in shared state.
    /// </summary>
    internal bool SelectSeriesFromSelector(string seriesId)
    {
        if (!_runtime.TrySetSeries(DisplayPosition.MainMenu, seriesId))
        {
            if (_visible)
            {
                BackgroundSeriesState restored = State;
                if (restored.Active && restored.EffectiveSeriesId != null)
                {
                    SyncSeriesCursor(restored.EffectiveSeriesId);
                    ApplySeriesLabel();
                }
                else
                {
                    ApplyOrdinaryPresentation();
                }
            }

            return false;
        }

        BackgroundSeriesState state = State;
        if (_visible && !state.Active)
        {
            ApplyOrdinaryPresentation();
            return false;
        }

        if (state.Active && state.EffectiveSeriesId != null)
        {
            SyncSeriesCursor(state.EffectiveSeriesId);
            ApplySeriesLabel();
        }

        return true;
    }

    /// <summary>Ends managed selection through the runtime before an explicit ordinary choice.</summary>
    internal void SelectOrdinaryFromSelector(int ordinaryCursor)
    {
        _suppressOrdinaryRestore = true;
        try
        {
            _runtime.SelectOrdinaryFromSelector(DisplayPosition.MainMenu);
        }
        finally
        {
            _suppressOrdinaryRestore = false;
        }

        RememberOrdinaryChoice(ordinaryCursor);
    }

    /// <summary>
    /// Records the highlighted manual choice without ending or re-saving an already ordinary
    /// runtime selection. Used for ordinary-to-ordinary navigation and before entering a series.
    /// </summary>
    internal void RememberOrdinaryNavigation(int ordinaryCursor)
    {
        RememberOrdinaryChoice(ordinaryCursor);
    }

    /// <summary>
    /// Finishes a manual choice of a native original after managed presentation was active.
    /// Ordinary-to-ordinary navigation continues to use the game's native method.
    /// </summary>
    internal void PresentOrdinaryChoice()
    {
        ApplyOrdinaryPresentation();
    }

    internal void ApplyCurrentLabel(Text label)
    {
        if (label == null)
        {
            return;
        }

        BackgroundSeriesState state = State;
        if (state.Active && _visible)
        {
            BackgroundSeriesEntry entry = FindEntry(state.EffectiveSeriesId);
            if (entry != null)
            {
                label.text = entry.DisplayName;
                return;
            }
        }

        int cursor = _owner.MainMenuBgIndex;
        int ordinaryCount = _owner.OrdinaryMainMenuEntryCount;
        if (cursor >= 4 && cursor < ordinaryCount)
        {
            label.text = _owner.UnlockedMainMenuBackgrounds[cursor - 4].ColoredLocalizedName;
        }
    }

    internal bool TryApplySeriesOrModLabel(Text label)
    {
        if (label == null || _menu == null || !_visible)
        {
            return false;
        }

        BackgroundSeriesState state = State;
        if (state.Active)
        {
            BackgroundSeriesEntry entry = FindEntry(state.EffectiveSeriesId);
            if (entry == null)
            {
                return false;
            }

            label.text = entry.DisplayName;
            return true;
        }

        int cursor = _owner.MainMenuBgIndex;
        int ordinaryCount = _owner.OrdinaryMainMenuEntryCount;
        if (cursor >= 4 && cursor < ordinaryCount)
        {
            label.text = _owner.UnlockedMainMenuBackgrounds[cursor - 4].ColoredLocalizedName;
            return true;
        }

        return false;
    }

    public void Apply(BackgroundSeriesDisplayInstruction instruction)
    {
        if (instruction == null)
        {
            throw new ArgumentNullException(nameof(instruction));
        }

        if (instruction.Position != DisplayPosition.MainMenu)
        {
            throw new NotSupportedException($"No production presentation adapter is installed for {instruction.Position}.");
        }

        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            if (!_suppressOrdinaryRestore)
            {
                ApplyOrdinaryPresentation();
            }

            return;
        }

        if (instruction.Action != BackgroundSeriesDisplayAction.ShowDirect || _menu == null || _shutDown)
        {
            throw new InvalidOperationException("A direct series presentation requires an attached, active main menu.");
        }

        if (instruction.IsOriginal)
        {
            ShowOriginalDirect(instruction, _menu);
        }
        else
        {
            ShowModDirect(instruction, _menu);
        }
    }

    private void EnsureVisible()
    {
        if (_shutDown || _menu == null)
        {
            return;
        }

        _visible = true;
        if (_runtime.OnPositionShown(DisplayPosition.MainMenu))
        {
            BackgroundSeriesState state = State;
            if (state.Active && state.EffectiveSeriesId != null)
            {
                SyncSeriesCursor(state.EffectiveSeriesId);
                ApplySeriesLabel();
            }

            return;
        }

        // Missing, invalid and currently unusable remembered series never clear the memory here.
        ApplyOrdinaryPresentation();
    }

    private void HideManagedPresentation()
    {
        if (_menu == null && !_visible)
        {
            return;
        }

        _visible = false;
        bool wasManaged = State.Active;
        _runtime.OnPositionHidden(DisplayPosition.MainMenu);
        if (!wasManaged || IsSeriesCursor())
        {
            ApplyOrdinaryPresentation();
        }
    }

    private void DetachCurrentMenu()
    {
        if (_watcher != null)
        {
            _watcher.Controller = null;
        }

        _watcher = null;
        _menu = null;
        _visible = false;
    }

    private void EnsureOrdinarySnapshot(NewMainMenu menu)
    {
        if (_ordinarySnapshotInitialized)
        {
            return;
        }

        _ordinarySnapshotInitialized = true;
        _ordinaryVanillaIndex = NormalizeOriginalIndex(menu.bgIndex);
        _ordinaryBackgroundName = _owner.globalSaveData?.currentModMainMenuBg ?? "";
        if (FindUnlockedOrdinary(_ordinaryBackgroundName) == null)
        {
            _ordinaryBackgroundName = "";
        }
    }

    private void RememberOrdinaryChoice(int ordinaryCursor)
    {
        if (ordinaryCursor >= 0 && ordinaryCursor < 4)
        {
            _ordinaryBackgroundName = "";
            _ordinaryVanillaIndex = ordinaryCursor;
        }
        else
        {
            int index = ordinaryCursor - 4;
            IList<MainMenuBackground> unlocked = _owner.UnlockedMainMenuBackgrounds;
            if (index >= 0 && index < unlocked.Count)
            {
                _ordinaryBackgroundName = unlocked[index].info.name;
            }
        }

        _ordinarySnapshotInitialized = true;
        if (_owner.globalSaveData != null)
        {
            _owner.globalSaveData.currentModMainMenuBg = _ordinaryBackgroundName;
        }

        _owner.SaveGlobalSave();
    }

    private void ShowOriginalDirect(BackgroundSeriesDisplayInstruction instruction, NewMainMenu menu)
    {
        int originalIndex = Array.IndexOf(BackgroundCandidateIds.GetOriginals(DisplayPosition.MainMenu), instruction.CandidateId);
        if (originalIndex < 0)
        {
            throw new InvalidOperationException($"'{instruction.CandidateId}' is not a main-menu original.");
        }

        SyncSeriesCursorForPresentation();
        HideAllMainMenuMods();
        PatchController.SetVanillaCounterpartActive<MainMenuBackground>(true);
        menu.bgIndex = originalIndex;
        menu.SetBackgroundSpriteAndAnimation();
        ApplySeriesLabel();
    }

    private void ShowModDirect(BackgroundSeriesDisplayInstruction instruction, NewMainMenu menu)
    {
        MainMenuBackground target = null;
        foreach (MainMenuBackground background in BackgroundRegister.MainMenuBackgrounds)
        {
            if (background != null
                && background.info != null
                && background.isUnlocked
                && background.HasValidLoadedAsset
                && string.Equals(background.info.name, instruction.CandidateId, StringComparison.Ordinal))
            {
                target = background;
                break;
            }
        }

        if (target == null)
        {
            throw new InvalidOperationException($"Registered main-menu background '{instruction.CandidateId}' is not available for direct presentation.");
        }

        SyncSeriesCursorForPresentation();
        HideAllMainMenuMods();
        PatchController.SetVanillaCounterpartActive<MainMenuBackground>(!target.info.disablesVanillaCounterpart);
        target.SetActive(true);
        ApplySeriesLabel();
    }

    private void SyncSeriesCursorForPresentation()
    {
        BackgroundSeriesState state = State;
        SyncSeriesCursor(state.EffectiveSeriesId);
    }

    private void SyncSeriesCursor(string seriesId)
    {
        IList<BackgroundSeriesEntry> entries = AvailableEntries;
        int seriesIndex = -1;
        for (int i = 0; i < entries.Count; i++)
        {
            if (string.Equals(entries[i].Id, seriesId, StringComparison.Ordinal))
            {
                seriesIndex = i;
                break;
            }
        }

        if (seriesIndex < 0)
        {
            throw new InvalidOperationException($"Displayed series '{seriesId}' is not in the available selector entries.");
        }

        _owner.MainMenuBgIndex = _owner.OrdinaryMainMenuEntryCount + seriesIndex;
    }

    private void ApplySeriesLabel()
    {
        if (_menu == null || _menu.backgroundLabel == null)
        {
            return;
        }

        BackgroundSeriesEntry entry = FindEntry(State.EffectiveSeriesId);
        if (entry != null)
        {
            _menu.backgroundLabel.text = entry.DisplayName;
        }
    }

    private BackgroundSeriesEntry FindEntry(string seriesId)
    {
        if (seriesId == null)
        {
            return null;
        }

        foreach (BackgroundSeriesEntry entry in AvailableEntries)
        {
            if (string.Equals(entry.Id, seriesId, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    private void ApplyOrdinaryPresentation()
    {
        if (_menu == null)
        {
            return;
        }

        // Restore is best effort: one failed native presentation call must not prevent the
        // remaining layers, native original fallback and manual selection state from recovering.
        HideAllMainMenuModsBestEffort();
        SetOrdinaryCounterpartActiveBestEffort(true);

        MainMenuBackground savedMod = FindUnlockedOrdinary(_ordinaryBackgroundName);
        if (savedMod == null)
        {
            ApplyOriginalOrdinaryPresentation();
            return;
        }

        int index = -1;
        IList<MainMenuBackground> unlocked = _owner.UnlockedMainMenuBackgrounds;
        for (int i = 0; i < unlocked.Count; i++)
        {
            if (ReferenceEquals(unlocked[i], savedMod))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            ApplyOriginalOrdinaryPresentation();
            return;
        }

        _owner.MainMenuBgIndex = index + 4;
        if (savedMod.info.disablesVanillaCounterpart)
        {
            SetOrdinaryCounterpartActiveBestEffort(false);
        }

        try
        {
            savedMod.SetActive(true);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not activate the saved mod background: {exception.Message}");
            // A mod that cannot activate must not leave its disabled vanilla counterpart hidden.
            SetOrdinaryCounterpartActiveBestEffort(true);
            ApplyOriginalOrdinaryPresentation();
            return;
        }

        ApplyOrdinaryLabel();
    }

    private void ApplyOriginalOrdinaryPresentation()
    {
        _ordinaryBackgroundName = "";
        int originalIndex = NormalizeOriginalIndex(_ordinaryVanillaIndex);
        _menu.bgIndex = originalIndex;
        _owner.MainMenuBgIndex = originalIndex;
        try
        {
            _menu.SetBackgroundSpriteAndAnimation();
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not apply the original background: {exception.Message}");
        }

        ApplyOrdinaryLabel();
    }

    private void HideAllMainMenuModsBestEffort()
    {
        foreach (MainMenuBackground background in BackgroundRegister.MainMenuBackgrounds)
        {
            try
            {
                background.SetActive(false);
            }
            catch (Exception exception)
            {
                _diagnostics.Error($"Background series ordinary restore could not hide a mod background: {exception.Message}");
            }
        }
    }

    private void SetOrdinaryCounterpartActiveBestEffort(bool active)
    {
        try
        {
            PatchController.SetVanillaCounterpartActive<MainMenuBackground>(active);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not update the native background layer: {exception.Message}");
        }
    }

    private void ApplyOrdinaryLabel()
    {
        if (_menu == null || _menu.backgroundLabel == null)
        {
            return;
        }

        try
        {
            int cursor = _owner.MainMenuBgIndex;
            int ordinaryCount = _owner.OrdinaryMainMenuEntryCount;
            if (cursor >= 4 && cursor < ordinaryCount)
            {
                _menu.backgroundLabel.text = _owner.UnlockedMainMenuBackgrounds[cursor - 4].ColoredLocalizedName;
            }
            else
            {
                _menu.UpdateBackgroundLabelText();
            }
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not update the menu label: {exception.Message}");
        }
    }

    private MainMenuBackground FindUnlockedOrdinary(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        foreach (MainMenuBackground background in _owner.UnlockedMainMenuBackgrounds)
        {
            if (background.info != null && string.Equals(background.info.name, name, StringComparison.Ordinal))
            {
                return background;
            }
        }

        return null;
    }

    private static void HideAllMainMenuMods()
    {
        foreach (MainMenuBackground background in BackgroundRegister.MainMenuBackgrounds)
        {
            background.SetActive(false);
        }
    }

    private static int NormalizeOriginalIndex(int index)
    {
        int normalized = index % 4;
        return normalized < 0 ? normalized + 4 : normalized;
    }
}

/// <summary>Bridges Unity activation and destruction callbacks to the menu series controller.</summary>
internal sealed class MainMenuSeriesVisibilityWatcher : MonoBehaviour
{
    internal MainMenuBackgroundSeriesController Controller;

    private void OnEnable()
    {
        Controller?.OnWatcherEnabled(this);
    }

    private void OnDisable()
    {
        Controller?.OnWatcherDisabled(this);
    }

    private void OnDestroy()
    {
        Controller?.OnWatcherDestroyed(this);
    }
}
