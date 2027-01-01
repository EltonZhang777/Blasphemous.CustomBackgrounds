using Blasphemous.CheatConsole;
using Blasphemous.CustomBackgrounds.Commands;
using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Components.Map;
using Blasphemous.CustomBackgrounds.Events;
using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.CustomBackgrounds.MainMenu;
using Blasphemous.CustomBackgrounds.Persistence;
using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using Blasphemous.ModdingAPI.Helpers;
using Blasphemous.ModdingAPI.Persistence;
using Framework.Managers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GlobalSaveData = Blasphemous.CustomBackgrounds.Persistence.GlobalSaveData;
using SlotSaveData = Blasphemous.CustomBackgrounds.Persistence.SlotSaveData;

namespace Blasphemous.CustomBackgrounds;

/// <summary>
/// Master class for CustomBackgrounds mod
/// </summary>
public class CustomBackgrounds : BlasMod, ISlotPersistentMod<SlotSaveData>
{
    internal Config config;
    internal GlobalSaveData globalSaveData = new();
    internal MainMenuBackgroundSeriesController MainMenuSeries { get; private set; }
    private int _mainMenuBgIndex;
    private static readonly string _saveFileName = @"BackgroundSaveData.json";

    internal EventHandler EventHandler { get; } = new();
    internal List<BaseBackground> UnlockedBackgrounds => BackgroundRegister.Backgrounds.SelectUnlocked(true).ToList();
    internal List<MainMenuBackground> UnlockedMainMenuBackgrounds => BackgroundRegister.MainMenuBackgrounds.SelectUnlocked(true).ToList();
    internal int MainMenuBgIndex
    {
        get => _mainMenuBgIndex;
        set
        {
            int numTotalBackgrounds = TotalMainMenuEntryCount;
            if (value < 0)
            {
                do
                {
                    value += numTotalBackgrounds;
                } while (value < 0);
            }
            else if (value >= numTotalBackgrounds)
            {
                do
                {
                    value -= numTotalBackgrounds;
                } while (value >= numTotalBackgrounds);
            }

            _mainMenuBgIndex = value;
        }
    }
    internal int ModMainMenuBgIndex
    {
        get
        {
            if (!IsDisplayingModMainMenuBg)
                throw new System.Exception($"Failed attempt to call mod background by index when displaying vanilla background!");

            return MainMenuBgIndex - 4;
        }
    }
    internal bool IsDisplayingModMainMenuBg
    {
        get
        {
            return MainMenuBgIndex >= 4 && MainMenuBgIndex < OrdinaryMainMenuEntryCount;
        }
    }
    internal bool IsDisplayingVanillaMainMenuBg
    {
        get => MainMenuBgIndex >= 0 && MainMenuBgIndex <= 3;
    }
    internal int OrdinaryMainMenuEntryCount => UnlockedMainMenuBackgrounds.Count + 4;
    internal int TotalMainMenuEntryCount => OrdinaryMainMenuEntryCount + (MainMenuSeries?.AvailableEntryCount ?? 0);

    /// <summary>The public, read-only state of the main menu's managed background series.</summary>
    public BackgroundSeriesState MainMenuSeriesState =>
        GetBackgroundSeriesState(DisplayPosition.MainMenu);

    /// <summary>
    /// Returns the available main-menu series in selector order: built-ins, then registered,
    /// then player-defined series. This is a read-only query and never draws or selects one.
    /// </summary>
    public IList<BackgroundSeriesEntry> GetAvailableMainMenuSeriesEntries()
    {
        return GetAvailableBackgroundSeriesEntries(DisplayPosition.MainMenu);
    }

    /// <summary>
    /// Returns the current selection and presentation snapshot for one display position. Querying
    /// never selects, draws, or changes persisted state.
    /// </summary>
    public BackgroundSeriesState GetBackgroundSeriesState(DisplayPosition position)
    {
        ValidatePosition(position);
        return MainMenuSeries?.GetState(position)
            ?? new BackgroundSeriesState(position, null, false, false, null);
    }

    /// <summary>
    /// Returns the series currently offered at a position in deterministic selector order. This
    /// query never draws or selects a series.
    /// </summary>
    public IList<BackgroundSeriesEntry> GetAvailableBackgroundSeriesEntries(DisplayPosition position)
    {
        ValidatePosition(position);
        return MainMenuSeries?.GetAvailableEntries(position)
            ?? (IList<BackgroundSeriesEntry>)new List<BackgroundSeriesEntry>();
    }

    /// <summary>
    /// Selects a defined, currently usable series by stable identifier. Success updates the single
    /// persisted and displayed choice for the position; rejection leaves both unchanged.
    /// </summary>
    /// <remarks>
    /// This updates only the managed series selection record. It never rewrites the player's
    /// authored background-series configuration document.
    /// </remarks>
    public bool TrySetBackgroundSeries(DisplayPosition position, string seriesId)
    {
        ValidatePosition(position);
        return MainMenuSeries != null && MainMenuSeries.TrySetBackgroundSeries(position, seriesId);
    }

    /// <summary>
    /// Explicitly returns a position to ordinary behavior and persists that newest choice.
    /// Clearing an already ordinary position is accepted without changing its visuals.
    /// </summary>
    /// <remarks>
    /// This updates only the managed series selection record. It never rewrites the player's
    /// authored background-series configuration document.
    /// </remarks>
    public bool ClearBackgroundSeries(DisplayPosition position)
    {
        ValidatePosition(position);
        return MainMenuSeries != null && MainMenuSeries.ClearBackgroundSeries(position);
    }

    private static void ValidatePosition(DisplayPosition position)
    {
        if (!System.Enum.IsDefined(typeof(DisplayPosition), position))
        {
            throw new System.ArgumentOutOfRangeException(nameof(position));
        }
    }

    internal CustomBackgrounds() : base(ModInfo.MOD_ID, ModInfo.MOD_NAME, ModInfo.MOD_AUTHOR, ModInfo.MOD_VERSION) { }

    protected override void OnInitialize()
    {
        // initialize config
        config = ConfigHandler.Load<Config>();
        LocalizationHandler.RegisterDefaultLanguage("en");
    }

    protected override void OnRegisterServices(ModServiceProvider provider)
    {
        provider.RegisterCommand(new MapMarkCommand());
        provider.RegisterCommand(new MapMarkCommand());

#if DEBUG
        provider.RegisterBackground(new MainMenuBackground(FileHandler, "test_background_static.json"));
        provider.RegisterBackground(new MainMenuBackground(FileHandler, "test_background_animated.json"));
        provider.RegisterBackground(new DeathBackground(FileHandler, "test_death.json"));
        provider.RegisterBackground(new ArcadeDeathBackground(FileHandler, "test_death_demake.json"));
        provider.RegisterBackground(new LoadingBackground(FileHandler, "test_loading.json"));
        provider.RegisterBackground(new VictoryBackground(FileHandler, "test_victory_regular_boss.json"));
        provider.RegisterBackground(new VictoryBackground(FileHandler, "test_victory_final_boss.json"));
        provider.RegisterBackground(new ArcadeIntroBackground(FileHandler, "test_minigame_intro.json"));

        provider.RegisterMapMark(new ModMapMark(FileHandler, "test_mod_map_mark.json"));
#endif
    }

    protected override void OnAllInitialized()
    {
        // read save data from file
        LoadGlobalSave();

        // Grant auto-acquired backgrounds before the game UI exists. Popup-enabled backgrounds
        // (such as MainMenuBackground) would call UIController.instance.ShowUnlockPopup here,
        // throw, and prevent the main-menu series runtime from being assembled.
        foreach (BaseBackground background in BackgroundRegister.Backgrounds.Where(x => x.info.acquisitionType == BaseBackgroundInfo.AcquisitionType.OnInitialize))
        {
            background.SetUnlocked(true, showPopUp: false);
        }

        SaveGlobalSave();
        MainMenuSeries = new MainMenuBackgroundSeriesController(this);
#if DEBUG
        StringBuilder sb = new();
        sb.AppendLine($"All backgrounds in register:");
        for (int i = 0; i < BackgroundRegister.Total; i++)
        {
            sb.AppendLine($"#{i}: {BackgroundRegister.AtIndex(i).info.name}");
            sb.AppendLine($"\n  [unlocked?: {BackgroundRegister.AtIndex(i).isUnlocked}]");
            sb.AppendLine($"\n  [type: {BackgroundRegister.AtIndex(i).GetType()}]");
        }
        ModLog.Info(sb);
#endif
    }

    /// <summary>Advances the series runtime and synchronizes any active managed menu presentation.</summary>
    protected override void OnUpdate()
    {
        MainMenuSeries?.Tick();
    }

    protected override void OnLevelLoaded(string oldLevel, string newLevel)
    {
        if (SceneHelper.GameSceneLoaded)
        {
            MainMenuSeries?.OnLeaveMenuScene();
            // if displaying a mod background, store the currently displayed background's name
            bool managedSeriesChoice = MainMenuSeries != null && MainMenuSeries.HasRememberedSeries;
            if (!managedSeriesChoice)
            {
                globalSaveData.currentModMainMenuBg = IsDisplayingModMainMenuBg
                    ? UnlockedMainMenuBackgrounds[ModMainMenuBgIndex].info.name
                    : "";
            }
#if DEBUG
            // set flags of debug backgrounds to true
            Core.Events.SetFlag("custom_backgrounds_mod_debug", true);
#endif
        }
        else if (SceneHelper.MenuSceneLoaded)
        {
            bool managedSeriesChoice = MainMenuSeries != null && MainMenuSeries.HasUsableRememberedSeries;
            if (!managedSeriesChoice && globalSaveData.currentIsModMainMenuBg)
            {
                // restore displayed mod background according to name (because index may be changed by newly unlocked backgrounds)
                if (!BackgroundRegister.Exists(globalSaveData.currentModMainMenuBg))
                {
                    ModLog.Warn($"Saved background does not exist! Defaulting background to `Blasphemous`.");
                    //BackgroundIndex = 0;
                }
                else
                {
                    int index = UnlockedMainMenuBackgrounds.FindIndex(x => x.info.name == globalSaveData.currentModMainMenuBg);
                    if (index < 0)
                    {
                        ModLog.Warn($"Saved background `{globalSaveData.currentModMainMenuBg}` is not unlocked! Using ordinary behavior.");
                    }
                    else
                    {
                        if (IsDisplayingModMainMenuBg)
                        {
                            UnlockedMainMenuBackgrounds[ModMainMenuBgIndex].GameObj.SetActive(false);
                        }

                        MainMenuBgIndex = index + 4;
                        UnlockedMainMenuBackgrounds[index].GameObj.SetActive(true);
                    }
                }
            }
        }
    }

    protected override void OnDispose()
    {
        MainMenuSeries?.Shutdown();
        bool managedSeriesChoice = MainMenuSeries != null && MainMenuSeries.HasRememberedSeries;
        if (!managedSeriesChoice)
        {
            globalSaveData.currentModMainMenuBg = IsDisplayingModMainMenuBg
                ? UnlockedMainMenuBackgrounds[ModMainMenuBgIndex].info.name
                : "";
        }
        SaveGlobalSave();
    }

    internal void LoadGlobalSave()
    {
        if (!FileHandler.LoadContentAsJson(_saveFileName, out globalSaveData))
        {
            ModLog.Warn($"`{_saveFileName}` does not exist! Initializing.");
            globalSaveData = new();
            SaveGlobalSave();
            return;
        }

        bool hasNameNotFound = false;
        foreach (string name in globalSaveData.unlockedBackgrounds)
        {
            if (BackgroundRegister.AtName(name) == null)
            {
                ModLog.Error($"Background of name `{name}` not found in Background Register! Failed to load it.");
                hasNameNotFound = true;
            }
            else
            {
                BackgroundRegister.AtName(name)?.SetUnlocked(true, false);
            }
        }

        if (hasNameNotFound)
        {
            SaveGlobalSave();
        }
    }

    internal void SaveGlobalSave()
    {
        globalSaveData.unlockedBackgrounds = UnlockedBackgrounds.Select(x => x.info.name).ToList();
        FileHandler.WriteJsonToContent(_saveFileName, globalSaveData);
    }

    public SlotSaveData SaveSlot()
    {
        SlotSaveData result = new();
        result.modMapMarks = ModMapManager.GetCurrentMapMarksSaveData();
        return result;
    }

    public void LoadSlot(SlotSaveData slotData)
    {
        List<ModMapMarkSaveData> markSaveData = new(slotData.modMapMarks);
        ModMapManager.LoadMapMarksSaveData(markSaveData);
#if DEBUG
        ModLog.Warn($"Loaded slot save data!");
        ModLog.Warn($"ModMapManager.modMapMarkInstances is null?: {ModMapManager.modMapMarkInstances == null}");
        ModLog.Warn($"slotData.modMapMarks is null?: {slotData.modMapMarks == null}");
        ModLog.Warn($"Mod map marks on current save:");
        foreach (ModMapMark modMapMark in ModMapManager.modMapMarkInstances)
        {
            ModLog.Warn($"  `{modMapMark.info.id}` at {modMapMark.cellKey}");
        }
#endif
    }

    public void ResetSlot()
    {
        ModMapManager.ClearAllMapMarks();
#if DEBUG
        ModLog.Warn($"reset slot save data!");
#endif
    }
}
