using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using System;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Operator-only keyboard controls. Every action invokes the main mod's public selection API or
/// query and logs the product's own result. No selection rule, presentation, persistence,
/// timekeeping or randomness is implemented here.
/// </summary>
internal sealed class SeriesApiControls
{
    private const string RegisteredMain = "fixture.registered-kytarra-pair";
    private const string RegisteredLoading = "fixture.registered-loading-pair";
    private const string PlayerLoading = "fixture.player-loading-pair";
    private const string MissingLoading = "fixture.unavailable-loading";
    private const string RegisteredDeath = "fixture.registered-death-pair";
    private const string RegisteredVictory = "fixture.registered-victory-trio";
    private const string MissingDeath = "fixture.unavailable-death";
    private const string MissingVictory = "fixture.unavailable-victory";

    internal void Poll()
    {
        bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        if (!control)
        {
            return;
        }

        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
        if (shift && !alt)
        {
            PollDeath();
            return;
        }

        if (alt && !shift)
        {
            PollVictory();
            return;
        }

        if (shift || alt)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.F1))
        {
            SetVictory(RegisteredVictory);
        }
        else if (Input.GetKeyDown(KeyCode.F2))
        {
            SetVictory(BuiltInBackgroundSeries.RandomAllId);
        }
        else if (Input.GetKeyDown(KeyCode.F3))
        {
            SetVictory(BuiltInBackgroundSeries.RandomModId);
        }
        else if (Input.GetKeyDown(KeyCode.F4))
        {
            SetVictory(BuiltInBackgroundSeries.RandomVanillaId);
        }
        else if (Input.GetKeyDown(KeyCode.F5))
        {
            ClearVictory();
        }
        else if (Input.GetKeyDown(KeyCode.F6))
        {
            QueryPosition("query-victory", DisplayPosition.Victory);
        }
        else if (Input.GetKeyDown(KeyCode.F9))
        {
            SetVictory(MissingVictory);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            SetMain(RegisteredMain);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            SetMain(BuiltInBackgroundSeries.RandomVanillaId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            ClearMain();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            SetLoading(PlayerLoading);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha5))
        {
            SetLoading(RegisteredLoading);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha6))
        {
            SetLoading(BuiltInBackgroundSeries.RandomVanillaId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha7))
        {
            SetLoading(BuiltInBackgroundSeries.RandomModId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha8))
        {
            ClearLoading();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha9))
        {
            SetLoading(MissingLoading);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha0))
        {
            Query();
        }
    }

    private static void PollDeath()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            SetDeath(RegisteredDeath);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            SetDeath(BuiltInBackgroundSeries.RandomAllId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            SetDeath(BuiltInBackgroundSeries.RandomModId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            SetDeath(BuiltInBackgroundSeries.RandomVanillaId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha5))
        {
            ClearDeath();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha9))
        {
            SetDeath(MissingDeath);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha0))
        {
            QueryPosition("query-death", DisplayPosition.Death);
        }
    }

    private static void PollVictory()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            SetVictory(RegisteredVictory);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            SetVictory(BuiltInBackgroundSeries.RandomAllId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            SetVictory(BuiltInBackgroundSeries.RandomModId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            SetVictory(BuiltInBackgroundSeries.RandomVanillaId);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha5))
        {
            ClearVictory();
        }
        else if (Input.GetKeyDown(KeyCode.Alpha9))
        {
            SetVictory(MissingVictory);
        }
        else if (Input.GetKeyDown(KeyCode.Alpha0))
        {
            QueryPosition("query-victory", DisplayPosition.Victory);
        }
    }

    private static void SetMain(string seriesId)
    {
        Run("set-main", DisplayPosition.MainMenu, seriesId, product =>
            product.TrySetBackgroundSeries(DisplayPosition.MainMenu, seriesId));
    }

    private static void SetLoading(string seriesId)
    {
        Run("set-loading", DisplayPosition.Loading, seriesId, product =>
            product.TrySetBackgroundSeries(DisplayPosition.Loading, seriesId));
    }

    private static void ClearMain()
    {
        Run("clear-main", DisplayPosition.MainMenu, "<ordinary>", product =>
            product.ClearBackgroundSeries(DisplayPosition.MainMenu));
    }

    private static void ClearLoading()
    {
        Run("clear-loading", DisplayPosition.Loading, "<ordinary>", product =>
            product.ClearBackgroundSeries(DisplayPosition.Loading));
    }

    private static void SetDeath(string seriesId)
    {
        Run("set-death", DisplayPosition.Death, seriesId, product =>
            product.TrySetBackgroundSeries(DisplayPosition.Death, seriesId));
    }

    private static void ClearDeath()
    {
        Run("clear-death", DisplayPosition.Death, "<ordinary>", product =>
            product.ClearBackgroundSeries(DisplayPosition.Death));
    }

    private static void SetVictory(string seriesId)
    {
        Run("set-victory", DisplayPosition.Victory, seriesId, product =>
            product.TrySetBackgroundSeries(DisplayPosition.Victory, seriesId));
    }

    private static void ClearVictory()
    {
        Run("clear-victory", DisplayPosition.Victory, "<ordinary>", product =>
            product.ClearBackgroundSeries(DisplayPosition.Victory));
    }

    private static void Run(
        string action,
        DisplayPosition position,
        string requested,
        Func<global::Blasphemous.CustomBackgrounds.CustomBackgrounds, bool> invoke)
    {
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds? product =
            global::Blasphemous.CustomBackgrounds.Main.CustomBackgrounds;
        if (product == null)
        {
            ModLog.Warn("[SERIES_API] action=" + action + " accepted=<unavailable> reason=product-not-created");
            return;
        }

        try
        {
            bool accepted = invoke(product);
            BackgroundSeriesState state = product.GetBackgroundSeriesState(position);
            ModLog.Info("[SERIES_API] action=" + action
                + " requested=" + requested
                + " accepted=" + accepted
                + " " + MainMenuSeriesObserver.DescribeState(state));
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_API] action=" + action
                + " requested=" + requested
                + " failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void Query()
    {
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds? product =
            global::Blasphemous.CustomBackgrounds.Main.CustomBackgrounds;
        if (product == null)
        {
            ModLog.Warn("[SERIES_API] action=query accepted=<unavailable> reason=product-not-created");
            return;
        }

        try
        {
            LogQuery(product, DisplayPosition.MainMenu);
            LogQuery(product, DisplayPosition.Loading);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_API] action=query failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void QueryPosition(string action, DisplayPosition position)
    {
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds? product =
            global::Blasphemous.CustomBackgrounds.Main.CustomBackgrounds;
        if (product == null)
        {
            ModLog.Warn("[SERIES_API] action=" + action + " accepted=<unavailable> reason=product-not-created");
            return;
        }

        try
        {
            ModLog.Info("[SERIES_API] action=" + action + " "
                + MainMenuSeriesObserver.DescribeState(product.GetBackgroundSeriesState(position)));
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_API] action=" + action
                + " failed=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void LogQuery(
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds product,
        DisplayPosition position)
    {
        BackgroundSeriesState state = product.GetBackgroundSeriesState(position);
        System.Collections.Generic.IList<BackgroundSeriesEntry> entries =
            product.GetAvailableBackgroundSeriesEntries(position);
        ModLog.Info("[SERIES_API] action=query " + MainMenuSeriesObserver.DescribeState(state)
            + " available=" + MainMenuSeriesObserver.DescribeAvailability(entries));
    }
}
