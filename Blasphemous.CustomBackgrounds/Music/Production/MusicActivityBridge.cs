using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Music.Core;
using Blasphemous.ModdingAPI;
using Framework.Managers;
using Gameplay.UI;
using Gameplay.UI.Others.MenuLogic;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Music.Production;

// Observation-only adapter from real game display lifecycles to normalized, multi-identity display
// activity. It never edits game visuals. Candidate filters mirror the existing visual production
// rules; ownership/playback policy stays entirely in MusicCoordinator.
internal static class MusicActivityBridge
{
    internal const string MainMenuPosition = "main-menu";
    internal const string LoadingPosition = "loading";
    internal const string DeathPosition = "death";
    internal const string VictoryPosition = "victory";
    internal const string ArcadeIntroPosition = "arcade-intro";
    internal const string ArcadeLoadingPosition = "arcade-loading";
    internal const string ArcadeDeathPosition = "arcade-death";

    private static NewMainMenu _lastMenu;

    internal static void ObserveMenuState(NewMainMenu menu)
    {
        if (menu != null)
        {
            _lastMenu = menu;
        }

        SyncMainMenu();
    }

    internal static void OnMainMenuHidden()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.RemoveDisplayedPosition(MainMenuPosition);
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    // Shows a normalized selection change only while the real NewMainMenu presentation is active.
    // OPTIONS/SLOT/CONFIRM/BOSSRUSH are deliberate non-OFF menu states and keep the interval alive.
    private static void SyncMainMenu()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return;
            }

            NewMainMenu menu = _lastMenu;
            List<string> displayed = new List<string>();
            if (menu != null && menu.isActiveAndEnabled && menu.currentlyActive)
            {
                CustomBackgrounds main = Main.CustomBackgrounds;
                if (main != null && main.IsDisplayingModMainMenuBg)
                {
                    List<MainMenuBackground> unlocked = main.UnlockedMainMenuBackgrounds;
                    int index = main.ModMainMenuBgIndex;
                    if (index >= 0 && index < unlocked.Count)
                    {
                        string id = RegistrationId(unlocked[index]);
                        if (id != null)
                        {
                            displayed.Add(id);
                        }
                    }
                }
            }

            runtime.ApplyDisplayedGroup(MainMenuPosition, MainMenuPosition, displayed);
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    // UIController.ShowLoad always shows exactly one of the two independent load widgets and
    // deactivates the other. DEMAKE selects arcade-loading; otherwise main-game loading.
    internal static void OnLoadingObserved(bool show)
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return;
            }

            bool arcade = Framework.Managers.Core.GameModeManager.IsCurrentMode(GameModeManager.GAME_MODES.DEMAKE);
            string currentPosition = arcade ? ArcadeLoadingPosition : LoadingPosition;
            string retiredPosition = arcade ? LoadingPosition : ArcadeLoadingPosition;
            IEnumerable<string> current = show
                ? Identities(Eligible(arcade ? BackgroundRegister.ArcadeLoadingBackgrounds.Cast<BaseBackground>() : BackgroundRegister.LoadingBackgrounds.Cast<BaseBackground>()))
                : Enumerable.Empty<string>();
            runtime.ApplyDisplayedGroup(currentPosition, currentPosition, current);
            runtime.ApplyDisplayedGroup(retiredPosition, retiredPosition, Enumerable.Empty<string>());
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void OnArcadeIntroOpened()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.ApplyDisplayedGroup(
                    ArcadeIntroPosition,
                    ArcadeIntroPosition,
                    Identities(Eligible(BackgroundRegister.ArcadeIntroBackgrounds)));
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void OnArcadeIntroClosed()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.ApplyDisplayedGroup(ArcadeIntroPosition, ArcadeIntroPosition, Enumerable.Empty<string>());
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    // Death/victory coroutines are real presentation intervals. A fresh unique token makes a new
    // presentation supersede older ones at that position; stale end calls cannot remove the newer.
    internal static string BeginInterval<T>(string position, IEnumerable<T> displayedBackgrounds) where T : BaseBackground
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return null;
            }

            return runtime.OpenDisplayedInterval(position, displayedBackgrounds == null ? new string[0] : Identities(displayedBackgrounds));
        }
        catch (Exception ex)
        {
            Report(ex);
            return null;
        }
    }

    internal static void EndInterval(string token)
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.CloseDisplayedInterval(token);
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void EndPosition(string position)
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.RemoveDisplayedPosition(position);
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void OnFullMessagesForceHidden()
    {
        EndPosition(VictoryPosition);
    }

    internal static void OnGameSceneLoaded()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.ClearDisplayedActivities();
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    // Startup sync observes real game objects that may already be displayed when the mod's
    // OnAllInitialized runs. Coroutine intervals opened before runtime creation are not invented.
    internal static void SyncExistingDisplays()
    {
        _lastMenu = UnityEngine.Object.FindObjectOfType<NewMainMenu>();
        SyncMainMenu();
        SyncExistingLoading();
        SyncExistingArcadeIntro();
    }

    internal static void SyncExistingMainMenu()
    {
        _lastMenu = UnityEngine.Object.FindObjectOfType<NewMainMenu>();
        SyncMainMenu();
    }

    private static void SyncExistingLoading()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            UIController controller = UIController.instance;
            if (runtime == null || controller == null)
            {
                return;
            }

            bool mainShown = WidgetIsActive(controller, "loadWidget");
            bool arcadeShown = WidgetIsActive(controller, "loadWidgetDemake");
            runtime.ApplyDisplayedGroup(
                LoadingPosition,
                LoadingPosition,
                mainShown ? Identities(Eligible(BackgroundRegister.LoadingBackgrounds)) : Enumerable.Empty<string>());
            runtime.ApplyDisplayedGroup(
                ArcadeLoadingPosition,
                ArcadeLoadingPosition,
                arcadeShown ? Identities(Eligible(BackgroundRegister.ArcadeLoadingBackgrounds)) : Enumerable.Empty<string>());
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private static bool WidgetIsActive(UIController controller, string privateFieldName)
    {
        FieldInfo field = typeof(UIController).GetField(privateFieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        GameObject widget = field == null ? null : field.GetValue(controller) as GameObject;
        return widget != null && widget.activeInHierarchy;
    }

    private static void SyncExistingArcadeIntro()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return;
            }

            IntroDemakeWidget activeWidget = UnityEngine.Object.FindObjectOfType<IntroDemakeWidget>();
            runtime.ApplyDisplayedGroup(
                ArcadeIntroPosition,
                ArcadeIntroPosition,
                activeWidget != null ? Identities(Eligible(BackgroundRegister.ArcadeIntroBackgrounds)) : Enumerable.Empty<string>());
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    internal static void Detach()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime != null)
            {
                runtime.ClearDisplayedActivities();
            }
        }
        catch (Exception ex)
        {
            Report(ex);
        }

        _lastMenu = null;
    }

    internal static IEnumerable<BaseBackground> Eligible<T>(IEnumerable<T> backgrounds) where T : BaseBackground
    {
        return backgrounds.Where(x => x != null && x.isUnlocked && Framework.Managers.Core.Events.GetFlag(x.info.activeFlag)).Cast<BaseBackground>();
    }

    internal static IEnumerable<string> Identities<T>(IEnumerable<T> displayedBackgrounds) where T : BaseBackground
    {
        List<string> ids = new List<string>();
        foreach (T background in displayedBackgrounds)
        {
            string id = RegistrationId(background);
            if (id != null)
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static string RegistrationId(BaseBackground background)
    {
        MusicDeclarationRegistration registration = background == null ? null : background.musicRegistration;
        return registration == null ? null : registration.BackgroundId;
    }

    private static void Report(Exception ex)
    {
        ModLog.Error("Background music display bridge failed softly: " + ex.GetType().Name + ": " + ex.Message);
    }
}
