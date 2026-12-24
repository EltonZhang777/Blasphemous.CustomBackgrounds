using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using System.Collections.Generic;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class NativeBackgroundIndexGuardTests
{
    [Fact]
    public void Original_draw_borrows_the_native_index_and_restores_the_real_ordinary_index()
    {
        NativeBackgroundIndexGuard guard = new();
        guard.RecordOrdinaryFromNative(3);
        int nativeIndex = guard.OrdinaryIndex;
        List<int> writes = new();
        int observedDuringDraw = -1;

        guard.DrawOriginalCandidate(
            1,
            index =>
            {
                writes.Add(index);
                nativeIndex = index;
            },
            () =>
            {
                observedDuringDraw = nativeIndex;
                Assert.Equal(1, observedDuringDraw);
            });

        Assert.Equal(new[] { 1, 3 }, writes);
        Assert.Equal(3, nativeIndex);
        Assert.Equal(3, guard.OrdinaryIndex);
        Assert.False(guard.IsDrawing);
    }

    [Fact]
    public void Failed_native_original_draw_still_restores_ordinary_and_can_be_retried()
    {
        NativeBackgroundIndexGuard guard = new();
        guard.RecordOrdinaryFromNative(2);
        int nativeIndex = 2;
        List<int> writes = new();
        InvalidOperationException drawFailure = new("native draw failed");

        InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
            guard.DrawOriginalCandidate(
                0,
                index =>
                {
                    writes.Add(index);
                    nativeIndex = index;
                },
                () => throw drawFailure));

        Assert.Same(drawFailure, thrown);
        Assert.Equal(new[] { 0, 2 }, writes);
        Assert.Equal(2, nativeIndex);
        Assert.False(guard.IsDrawing);

        guard.DrawOriginalCandidate(3, index => nativeIndex = index, () => Assert.Equal(3, nativeIndex));
        Assert.Equal(2, nativeIndex);
        Assert.False(guard.IsDrawing);
    }

    [Fact]
    public void Reentrant_draw_is_rejected_without_losing_the_outer_restore()
    {
        NativeBackgroundIndexGuard guard = new();
        guard.RecordOrdinaryFromNative(1);
        int nativeIndex = 1;
        List<int> writes = new();
        string reentrantMessage = "";
        guard.DrawOriginalCandidate(
            0,
            index =>
            {
                writes.Add(index);
                nativeIndex = index;
            },
            () =>
            {
                reentrantMessage = Assert.Throws<InvalidOperationException>(() =>
                    guard.DrawOriginalCandidate(3, index => nativeIndex = index, () => { })).Message;
                Assert.Equal(0, nativeIndex);
            });

        Assert.Contains("already using", reentrantMessage);
        Assert.Equal(new[] { 0, 1 }, writes);
        Assert.Equal(1, nativeIndex);
        Assert.False(guard.IsDrawing);
    }

    [Fact]
    public void Managed_mod_draw_writes_the_restored_ordinary_index_without_touching_a_candidate()
    {
        NativeBackgroundIndexGuard guard = new();
        guard.RecordOrdinaryFromNative(3);
        int nativeIndex = 99;
        List<int> writes = new();

        guard.EnsureOrdinary(index =>
        {
            writes.Add(index);
            nativeIndex = index;
        });

        Assert.Equal(new[] { 3 }, writes);
        Assert.Equal(3, nativeIndex);
        Assert.Equal(3, guard.OrdinaryIndex);
    }

    [Fact]
    public void Accepting_after_each_managed_branch_can_only_persist_the_ordinary_baseline()
    {
        // Models the native contract: private draw indexes by bgIndex; Accept writes bgIndex as
        // app_settings.main_menu_background. The guard must keep random original draws and mod
        // overlays from changing that persisted ordinary original.
        NativeBackgroundIndexGuard guard = new();
        int nativeIndex = 2;
        guard.RecordOrdinaryFromNative(nativeIndex);
        int persistedOrdinary = 1;

        guard.DrawOriginalCandidate(0, index => nativeIndex = index, () => Assert.Equal(0, nativeIndex));
        persistedOrdinary = nativeIndex;
        Assert.Equal(2, persistedOrdinary);

        guard.EnsureOrdinary(index => nativeIndex = index);
        Assert.Equal(2, nativeIndex);
        persistedOrdinary = nativeIndex;
        Assert.Equal(2, persistedOrdinary);

        Assert.Throws<InvalidOperationException>(() =>
            guard.DrawOriginalCandidate(3, index => nativeIndex = index, () => throw new InvalidOperationException("draw failed")));
        persistedOrdinary = nativeIndex;
        Assert.Equal(2, persistedOrdinary);
        Assert.Equal(2, guard.OrdinaryIndex);
    }

    [Fact]
    public void Guard_rejects_use_before_record_invalid_slots_and_ordinary_changes_during_a_draw()
    {
        NativeBackgroundIndexGuard guard = new();
        Assert.False(guard.IsInitialized);
        Assert.Throws<InvalidOperationException>(() => guard.EnsureOrdinary(_ => { }));
        Assert.Throws<InvalidOperationException>(() => guard.DrawOriginalCandidate(0, _ => { }, () => { }));
        Assert.Throws<InvalidOperationException>(() => { int _ = guard.OrdinaryIndex; });

        Assert.Throws<ArgumentOutOfRangeException>(() => guard.RecordOrdinaryFromNative(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => guard.RecordOrdinaryFromNative(4));
        Assert.False(guard.IsInitialized);
        guard.RecordOrdinaryFromNative(2);
        Assert.True(guard.IsInitialized);
        Assert.Equal(2, guard.OrdinaryIndex);
        Assert.Throws<ArgumentOutOfRangeException>(() => guard.RecordOrdinaryChoice(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => guard.RecordOrdinaryChoice(-1));
        Assert.Throws<ArgumentNullException>(() => guard.EnsureOrdinary(null!));
        Assert.Throws<ArgumentNullException>(() => guard.DrawOriginalCandidate(0, null!, () => { }));
        Assert.Throws<ArgumentNullException>(() => guard.DrawOriginalCandidate(0, _ => { }, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => guard.DrawOriginalCandidate(4, _ => { }, () => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() => guard.DrawOriginalCandidate(-1, _ => { }, () => { }));

        guard.DrawOriginalCandidate(
            2,
            _ => { },
            () =>
            {
                Assert.True(guard.IsDrawing);
                Assert.Throws<InvalidOperationException>(() => guard.EnsureOrdinary(_ => { }));
                Assert.Throws<InvalidOperationException>(() => guard.RecordOrdinaryChoice(0));
                Assert.Throws<InvalidOperationException>(() => guard.RecordOrdinaryFromNative(0));
            });
        Assert.False(guard.IsDrawing);
    }
}
