using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using System.Collections.Generic;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class MainMenuOrdinarySelectionStateTests
{
    [Fact]
    public void Native3_calibration_keeps_the_owner_cursor_on_ordinary2_for_a_left_move_instead_of_wrapping_to_series()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta" };

        int cursor = selection.CalibrateFromNative(3, unlockedMods, "mod.not-saved");

        Assert.Equal(3, cursor);
        Assert.Equal("", selection.OrdinaryModName);
        Assert.Equal(3, guard.OrdinaryIndex);
        int ordinaryCount = 4 + unlockedMods.Count;
        int total = ordinaryCount + 2;
        int left = (cursor - 1 + total) % total;
        Assert.Equal(2, left);
        Assert.True(left < ordinaryCount);
        Assert.Equal(4, (cursor + 1) % total);

        Assert.Equal("", selection.RememberOrdinaryBeforeSeries(3, unlockedMods));
        Assert.Equal(3, guard.OrdinaryIndex);
        int nativeIndex = guard.OrdinaryIndex;
        List<int> writes = new();
        guard.DrawOriginalCandidate(
            1,
            index =>
            {
                writes.Add(index);
                nativeIndex = index;
            },
            () => Assert.Equal(1, nativeIndex));
        Assert.Equal(new[] { 1, 3 }, writes);
        Assert.Equal(3, nativeIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(3, nativeIndex);
    }

    [Fact]
    public void Stale_previous_cursor_zero_entering_series_preserves_both_native3_and_the_saved_mod_preference()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta" };
        Assert.Equal(5, selection.CalibrateFromNative(3, unlockedMods, "mod.beta"));
        Assert.Equal(3, guard.OrdinaryIndex);
        Assert.Equal("mod.beta", selection.OrdinaryModName);

        // Models the pre-fix stale owner cursor passed as previousIndex while leaving for a series.
        string remembered = selection.RememberOrdinaryBeforeSeries(0, unlockedMods);

        Assert.Equal("mod.beta", remembered);
        Assert.Equal("mod.beta", selection.OrdinaryModName);
        Assert.Equal(3, guard.OrdinaryIndex);
        int nativeIndex = 3;
        guard.DrawOriginalCandidate(
            0,
            index => nativeIndex = index,
            () => Assert.Equal(0, nativeIndex));
        Assert.Equal(3, nativeIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(3, nativeIndex);
        Assert.Equal(3, guard.OrdinaryIndex);
    }

    [Fact]
    public void A_saved_ordinary_mod_owns_the_mod_cursor_while_the_native_original_baseline_stays_separate()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta", "mod.gamma" };

        int savedCursor = selection.CalibrateFromNative(1, unlockedMods, "mod.beta");

        Assert.Equal(5, savedCursor);
        Assert.Equal("mod.beta", selection.OrdinaryModName);
        Assert.Equal(1, guard.OrdinaryIndex);
        Assert.Equal("mod.gamma", selection.RememberOrdinaryBeforeSeries(6, unlockedMods));
        Assert.Equal(1, guard.OrdinaryIndex);

        int fallbackCursor = selection.CalibrateFromNative(2, unlockedMods, "mod.locked-or-not-yet-unlocked");
        Assert.Equal(2, fallbackCursor);
        Assert.Equal("", selection.OrdinaryModName);
        Assert.Equal(2, guard.OrdinaryIndex);
        Assert.Equal("", selection.RememberOrdinaryBeforeSeries(0, unlockedMods));
    }

    [Fact]
    public void Back_reload_adopts_the_native_ordinary_original_without_forgetting_the_saved_mod()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha" };
        Assert.Equal(4, selection.CalibrateFromNative(3, unlockedMods, "mod.alpha"));
        int nativeIndex = 3;

        guard.DrawOriginalCandidate(
            1,
            index => nativeIndex = index,
            () => Assert.Equal(1, nativeIndex));
        Assert.Equal(3, nativeIndex);
        Assert.True(selection.TryAdoptNativeOrdinaryBaseline(0));

        Assert.Equal(0, guard.OrdinaryIndex);
        Assert.Equal("mod.alpha", selection.OrdinaryModName);
        guard.DrawOriginalCandidate(
            2,
            index => nativeIndex = index,
            () => Assert.Equal(2, nativeIndex));
        Assert.Equal(0, nativeIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(0, nativeIndex);
        Assert.False(selection.TryAdoptNativeOrdinaryBaseline(-1));
        Assert.False(selection.TryAdoptNativeOrdinaryBaseline(4));
        Assert.Equal(0, guard.OrdinaryIndex);
        Assert.Equal("mod.alpha", selection.OrdinaryModName);
    }

    [Fact]
    public void Ordinary_to_ordinary_native_moves_update_the_baseline_and_entering_series_keeps_the_last_real_original()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha" };
        int cursor = selection.CalibrateFromNative(0, unlockedMods, "");
        int nativeIndex = 0;

        for (int expected = 1; expected <= 3; expected++)
        {
            cursor++;
            Assert.Equal(expected, cursor);
            Assert.Equal("", selection.RememberOrdinaryNavigation(cursor, unlockedMods));
            Assert.Equal(expected - 1, guard.OrdinaryIndex);
            nativeIndex = (nativeIndex + 1) % 4;
            Assert.Equal(expected, nativeIndex);
            Assert.True(selection.TryAdoptNativeOrdinaryBaseline(nativeIndex));
            Assert.Equal(expected, guard.OrdinaryIndex);
        }

        Assert.Equal("", selection.RememberOrdinaryBeforeSeries(cursor, unlockedMods));
        Assert.Equal(3, guard.OrdinaryIndex);
        guard.DrawOriginalCandidate(
            0,
            index => nativeIndex = index,
            () => Assert.Equal(0, nativeIndex));
        Assert.Equal(3, nativeIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(3, nativeIndex);
    }

    [Fact]
    public void Selecting_an_ordinary_mod_and_then_entering_series_keeps_its_underlying_original_baseline()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta" };
        Assert.Equal(2, selection.CalibrateFromNative(2, unlockedMods, ""));
        int nativeIndex = 2;

        Assert.Equal("mod.beta", selection.RememberOrdinaryNavigation(5, unlockedMods));
        Assert.Equal(2, guard.OrdinaryIndex);
        Assert.Equal("mod.beta", selection.RememberOrdinaryBeforeSeries(5, unlockedMods));
        Assert.Equal(2, guard.OrdinaryIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(2, nativeIndex);
        guard.DrawOriginalCandidate(
            3,
            index => nativeIndex = index,
            () => Assert.Equal(3, nativeIndex));
        Assert.Equal(2, nativeIndex);
    }

    [Fact]
    public void Explicit_management_to_ordinary_hand_off_commits_original_selection_and_keeps_mod_selection_off_the_baseline()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta" };
        Assert.Equal(4, selection.CalibrateFromNative(1, unlockedMods, "mod.alpha"));

        selection.CommitManualOrdinaryChoice(3, unlockedMods);

        Assert.Equal(3, guard.OrdinaryIndex);
        Assert.Equal("", selection.OrdinaryModName);
        int nativeIndex = 3;
        guard.DrawOriginalCandidate(
            0,
            index => nativeIndex = index,
            () => Assert.Equal(0, nativeIndex));
        Assert.Equal(3, nativeIndex);

        selection.CommitManualOrdinaryChoice(5, unlockedMods);
        Assert.Equal("mod.beta", selection.OrdinaryModName);
        Assert.Equal(3, guard.OrdinaryIndex);
        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(3, nativeIndex);
        guard.DrawOriginalCandidate(
            2,
            index => nativeIndex = index,
            () => Assert.Equal(2, nativeIndex));
        Assert.Equal(3, nativeIndex);
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.CommitManualOrdinaryChoice(6, unlockedMods));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.CommitManualOrdinaryChoice(-1, unlockedMods));
        Assert.Equal("mod.beta", selection.OrdinaryModName);
        Assert.Equal(3, guard.OrdinaryIndex);
    }

    [Fact]
    public void Each_new_native_awake_recalibrates_both_the_cursor_and_baseline_from_what_the_game_actually_loaded()
    {
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha", "mod.beta" };
        Assert.Equal(3, selection.CalibrateFromNative(3, unlockedMods, ""));
        int nativeIndex = 3;
        guard.DrawOriginalCandidate(0, index => nativeIndex = index, () => Assert.Equal(0, nativeIndex));
        Assert.Equal(3, nativeIndex);

        Assert.Equal(5, selection.CalibrateFromNative(0, unlockedMods, "mod.beta"));
        Assert.Equal("mod.beta", selection.OrdinaryModName);
        Assert.Equal(0, guard.OrdinaryIndex);
        Assert.Equal(1, selection.CalibrateFromNative(1, unlockedMods, "mod.no-longer-valid"));
        Assert.Equal("", selection.OrdinaryModName);
        Assert.Equal(1, guard.OrdinaryIndex);
    }

    [Fact]
    public void Selection_state_rejects_use_before_calibration_and_never_records_invalid_native_sentinels()
    {
        Assert.Throws<ArgumentNullException>(() => new MainMenuOrdinarySelectionState(null!));
        NativeBackgroundIndexGuard guard = new();
        MainMenuOrdinarySelectionState selection = new(guard);
        List<string> unlockedMods = new() { "mod.alpha" };
        Assert.False(selection.IsCalibrated);
        Assert.Throws<InvalidOperationException>(() => { string _ = selection.OrdinaryModName; });
        Assert.Throws<InvalidOperationException>(() => selection.RememberOrdinaryNavigation(0, unlockedMods));
        Assert.Throws<InvalidOperationException>(() => selection.RememberOrdinaryBeforeSeries(0, unlockedMods));
        Assert.Throws<InvalidOperationException>(() => selection.CommitManualOrdinaryChoice(0, unlockedMods));
        Assert.Throws<InvalidOperationException>(() => selection.TryAdoptNativeOrdinaryBaseline(0));
        Assert.Throws<InvalidOperationException>(() => selection.ForgetOrdinaryMod());
        Assert.Throws<ArgumentNullException>(() => selection.CalibrateFromNative(0, null!, ""));
        Assert.False(guard.IsInitialized);
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.CalibrateFromNative(-1, unlockedMods, ""));
        Assert.Throws<ArgumentOutOfRangeException>(() => selection.CalibrateFromNative(4, unlockedMods, ""));
        Assert.False(selection.IsCalibrated);
        Assert.False(guard.IsInitialized);

        Assert.Equal(0, selection.CalibrateFromNative(0, unlockedMods, null));
        Assert.Equal("", selection.OrdinaryModName);
        Assert.Throws<ArgumentNullException>(() => selection.RememberOrdinaryNavigation(0, null!));
        Assert.Throws<ArgumentNullException>(() => selection.RememberOrdinaryBeforeSeries(0, null!));
        Assert.Throws<ArgumentNullException>(() => selection.CommitManualOrdinaryChoice(0, null!));
        Assert.Equal("", selection.RememberOrdinaryNavigation(99, unlockedMods));
        Assert.Equal("", selection.RememberOrdinaryBeforeSeries(-1, unlockedMods));
        selection.ForgetOrdinaryMod();
        Assert.Equal(0, guard.OrdinaryIndex);
    }
}
