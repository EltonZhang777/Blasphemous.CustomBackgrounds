using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Patches;
using Blasphemous.CustomBackgrounds.Persistence;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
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
    private readonly GameScreenBackgroundSeriesIntegration _screenPresentation;
    private readonly NativeBackgroundIndexGuard _nativeIndexGuard = new();
    private readonly MainMenuOrdinarySelectionState _ordinarySelection;
    private readonly MainMenuOrdinaryNavigator _ordinaryNavigator;
    private readonly MainMenuBackRecovery _backRecovery;
    private readonly LoadingPresentationDeferral _loadingPresentation = new();
    private NewMainMenu _menu;
    private MainMenuSeriesVisibilityWatcher _watcher;
    private LoadingScreenLifetimeWatcher _loadingWatcher;
    private GameObject _loadingScreen;
    private bool _visible;
    private bool _loadingVisible;
    private bool _managedLoadingDisplayed;
    private bool _shutDown;
    private bool _loadingWatcherUnavailableReported;
    private int _ordinaryRestoreSuppressionDepth;
    private bool _ordinaryOnlyAfterBack;

    internal MainMenuBackgroundSeriesController(CustomBackgrounds owner)
    {
        _owner = owner;
        _ordinarySelection = new MainMenuOrdinarySelectionState(_nativeIndexGuard);
        _ordinaryNavigator = new MainMenuOrdinaryNavigator(_ordinarySelection);
        _backRecovery = new MainMenuBackRecovery(_ordinarySelection);
        _diagnostics = new MainMenuSeriesDiagnostics();
        string configJson = JsonConvert.SerializeObject(new
        {
            fadeDuration = owner.config?.fadeDuration,
            series = owner.config?.series,
            selections = owner.config?.selections
        });
        _runtime = new BackgroundSeriesRuntime(
            BackgroundRegister.SealRegisteredSeries(),
            configJson,
            new MainMenuSeriesClock(),
            new MainMenuSeriesRandom(),
            this,
            new GameBackgroundSeriesCatalog(),
            _diagnostics,
            new GlobalSaveBackgroundSeriesStore(owner));
        _screenPresentation = new GameScreenBackgroundSeriesIntegration(_runtime, _diagnostics);
    }

    internal BackgroundSeriesState GetState(DisplayPosition position)
    {
        return _runtime.GetState(position);
    }

    internal IList<BackgroundSeriesEntry> GetAvailableEntries(DisplayPosition position)
    {
        return _runtime.GetAvailableSeriesEntries(position);
    }

    internal BackgroundSeriesState State => GetState(DisplayPosition.MainMenu);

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
        CalibrateOrdinarySelection(menu);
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
        // The game keeps its main-menu object while a game level is loaded. Only hide the
        // presentation here; retaining the binding lets the watcher's next OnEnable reopen this
        // position, redraw a persisted series, and keep selector navigation working without
        // another NewMainMenu.Awake. Destruction or a new Awake replaces the binding explicitly.
        HideManagedPresentation();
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
            if (_loadingVisible
                && _managedLoadingDisplayed
                && !_runtime.GetState(DisplayPosition.Loading).Active)
            {
                ApplyOrdinaryLoadingPresentation();
            }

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

        bool restoreLoading = _loadingVisible;
        _shutDown = true;
        _visible = false;
        _loadingVisible = false;
        _managedLoadingDisplayed = false;
        _loadingPresentation.Cancel();
        ReleaseLoadingWatcher();
        _screenPresentation.Shutdown();
        // Unity may be destroying the native hierarchy already. The runtime still ends every
        // managed lifetime. Its main-menu RestoreOrdinary output must not touch native menu
        // objects here, but a loading background that was owning the screen is handed back to
        // ordinary behavior explicitly and best-effort before the plugin detaches.
        WithoutOrdinaryRestore(() => _runtime.Shutdown());
        if (restoreLoading)
        {
            try
            {
                ApplyOrdinaryLoadingPresentation();
            }
            catch (Exception exception)
            {
                _diagnostics.Error($"Background series could not restore ordinary loading visuals during teardown: {exception.Message}");
            }
        }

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
        bool accepted = TrySetBackgroundSeries(DisplayPosition.MainMenu, seriesId);
        return accepted && _visible && State.Active;
    }

    internal bool TrySetBackgroundSeries(DisplayPosition position, string seriesId)
    {
        if (position == DisplayPosition.MainMenu)
        {
            return TrySetMainMenuSeries(seriesId);
        }

        return _runtime.TrySetSeries(position, seriesId);
    }

    internal bool ClearBackgroundSeries(DisplayPosition position)
    {
        return _runtime.ClearSeries(position);
    }

    private bool TrySetMainMenuSeries(string seriesId)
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
        if (!_visible)
        {
            return true;
        }

        if (!state.Active)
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

    /// <summary>
    /// Begins one real loading-screen appearance before the native ShowLoad body runs. Drawing is
    /// deliberately deferred until <see cref="OnLoadingAfterNativeShow"/>: while the container is
    /// inactive, attaching a mod layer through active-scene lookup would fail and consume the arm.
    /// </summary>
    internal void OnLoadingShown(UIController ui)
    {
        if (_shutDown)
        {
            return;
        }

        EnsureLoadingWatcher(ui);
        _loadingVisible = true;
        _loadingPresentation.BeginShow();
    }

    /// <summary>
    /// Draws once after the native ShowLoad body has made the loading container active, or installs
    /// legacy ordinary loading presentation when no managed candidate could be shown.
    /// </summary>
    internal void OnLoadingAfterNativeShow()
    {
        if (_shutDown || !_loadingVisible)
        {
            return;
        }

        _loadingPresentation.CompleteAfterNativeShow(
            () => _runtime.OnPositionShown(DisplayPosition.Loading),
            () =>
            {
                if (!_shutDown && _loadingVisible)
                {
                    ApplyOrdinaryLoadingPresentation();
                }
            },
            exception => _diagnostics.Error($"Background series could not begin loading presentation: {exception.Message}"),
            exception =>
            {
                _diagnostics.Error($"Background series could not install ordinary loading presentation after the native show: {exception.Message}");
            });
    }

    /// <summary>Ends the loading appearance and releases managed ownership without repainting hidden UI.</summary>
    internal void OnLoadingHidden()
    {
        _loadingVisible = false;
        _managedLoadingDisplayed = false;
        _loadingPresentation.Cancel();
        try
        {
            _runtime.OnPositionHidden(DisplayPosition.Loading);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not end loading presentation: {exception.Message}");
        }
    }

    internal void OnLoadingWatcherDisabled(LoadingScreenLifetimeWatcher watcher)
    {
        if (!ReferenceEquals(watcher, _loadingWatcher))
        {
            return;
        }

        ForgetLoadingPresentation();
    }

    internal void OnLoadingWatcherDestroyed(LoadingScreenLifetimeWatcher watcher)
    {
        if (!ReferenceEquals(watcher, _loadingWatcher))
        {
            return;
        }

        _loadingWatcher = null;
        _loadingScreen = null;
        ForgetLoadingPresentation();
    }

    internal long OnDeathShown(UIController ui)
    {
        return _shutDown ? 0 : _screenPresentation.BeginDeath(ui);
    }

    internal void OnDeathCompleted(long appearance)
    {
        if (_shutDown)
        {
            return;
        }

        _screenPresentation.CompleteDeath(appearance);
    }

    internal void OnDeathAborted(long appearance)
    {
        if (_shutDown)
        {
            return;
        }

        _screenPresentation.AbortDeath(appearance);
    }

    internal long OnVictoryShown(UIController ui, UIController.FullMensages message)
    {
        return _shutDown ? 0 : _screenPresentation.BeginVictory(ui, message);
    }

    internal void OnVictoryCompleted(long appearance)
    {
        if (_shutDown)
        {
            return;
        }

        _screenPresentation.CompleteVictory(appearance);
    }

    internal void OnVictoryAborted(long appearance)
    {
        if (_shutDown)
        {
            return;
        }

        _screenPresentation.AbortVictory(appearance);
    }

    private void ForgetLoadingPresentation()
    {
        _loadingVisible = false;
        _managedLoadingDisplayed = false;
        _loadingPresentation.Cancel();
        if (_shutDown)
        {
            return;
        }

        try
        {
            // Do not repaint a loading hierarchy that is being disabled or destroyed. The
            // adapter's hidden path only releases runtime ownership and reusable draw memory.
            _runtime.OnPositionHidden(DisplayPosition.Loading);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not release a concealed or destroyed loading screen: {exception.Message}");
        }
    }

    private void EnsureLoadingWatcher(UIController ui)
    {
        GameObject root = ResolveLoadingRoot(ui);
        if (root == null)
        {
            if (!_loadingWatcherUnavailableReported)
            {
                _loadingWatcherUnavailableReported = true;
                _diagnostics.Warn("Background series could not locate the native loading screen root for lifetime observation.");
            }

            return;
        }

        if (_loadingWatcher != null && ReferenceEquals(root, _loadingScreen))
        {
            return;
        }

        ReleaseLoadingWatcher();
        _loadingScreen = root;
        _loadingWatcher = root.AddComponent<LoadingScreenLifetimeWatcher>();
        _loadingWatcher.Controller = this;
    }

    private void ReleaseLoadingWatcher()
    {
        LoadingScreenLifetimeWatcher watcher = _loadingWatcher;
        _loadingWatcher = null;
        _loadingScreen = null;
        if (watcher == null)
        {
            return;
        }

        watcher.Controller = null;
        UnityEngine.Object.Destroy(watcher);
    }

    private GameObject ResolveLoadingRoot(UIController ui)
    {
        if (ui == null)
        {
            return null;
        }

        try
        {
            Transform root = LoadingScreenHierarchy.ResolveContainer(
                path => ui.transform.Find(path),
                path =>
                {
                    GameObject found = GameObject.Find(path);
                    return found == null ? null : found.transform;
                });
            return root == null ? null : root.gameObject;
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not locate the native loading hierarchy: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// Native Back exits background choosing and returns to ordinary cycling. Its first subsequent
    /// ordinary move therefore walks originals/mods without entering an appended managed series.
    /// Reopening the chooser or completing that first ordinary move restores the full selector.
    /// The patched native move never runs: its relative index arithmetic starts from the native
    /// original rather than the owner's remembered mod or stale post-Back cursor. Ordinary
    /// presentation is drawn here; entering a series keeps its existing managed runtime path.
    /// </summary>
    internal int SelectorSeriesEntryCount => _ordinaryOnlyAfterBack ? 0 : AvailableEntryCount;

    internal bool NavigateOrdinaryFromSelector(MainMenuSelectorMove move, string soundOnMove)
    {
        bool applied = _ordinaryNavigator.ApplyOrdinaryMove(
            move,
            GetUnlockedOrdinaryModNames(),
            PrepareOrdinaryMovePreference,
            () =>
            {
                if (!string.IsNullOrEmpty(soundOnMove))
                {
                    Core.Audio.PlayOneShot(soundOnMove, default);
                }
            },
            _ =>
            {
                ApplyOrdinaryPresentation();
                return _ordinarySelection.OrdinaryModName;
            },
            _diagnostics.Error);
        if (applied)
        {
            _ordinaryOnlyAfterBack = false;
        }

        return applied;
    }

    internal void ReportSelectorInputFailure(Exception exception)
    {
        _diagnostics.Error($"Background series could not complete selector input: {exception?.Message}");
    }

    internal void OnChooseBackgroundOpened()
    {
        _ordinaryOnlyAfterBack = false;
    }

    /// <summary>
    /// Native Back reloads the ordinary original from app settings and repaints it, then restores
    /// the menu state. Adopt that ordinary baseline, then re-emit only the already displayed
    /// candidate without a new random draw, progress or persistence change.
    /// </summary>
    internal bool OnNativeBackCompleted(NewMainMenu menu)
    {
        if (_shutDown || menu == null || !ReferenceEquals(menu, _menu))
        {
            return false;
        }

        if (!_ordinarySelection.IsCalibrated)
        {
            return false;
        }

        try
        {
            MainMenuBackResult result = _backRecovery.Complete(
                menu.bgIndex,
                GetUnlockedOrdinaryModNames(),
                () => _runtime.ReapplyCurrentPresentationDetailed(DisplayPosition.MainMenu),
                () => _diagnostics.Error($"Native BACK left invalid ordinary background index '{menu.bgIndex}'; the remembered ordinary original remains unchanged."),
                () =>
                {
                    BackgroundSeriesState state = State;
                    if (state.Active && state.EffectiveSeriesId != null)
                    {
                        SyncSeriesCursor(state.EffectiveSeriesId);
                        ApplySeriesLabel();
                    }
                },
                originalIndex => _owner.MainMenuBgIndex = originalIndex,
                ApplyOrdinaryPresentation);
            _ordinaryOnlyAfterBack = result != MainMenuBackResult.ManagedSeriesReplayed;
            return result == MainMenuBackResult.ManagedSeriesReplayed;
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not repair presentation after native BACK: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Native ShowMenu repaints the native ordinary layer after SetState(MENU). Re-emit only the
    /// runtime's displayed candidate after that repaint so every managed branch stays visible.
    /// </summary>
    internal bool OnNativeMenuShown(NewMainMenu menu)
    {
        if (_shutDown || menu == null || !ReferenceEquals(menu, _menu))
        {
            return false;
        }

        AdoptNativeOrdinaryBaseline(menu, "ShowMenu");
        if (_nativeIndexGuard.IsInitialized)
        {
            _nativeIndexGuard.EnsureOrdinary(index => menu.bgIndex = index);
        }

        return ReapplyManagedPresentation(menu);
    }

    private bool ReapplyManagedPresentation(NewMainMenu menu)
    {
        if (_shutDown
            || !ReferenceEquals(menu, _menu)
            || !_visible
            || _ordinaryRestoreSuppressionDepth > 0)
        {
            return false;
        }

        return _runtime.ReapplyCurrentPresentation(DisplayPosition.MainMenu);
    }

    /// <summary>
    /// A previous ordinary cursor is only a highlight when entering a series, not a newly completed
    /// original choice. Preserve the remembered mod preference and native original baseline.
    /// </summary>
    internal bool RememberOrdinaryBeforeSeries(int previousOrdinaryCursor)
    {
        IList<string> unlockedModNames = GetUnlockedOrdinaryModNames();
        string rememberedModName = _ordinarySelection.DescribeRememberedOrdinaryBeforeSeries(
            previousOrdinaryCursor,
            unlockedModNames);
        if (!TryPersistOrdinaryPreference(rememberedModName))
        {
            return false;
        }

        _ordinarySelection.RememberOrdinaryBeforeSeries(previousOrdinaryCursor, unlockedModNames);
        return true;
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

        if (instruction.Position == DisplayPosition.Loading)
        {
            ApplyLoading(instruction);
            return;
        }

        if (instruction.Position == DisplayPosition.Death || instruction.Position == DisplayPosition.Victory)
        {
            _screenPresentation.Apply(instruction);
            return;
        }

        if (instruction.Position != DisplayPosition.MainMenu)
        {
            throw new NotSupportedException($"No production presentation adapter is installed for {instruction.Position}.");
        }

        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            if (_ordinaryRestoreSuppressionDepth == 0 && _visible && !_shutDown)
            {
                ApplyOrdinaryPresentation();
            }

            return;
        }

        if (instruction.Action != BackgroundSeriesDisplayAction.ShowDirect
            || _menu == null
            || !_visible
            || _shutDown
            || _ordinaryRestoreSuppressionDepth > 0)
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

    private void ApplyLoading(BackgroundSeriesDisplayInstruction instruction)
    {
        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            _managedLoadingDisplayed = false;
            if (!_shutDown && _loadingVisible)
            {
                ApplyOrdinaryLoadingPresentation();
            }

            return;
        }

        if (instruction.Action != BackgroundSeriesDisplayAction.ShowDirect
            || !_loadingVisible
            || _shutDown)
        {
            throw new InvalidOperationException("A direct series presentation requires a visible loading screen.");
        }

        if (instruction.IsOriginal)
        {
            if (!string.Equals(instruction.CandidateId, BackgroundCandidateIds.VanillaLoading, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"'{instruction.CandidateId}' is not the loading-screen original.");
            }

            HideAllLoadingMods();
            PatchController.SetVanillaCounterpartActive<LoadingBackground>(true);
            _managedLoadingDisplayed = true;
            return;
        }

        LoadingBackground target = null;
        foreach (LoadingBackground background in BackgroundRegister.LoadingBackgrounds)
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
            throw new InvalidOperationException($"Registered loading background '{instruction.CandidateId}' is not available for direct presentation.");
        }

        HideAllLoadingMods();
        PatchController.SetVanillaCounterpartActive<LoadingBackground>(!target.info.disablesVanillaCounterpart);
        target.SetActive(true);
        _managedLoadingDisplayed = true;
    }

    private void ApplyOrdinaryLoadingPresentation()
    {
        bool successfullyActivatedDisabler = false;
        try
        {
            bool suppressNative = false;
            List<LoadingBackground> active = new();
            foreach (LoadingBackground background in BackgroundRegister.LoadingBackgrounds)
            {
                if (background == null || background.info == null)
                {
                    continue;
                }

                try
                {
                    background.SetActive(false);
                }
                catch (Exception exception)
                {
                    _diagnostics.Error($"Background series ordinary loading restore could not hide a mod background: {exception.Message}");
                }

                bool conditionallyActive = false;
                try
                {
                    conditionallyActive = background.isUnlocked && Core.Events.GetFlag(background.info.activeFlag);
                }
                catch (Exception exception)
                {
                    _diagnostics.Error($"Background series ordinary loading restore could not read a conditional background flag: {exception.Message}");
                }

                if (conditionallyActive)
                {
                    active.Add(background);
                    suppressNative |= background.info.disablesVanillaCounterpart;
                }
            }

            TrySetLoadingVanillaCounterpart(true);
            if (active.Count > 1)
            {
                _diagnostics.Warn("More than one LoadingBackgrounds are active simultaneously!");
            }

            if (suppressNative)
            {
                TrySetLoadingVanillaCounterpart(false);
            }

            foreach (LoadingBackground background in active)
            {
                try
                {
                    background.SetActive(true);
                    successfullyActivatedDisabler |= background.info.disablesVanillaCounterpart;
                }
                catch (Exception exception)
                {
                    _diagnostics.Error($"Background series ordinary loading restore could not activate a conditional mod background: {exception.Message}");
                    try
                    {
                        background.SetActive(false);
                    }
                    catch (Exception rollbackException)
                    {
                        _diagnostics.Error($"Background series ordinary loading restore could not roll back a partially activated conditional background: {rollbackException.Message}");
                    }
                }
            }
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not complete ordinary loading restoration: {exception.Message}");
        }
        finally
        {
            // Native must remain available unless an ordinary disabling layer actually became active.
            TrySetLoadingVanillaCounterpart(!successfullyActivatedDisabler);
            _managedLoadingDisplayed = false;
        }
    }

    private void TrySetLoadingVanillaCounterpart(bool active)
    {
        try
        {
            PatchController.SetVanillaCounterpartActive<LoadingBackground>(active);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series could not update the native loading background layer: {exception.Message}");
        }
    }

    private static void HideAllLoadingMods()
    {
        foreach (LoadingBackground background in BackgroundRegister.LoadingBackgrounds)
        {
            if (background != null)
            {
                background.SetActive(false);
            }
        }
    }

    private void EnsureVisible()
    {
        if (_shutDown || _menu == null || _visible)
        {
            return;
        }

        // Already-visible menus are idempotent. In particular, native Back calls SetState(MENU)
        // between reloading appsettings and returning to its caller. Restoring ordinary visuals
        // from that intermediate notification would overwrite the freshly reloaded native index
        // before OnNativeBackCompleted can adopt it. Native ShowMenu likewise finishes with an
        // explicit repaint and its own postfix; redundant enable/state notifications must not
        // redraw an already visible managed presentation.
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
        // Hiding, fading out, leaving and destroying the menu never repaint native layers. They
        // may already be inactive or partially torn down. Suppress the runtime's restore output
        // while still ending managed ownership and retaining reusable anti-repeat memory.
        WithoutOrdinaryRestore(() => _runtime.OnPositionHidden(DisplayPosition.MainMenu));
    }

    private void WithoutOrdinaryRestore(Action action)
    {
        _ordinaryRestoreSuppressionDepth++;
        try
        {
            action();
        }
        finally
        {
            _ordinaryRestoreSuppressionDepth--;
        }
    }

    private T WithoutOrdinaryRestore<T>(Func<T> action)
    {
        _ordinaryRestoreSuppressionDepth++;
        try
        {
            return action();
        }
        finally
        {
            _ordinaryRestoreSuppressionDepth--;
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

    private void CalibrateOrdinarySelection(NewMainMenu menu)
    {
        _ordinaryOnlyAfterBack = false;
        IList<string> unlockedModNames = GetUnlockedOrdinaryModNames();
        string savedName = _owner.globalSaveData?.currentModMainMenuBg ?? "";
        _owner.MainMenuBgIndex = _ordinarySelection.CalibrateFromNative(menu.bgIndex, unlockedModNames, savedName);
    }

    private IList<string> GetUnlockedOrdinaryModNames()
    {
        List<string> names = new();
        IList<MainMenuBackground> unlocked = _owner.UnlockedMainMenuBackgrounds;
        for (int i = 0; i < unlocked.Count; i++)
        {
            MainMenuBackground background = unlocked[i];
            // Preserve list positions: the owner's ordinary mod cursor is four plus this index.
            names.Add(background?.info?.name ?? "");
        }

        return names;
    }

    private void AdoptNativeOrdinaryBaseline(NewMainMenu menu, string source)
    {
        if (!_ordinarySelection.IsCalibrated || menu == null)
        {
            return;
        }

        if (!_ordinarySelection.TryAdoptNativeOrdinaryBaseline(menu.bgIndex))
        {
            _diagnostics.Error($"Native {source} left invalid ordinary background index '{menu.bgIndex}'; the remembered ordinary original remains unchanged.");
        }
    }

    private bool TryPersistOrdinaryPreference(string rememberedModName)
    {
        GlobalSaveData global = _owner.globalSaveData;
        if (global == null)
        {
            _diagnostics.Error("Background series could not persist the ordinary preference because global save data is unavailable.");
            return false;
        }

        string previous = global.currentModMainMenuBg ?? "";
        if (string.Equals(previous, rememberedModName, StringComparison.Ordinal))
        {
            return true;
        }

        global.currentModMainMenuBg = rememberedModName;
        try
        {
            _owner.SaveGlobalSave();
            return true;
        }
        catch (Exception exception)
        {
            global.currentModMainMenuBg = previous;
            _diagnostics.Error($"Background series could not persist ordinary preference '{rememberedModName}': {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// Stage-persists the ordinary target before the navigator commits or presents it. Without a
    /// remembered series this is one legacy write (skipped when the value is unchanged). Ending a
    /// remembered series is batched into the runtime's single successful ClearSeries write: the
    /// staged legacy value is already on the shared global object, so the snapshot written to disk
    /// contains both ordinary fields. Any failure restores the shared legacy field and leaves the
    /// runtime series active, so neither visible state nor persisted ownership changes.
    /// </summary>
    private bool PrepareOrdinaryMovePreference(string rememberedModName)
    {
        GlobalSaveData global = _owner.globalSaveData;
        if (global == null)
        {
            _diagnostics.Error("Background series could not persist the ordinary preference because global save data is unavailable.");
            return false;
        }

        string previous = global.currentModMainMenuBg ?? "";
        bool endsRememberedSeries = HasRememberedSeries;
        if (!endsRememberedSeries && string.Equals(previous, rememberedModName, StringComparison.Ordinal))
        {
            return true;
        }

        global.currentModMainMenuBg = rememberedModName;
        try
        {
            if (endsRememberedSeries)
            {
                // The runtime emit would repaint the old ordinary choice before the navigator has
                // committed its target. Suppress only that emit; state and the batched save succeed
                // or roll back atomically before the target is presented below.
                if (!WithoutOrdinaryRestore(() => _runtime.ClearSeries(DisplayPosition.MainMenu)))
                {
                    global.currentModMainMenuBg = previous;
                    return false;
                }
            }
            else
            {
                _owner.SaveGlobalSave();
            }

            return true;
        }
        catch (Exception exception)
        {
            global.currentModMainMenuBg = previous;
            _diagnostics.Error($"Background series could not persist ordinary preference '{rememberedModName}': {exception.Message}");
            return false;
        }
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
        PatchController.SetMainMenuCounterpartActive(menu, true);
        _nativeIndexGuard.DrawOriginalCandidate(
            originalIndex,
            index => menu.bgIndex = index,
            () => NewMainMenuNativeAccess.SetBackgroundSpriteAndAnimation(menu));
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
        _nativeIndexGuard.EnsureOrdinary(index => menu.bgIndex = index);
        PatchController.SetMainMenuCounterpartActive(menu, !target.info.disablesVanillaCounterpart);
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
        Text label = _menu == null ? null : NewMainMenuNativeAccess.GetBackgroundLabel(_menu);
        if (label == null)
        {
            return;
        }

        BackgroundSeriesEntry entry = FindEntry(State.EffectiveSeriesId);
        if (entry != null)
        {
            label.text = entry.DisplayName;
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

        MainMenuBackground savedMod = FindUnlockedOrdinary(_ordinarySelection.OrdinaryModName);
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

        RefreshNativeOrdinaryBackingBestEffort();
        ApplyOrdinaryLabel();
    }

    private void RefreshNativeOrdinaryBackingBestEffort()
    {
        if (_menu == null)
        {
            return;
        }

        try
        {
            _nativeIndexGuard.EnsureOrdinary(index => _menu.bgIndex = index);
            NewMainMenuNativeAccess.SetBackgroundSpriteAndAnimation(_menu);
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not repaint the native backing: {exception.Message}");
        }
    }

    private void ApplyOriginalOrdinaryPresentation()
    {
        _ordinarySelection.ForgetOrdinaryMod();
        int originalIndex = _nativeIndexGuard.OrdinaryIndex;
        _nativeIndexGuard.EnsureOrdinary(index => _menu.bgIndex = index);
        _owner.MainMenuBgIndex = originalIndex;
        try
        {
            NewMainMenuNativeAccess.SetBackgroundSpriteAndAnimation(_menu);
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
            if (_menu != null)
            {
                PatchController.SetMainMenuCounterpartActive(_menu, active);
            }
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Background series ordinary restore could not update the native background layer: {exception.Message}");
        }
    }

    private void ApplyOrdinaryLabel()
    {
        Text label = _menu == null ? null : NewMainMenuNativeAccess.GetBackgroundLabel(_menu);
        if (label == null)
        {
            return;
        }

        try
        {
            int cursor = _owner.MainMenuBgIndex;
            int ordinaryCount = _owner.OrdinaryMainMenuEntryCount;
            if (cursor >= 4 && cursor < ordinaryCount)
            {
                label.text = _owner.UnlockedMainMenuBackgrounds[cursor - 4].ColoredLocalizedName;
            }
            else
            {
                NewMainMenuNativeAccess.UpdateBackgroundLabelText(_menu);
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

/// <summary>
/// Observes the loading-screen container (the GameObject that hosts the native background Image
/// and mod layers). Concealing or destroying that hierarchy without a matching ShowLoad(false)
/// call must release runtime ownership just as an explicit native hide does. Presentation changes
/// only the native Image, never this GameObject's active state.
/// </summary>
internal sealed class LoadingScreenLifetimeWatcher : MonoBehaviour
{
    internal MainMenuBackgroundSeriesController Controller;

    private void OnDisable()
    {
        Controller?.OnLoadingWatcherDisabled(this);
    }

    private void OnDestroy()
    {
        Controller?.OnLoadingWatcherDestroyed(this);
    }
}
