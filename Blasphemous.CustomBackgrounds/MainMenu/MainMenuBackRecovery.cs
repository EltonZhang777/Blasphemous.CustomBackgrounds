using Blasphemous.CustomBackgrounds.Series;
using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>The visible result of repairing presentation after native Back reloaded its original.</summary>
internal enum MainMenuBackResult
{
    /// <summary>No managed series is displayed; the reloaded ordinary original was restored.</summary>
    OrdinaryBaselineRestored,

    /// <summary>The active managed series re-emitted its already displayed candidate.</summary>
    ManagedSeriesReplayed,

    /// <summary>The managed candidate could not be replayed and ordinary fallback was applied.</summary>
    ManagedSeriesFallbackApplied
}

/// <summary>
/// Coordinates the post-Back repair without importing the native UI into selection policy.
/// Native Back only reloads its saved original. This coordinator first adopts that real ordinary
/// baseline (never a transient sentinel), then asks the real runtime for its detailed reapply
/// outcome. An active series keeps its same candidate and new version; replay failure already
/// returned ordinary restore from the runtime and is reconciled to the runtime's remembered
/// identity. With no displayed managed candidate, a remembered ordinary mod must not remain the
/// visible choice: forget that preference, restore the original baseline and move the owner cursor
/// there. Repair itself persists nothing; lifecycle settlement writes the reconciled preference.
/// </summary>
internal sealed class MainMenuBackRecovery
{
    private readonly MainMenuOrdinarySelectionState _selection;

    internal MainMenuBackRecovery(MainMenuOrdinarySelectionState selection)
    {
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
    }

    internal MainMenuBackResult Complete(
        int nativeOrdinaryIndex,
        IList<string> unlockedOrdinaryModNames,
        Func<BackgroundSeriesReapplyResult> reapplyManagedPresentation,
        Action invalidNativeBaseline,
        Action managedSeriesPresented,
        Action<int> setOwnerCursor,
        Action restoreOrdinaryPresentation)
    {
        if (unlockedOrdinaryModNames == null)
        {
            throw new ArgumentNullException(nameof(unlockedOrdinaryModNames));
        }

        if (reapplyManagedPresentation == null)
        {
            throw new ArgumentNullException(nameof(reapplyManagedPresentation));
        }

        if (invalidNativeBaseline == null)
        {
            throw new ArgumentNullException(nameof(invalidNativeBaseline));
        }

        if (managedSeriesPresented == null)
        {
            throw new ArgumentNullException(nameof(managedSeriesPresented));
        }

        if (setOwnerCursor == null)
        {
            throw new ArgumentNullException(nameof(setOwnerCursor));
        }

        if (restoreOrdinaryPresentation == null)
        {
            throw new ArgumentNullException(nameof(restoreOrdinaryPresentation));
        }

        if (!_selection.TryAdoptNativeOrdinaryBaseline(nativeOrdinaryIndex))
        {
            invalidNativeBaseline();
        }

        switch (reapplyManagedPresentation())
        {
            case BackgroundSeriesReapplyResult.Replayed:
                managedSeriesPresented();
                return MainMenuBackResult.ManagedSeriesReplayed;
            case BackgroundSeriesReapplyResult.ReplayFailed:
                // Runtime already emitted a synchronous forced ordinary restore and the adapter
                // presented the remembered ordinary choice (original or saved mod, with fallback).
                // Keep that preference and the owner cursor it established; never reclaim here.
                return MainMenuBackResult.ManagedSeriesFallbackApplied;
            case BackgroundSeriesReapplyResult.NotDisplayed:
                _selection.ForgetOrdinaryMod();
                restoreOrdinaryPresentation();
                setOwnerCursor(_selection.Originals.OrdinaryIndex);
                return MainMenuBackResult.OrdinaryBaselineRestored;
            default:
                throw new ArgumentOutOfRangeException("Unknown managed series reapply outcome.");
        }
    }
}
