using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Music.Core;
using Blasphemous.ModdingAPI;
using Gameplay.UI.Others.MenuLogic;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Music.Production;

// Converts observed NewMainMenu activity and the real main-menu selection into normalized background
// display activity. Selection changes and pause/focus animations never activate music by themselves.
internal static class MusicActivityBridge
{
    private static NewMainMenu _lastMenu;

    internal static void ObserveMenuState(NewMainMenu menu)
    {
        if (menu != null)
        {
            _lastMenu = menu;
        }

        SyncCurrent();
    }

    internal static void SyncExistingMainMenu()
    {
        _lastMenu = UnityEngine.Object.FindObjectOfType<NewMainMenu>();
        SyncCurrent();
    }

    internal static void Detach()
    {
        _lastMenu = null;
    }

    private static void SyncCurrent()
    {
        try
        {
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return;
            }

            NewMainMenu menu = _lastMenu;
            string displayedId = null;
            if (menu != null && menu.currentlyActive)
            {
                CustomBackgrounds main = Main.CustomBackgrounds;
                if (main != null && main.IsDisplayingModMainMenuBg)
                {
                    List<MainMenuBackground> unlocked = main.UnlockedMainMenuBackgrounds;
                    int index = main.ModMainMenuBgIndex;
                    if (index >= 0 && index < unlocked.Count)
                    {
                        MusicDeclarationRegistration registration = unlocked[index].musicRegistration;
                        displayedId = registration == null ? null : registration.BackgroundId;
                    }
                }
            }

            runtime.SetDisplayed(displayedId);
        }
        catch (Exception ex)
        {
            ModLog.Error("Background music display bridge failed softly: " + ex.GetType().Name + ": " + ex.Message);
        }
    }
}
