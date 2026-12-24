using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>The kind of selector entry addressed by one resolved move.</summary>
internal enum MainMenuSelectorEntryKind
{
    Original,
    Mod,
    Series
}

/// <summary>
/// One deterministic selector move. Ordinary targets are computed from the owner's cursor alone;
/// no relative native-menu bookkeeping is involved.
/// </summary>
internal sealed class MainMenuSelectorMove
{
    private MainMenuSelectorMove(
        int previousCursor,
        int targetCursor,
        int ordinaryEntryCount,
        int seriesEntryCount,
        bool movingRight,
        MainMenuSelectorEntryKind kind,
        int entryIndex)
    {
        PreviousCursor = previousCursor;
        TargetCursor = targetCursor;
        OrdinaryEntryCount = ordinaryEntryCount;
        SeriesEntryCount = seriesEntryCount;
        MovingRight = movingRight;
        Kind = kind;
        EntryIndex = entryIndex;
    }

    internal int PreviousCursor { get; }

    internal int TargetCursor { get; }

    internal int OrdinaryEntryCount { get; }

    internal int SeriesEntryCount { get; }

    internal bool MovingRight { get; }

    internal MainMenuSelectorEntryKind Kind { get; }

    /// <summary>The original, mod or series index within its own ordinary/series list.</summary>
    internal int EntryIndex { get; }

    internal bool IsSeries => Kind == MainMenuSelectorEntryKind.Series;

    internal bool IsOrdinary => !IsSeries;

    internal static MainMenuSelectorMove Create(
        int previousCursor,
        int targetCursor,
        int ordinaryEntryCount,
        int seriesEntryCount,
        bool movingRight,
        MainMenuSelectorEntryKind kind,
        int entryIndex)
    {
        return new MainMenuSelectorMove(
            previousCursor,
            targetCursor,
            ordinaryEntryCount,
            seriesEntryCount,
            movingRight,
            kind,
            entryIndex);
    }
}

/// <summary>
/// The explicit result of committing one ordinary selector entry. An original is also the native
/// backing index; a mod leaves the remembered native original baseline untouched.
/// </summary>
internal sealed class MainMenuOrdinaryChoice
{
    internal MainMenuOrdinaryChoice(
        int cursor,
        bool isMod,
        int modIndex,
        int originalIndex,
        string modName,
        int nativeOrdinaryBaseline)
    {
        Cursor = cursor;
        IsMod = isMod;
        ModIndex = modIndex;
        OriginalIndex = originalIndex;
        ModName = modName ?? "";
        NativeOrdinaryBaseline = nativeOrdinaryBaseline;
    }

    internal int Cursor { get; }

    internal bool IsMod { get; }

    internal int ModIndex { get; }

    internal int OriginalIndex { get; }

    internal string ModName { get; }

    /// <summary>The native original index which Accept must write for this displayed ordinary.</summary>
    internal int NativeOrdinaryBaseline { get; }
}

/// <summary>
/// Resolves one left/right input across the selector's fixed order: four originals, unlocked
/// ordinary mods, then currently available series. Both navigation directions wrap over that
/// complete order. This class is BCL-only and shared by production input routing and the native
/// semantic integration tests.
/// </summary>
internal static class MainMenuSelectorNavigation
{
    internal const int OriginalBackgroundCount = 4;

    internal static MainMenuSelectorMove Resolve(
        int currentCursor,
        bool movingRight,
        int ordinaryEntryCount,
        int seriesEntryCount)
    {
        if (ordinaryEntryCount < OriginalBackgroundCount)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinaryEntryCount));
        }

        if (seriesEntryCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seriesEntryCount));
        }

        long total = (long)ordinaryEntryCount + seriesEntryCount;
        if (total > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(seriesEntryCount));
        }

        if (currentCursor < 0 || currentCursor >= total)
        {
            throw new ArgumentOutOfRangeException(nameof(currentCursor));
        }

        int target = movingRight ? currentCursor + 1 : currentCursor - 1;
        if (target >= total)
        {
            target = 0;
        }
        else if (target < 0)
        {
            target = (int)total - 1;
        }

        MainMenuSelectorEntryKind kind;
        int entryIndex;
        if (target < OriginalBackgroundCount)
        {
            kind = MainMenuSelectorEntryKind.Original;
            entryIndex = target;
        }
        else if (target < ordinaryEntryCount)
        {
            kind = MainMenuSelectorEntryKind.Mod;
            entryIndex = target - OriginalBackgroundCount;
        }
        else
        {
            kind = MainMenuSelectorEntryKind.Series;
            entryIndex = target - ordinaryEntryCount;
        }

        return MainMenuSelectorMove.Create(
            currentCursor,
            target,
            ordinaryEntryCount,
            seriesEntryCount,
            movingRight,
            kind,
            entryIndex);
    }
}

/// <summary>
/// Applies an ordinary selector move explicitly instead of letting the native relative algorithm
/// run. The same pure transition is used by the Harmony adapter and the native semantic tests.
/// Persistence is a precondition: the adapter stage-persists the target (including ending a
/// remembered series in the same save when needed), then this coordinator commits the exact target
/// and presents it. If presentation falls back, the actual displayed preference is persisted.
/// Exceptions at audio/presentation boundaries are reported, never allowed to escape into Harmony.
/// </summary>
internal sealed class MainMenuOrdinaryNavigator
{
    private readonly MainMenuOrdinarySelectionState _selection;

    internal MainMenuOrdinaryNavigator(MainMenuOrdinarySelectionState selection)
    {
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
    }

    internal bool ApplyOrdinaryMove(
        MainMenuSelectorMove move,
        IList<string> unlockedOrdinaryModNames,
        Func<string, bool> persistOrdinaryPreference,
        Action playMoveSound,
        Func<MainMenuOrdinaryChoice, string> presentOrdinaryChoice,
        Action<string> reportError)
    {
        if (move == null)
        {
            throw new ArgumentNullException(nameof(move));
        }

        if (!move.IsOrdinary)
        {
            throw new ArgumentException("Only an ordinary selector target can be applied by the ordinary navigator.", nameof(move));
        }

        if (playMoveSound == null)
        {
            throw new ArgumentNullException(nameof(playMoveSound));
        }

        if (persistOrdinaryPreference == null)
        {
            throw new ArgumentNullException(nameof(persistOrdinaryPreference));
        }

        if (presentOrdinaryChoice == null)
        {
            throw new ArgumentNullException(nameof(presentOrdinaryChoice));
        }

        if (reportError == null)
        {
            throw new ArgumentNullException(nameof(reportError));
        }

        MainMenuOrdinaryChoice target = _selection.DescribeOrdinaryChoice(move.TargetCursor, unlockedOrdinaryModNames);
        if (!persistOrdinaryPreference(target.ModName))
        {
            return false;
        }

        MainMenuOrdinaryChoice choice = _selection.CommitManualOrdinaryChoice(move.TargetCursor, unlockedOrdinaryModNames);
        string displayedModName;
        try
        {
            displayedModName = presentOrdinaryChoice(choice) ?? "";
        }
        catch (Exception exception)
        {
            reportError($"Background series could not present the ordinary selector target: {exception.Message}");
            return false;
        }

        try
        {
            playMoveSound();
        }
        catch (Exception exception)
        {
            reportError($"Background series could not play the ordinary move sound: {exception.Message}");
        }

        if (!string.Equals(displayedModName, choice.ModName, StringComparison.Ordinal)
            && !persistOrdinaryPreference(displayedModName))
        {
            reportError($"Background series restored ordinary visuals after a failed presentation, but could not persist the displayed ordinary preference '{displayedModName}'.");
            return false;
        }

        return true;
    }
}
