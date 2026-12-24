using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Separates three main-menu facts which legend and native code use for different purposes:
/// the owner's selector cursor, the remembered ordinary mod preference, and the native ordinary
/// original baseline. Only an explicitly completed ordinary choice or an authoritative native
/// observation may change the baseline. Merely highlighting a possibly stale ordinary cursor while
/// entering a series only records the mod preference. This class is BCL-only so the state sequences
/// can be verified without running the game.
/// </summary>
internal sealed class MainMenuOrdinarySelectionState
{
    private const int OriginalBackgroundCount = 4;

    private readonly NativeBackgroundIndexGuard _originals;
    private string _ordinaryModName = "";
    private bool _calibrated;

    internal MainMenuOrdinarySelectionState(NativeBackgroundIndexGuard originals)
    {
        _originals = originals ?? throw new ArgumentNullException(nameof(originals));
    }

    internal NativeBackgroundIndexGuard Originals => _originals;

    internal bool IsCalibrated => _calibrated;

    /// <summary>The unlocked ordinary mod remembered separately from the original baseline.</summary>
    internal string OrdinaryModName
    {
        get
        {
            RequireCalibrated();
            return _ordinaryModName;
        }
    }

    /// <summary>
    /// Calibrates from the native background actually loaded at Awake. Without a valid saved mod
    /// the owner cursor starts on that original. A valid saved mod keeps its own owner cursor while
    /// the native ordinary baseline remains the original loaded by native Awake.
    /// </summary>
    /// <returns>The calibrated owner selector cursor.</returns>
    internal int CalibrateFromNative(
        int nativeOrdinaryIndex,
        IList<string> unlockedOrdinaryModNames,
        string savedOrdinaryModName)
    {
        RequireModList(unlockedOrdinaryModNames);
        _originals.RecordOrdinaryFromNative(nativeOrdinaryIndex);
        int modIndex = FindName(unlockedOrdinaryModNames, savedOrdinaryModName);
        if (modIndex >= 0)
        {
            _ordinaryModName = unlockedOrdinaryModNames[modIndex];
            _calibrated = true;
            return OriginalBackgroundCount + modIndex;
        }

        _ordinaryModName = "";
        _calibrated = true;
        return _originals.OrdinaryIndex;
    }

    /// <summary>
    /// Remembers the target of an ordinary-to-ordinary navigation. The cursor is not evidence of a
    /// completed native original choice, so this method never changes the native baseline. Selecting
    /// an ordinary original clears the mod preference; committing the completed managed choice is a
    /// separate explicit operation. Invalid mod cursors leave the remembered preference alone.
    /// </summary>
    internal string RememberOrdinaryNavigation(int ordinaryCursor, IList<string> unlockedOrdinaryModNames)
    {
        RequireCalibrated();
        RequireModList(unlockedOrdinaryModNames);
        if (ordinaryCursor >= 0 && ordinaryCursor < OriginalBackgroundCount)
        {
            _ordinaryModName = "";
        }
        else
        {
            int modIndex = FindModCursor(unlockedOrdinaryModNames, ordinaryCursor);
            if (modIndex >= 0)
            {
                _ordinaryModName = unlockedOrdinaryModNames[modIndex];
            }
        }

        return _ordinaryModName;
    }

    /// <summary>
    /// Remembers a highlighted ordinary item before entering a series. Leaving ordinary selection is
    /// not evidence that its possibly stale previous cursor was newly chosen: an original cursor
    /// leaves the saved mod preference alone, while a valid mod cursor confirms that same preference.
    /// Neither form changes the native ordinary baseline.
    /// </summary>
    internal string RememberOrdinaryBeforeSeries(int previousOrdinaryCursor, IList<string> unlockedOrdinaryModNames)
    {
        RequireCalibrated();
        RequireModList(unlockedOrdinaryModNames);
        int modIndex = FindModCursor(unlockedOrdinaryModNames, previousOrdinaryCursor);
        if (modIndex >= 0)
        {
            _ordinaryModName = unlockedOrdinaryModNames[modIndex];
        }

        return _ordinaryModName;
    }

    /// <summary>
    /// Computes the mod preference a series entry would remember without changing any state. The
    /// caller persists this value first and only commits the highlight after that succeeds.
    /// </summary>
    internal string DescribeRememberedOrdinaryBeforeSeries(int previousOrdinaryCursor, IList<string> unlockedOrdinaryModNames)
    {
        RequireCalibrated();
        RequireModList(unlockedOrdinaryModNames);
        int modIndex = FindModCursor(unlockedOrdinaryModNames, previousOrdinaryCursor);
        return modIndex >= 0 ? unlockedOrdinaryModNames[modIndex] : _ordinaryModName;
    }

    /// <summary>
    /// Describes the explicit selector target without committing it. Its native baseline is the
    /// baseline that a successful commit would leave: the target original, or the unchanged
    /// underlying original for a mod.
    /// </summary>
    internal MainMenuOrdinaryChoice DescribeOrdinaryChoice(int ordinaryCursor, IList<string> unlockedOrdinaryModNames)
    {
        RequireCalibrated();
        RequireModList(unlockedOrdinaryModNames);
        if (ordinaryCursor >= 0 && ordinaryCursor < OriginalBackgroundCount)
        {
            return new MainMenuOrdinaryChoice(
                ordinaryCursor,
                false,
                -1,
                ordinaryCursor,
                "",
                ordinaryCursor);
        }

        int modIndex = FindModCursor(unlockedOrdinaryModNames, ordinaryCursor);
        if (modIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinaryCursor));
        }

        return new MainMenuOrdinaryChoice(
            ordinaryCursor,
            true,
            modIndex,
            -1,
            unlockedOrdinaryModNames[modIndex],
            _originals.OrdinaryIndex);
    }

    /// <summary>
    /// Commits a manual ordinary selection made through the extended selector. An original is a
    /// completed native-layer choice and becomes the baseline; a mod replaces only the remembered
    /// ordinary preference and retains the underlying original baseline.
    /// </summary>
    internal MainMenuOrdinaryChoice CommitManualOrdinaryChoice(int ordinaryCursor, IList<string> unlockedOrdinaryModNames)
    {
        RequireCalibrated();
        RequireModList(unlockedOrdinaryModNames);
        if (ordinaryCursor >= 0 && ordinaryCursor < OriginalBackgroundCount)
        {
            _originals.RecordOrdinaryChoice(ordinaryCursor);
            _ordinaryModName = "";
            return new MainMenuOrdinaryChoice(ordinaryCursor, false, -1, ordinaryCursor, "", _originals.OrdinaryIndex);
        }

        int modIndex = FindModCursor(unlockedOrdinaryModNames, ordinaryCursor);
        if (modIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinaryCursor));
        }

        _ordinaryModName = unlockedOrdinaryModNames[modIndex];
        return new MainMenuOrdinaryChoice(
            ordinaryCursor,
            true,
            modIndex,
            -1,
            _ordinaryModName,
            _originals.OrdinaryIndex);
    }

    /// <summary>
    /// Adopts the ordinary original actually present after an authoritative native observation,
    /// such as BACK reload or ShowMenu repaint. Transient selector sentinels and other invalid
    /// values are ignored without changing either remembered fact.
    /// </summary>
    internal bool TryAdoptNativeOrdinaryBaseline(int nativeOrdinaryIndex)
    {
        RequireCalibrated();
        if (nativeOrdinaryIndex < 0 || nativeOrdinaryIndex >= OriginalBackgroundCount)
        {
            return false;
        }

        _originals.RecordOrdinaryFromNative(nativeOrdinaryIndex);
        return true;
    }

    /// <summary>Forgets a mod which could not be restored or was superseded by a native original.</summary>
    internal void ForgetOrdinaryMod()
    {
        RequireCalibrated();
        _ordinaryModName = "";
    }

    private static int FindName(IList<string> unlockedOrdinaryModNames, string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return -1;
        }

        for (int i = 0; i < unlockedOrdinaryModNames.Count; i++)
        {
            if (string.Equals(unlockedOrdinaryModNames[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindModCursor(IList<string> unlockedOrdinaryModNames, int ordinaryCursor)
    {
        int modIndex = ordinaryCursor - OriginalBackgroundCount;
        if (modIndex < 0 || modIndex >= unlockedOrdinaryModNames.Count)
        {
            return -1;
        }

        return string.IsNullOrEmpty(unlockedOrdinaryModNames[modIndex]) ? -1 : modIndex;
    }

    private static void RequireModList(IList<string> unlockedOrdinaryModNames)
    {
        if (unlockedOrdinaryModNames == null)
        {
            throw new ArgumentNullException(nameof(unlockedOrdinaryModNames));
        }
    }

    private void RequireCalibrated()
    {
        if (!_calibrated)
        {
            throw new InvalidOperationException("The main-menu ordinary selection has not been calibrated from the native menu yet.");
        }
    }
}
