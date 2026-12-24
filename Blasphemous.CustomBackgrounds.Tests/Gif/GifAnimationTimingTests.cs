using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifManagedPresentationHarness;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// #49 authored-delay normalization and loop-zero playback through the actual managed
/// decode -> policy -> assembled animation -> shared presenter/animator path. Time is
/// always an explicit fake monotonic value; no sleeps, wall clock or Unity native call.
/// </summary>
public class GifAnimationTimingTests
{
    private static byte[] VariableThreeFrameGif(bool loopZero = true, int? loopCount = null)
    {
        GifBuilder builder = Builder(2, 1).GlobalPalette(RgbPalette);
        if (loopZero)
            builder.Loop(0);
        else if (loopCount.HasValue)
            builder.Loop(loopCount.Value);
        return builder
            .GraphicControl(3).Frame(new byte[] { 0, 1 })
            .GraphicControl(7).Frame(new byte[] { 1, 2 })
            .GraphicControl(100).Frame(new byte[] { 2, 3 })
            .Build();
    }

    [Fact]
    public void RawDelaysRemainAuthored_WhileEveryFrameGetsIntrinsicPositiveSecondsInOrder()
    {
        int?[] authored = { null, 0, 1, 2, 7, 100, 65535 };
        double[] expectedSeconds = { 0.1d, 0.1d, 0.1d, 2 / 100d, 7 / 100d, 100 / 100d, 65535 / 100d };
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette);
        foreach (int? centiseconds in authored)
        {
            if (centiseconds.HasValue)
                builder.GraphicControl(centiseconds.Value);
            builder.Frame(new byte[] { 0 });
        }
        byte[] gif = builder.Build();

        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan plan);
        FrameSchedule schedule = GifAnimationImportPolicy.CreateGifSchedule(decoded);

        Assert.True(decoded.IsSuccess);
        Assert.Equal(authored.Length, decoded.Frames.Count);
        Assert.Equal(authored.Length, schedule.FrameCount);
        for (int i = 0; i < authored.Length; i++)
        {
            GifFrameDelay raw = decoded.Frames[i].Delay;
            Assert.Equal(authored[i].HasValue, raw.IsPresent);
            if (authored[i].HasValue)
                Assert.Equal(authored[i].GetValueOrDefault(), raw.Centiseconds);
            else
                Assert.Equal(GifFrameDelay.Absent, raw);
            Assert.Equal(expectedSeconds[i], GifAnimationImportPolicy.GetFrameDelaySeconds(raw));
            Assert.Equal(expectedSeconds[i], schedule.GetDelaySeconds(i));
        }

        Assert.Equal(authored.Length, plan.FrameCount);
        Assert.Equal(1, plan.FrameWidth);
        Assert.Equal(1, plan.FrameHeight);
        Assert.Null(plan.SecondsPerFrame);
        Assert.Null(plan.Columns);
        Assert.Null(plan.Rows);
        Assert.Empty(plan.Cells);
        AnimationInfo animation = BuildAnimationForTest(gif, out _, out _);
        Assert.Throws<InvalidOperationException>(() => animation.SecondsPerFrame);
    }

    [Fact]
    public void UniformAuthoredDelays_KeepLegacyScalarMeaningOnlyWhenAllNormalizedDelaysAreEqual()
    {
        byte[] allTwo = Builder(1, 1).GlobalPalette(RgbPalette).Loop(0)
            .GraphicControl(2).Frame(new byte[] { 0 })
            .GraphicControl(2).Frame(new byte[] { 1 })
            .GraphicControl(2).Frame(new byte[] { 2 })
            .Build();
        byte[] compatibility = Builder(1, 1).GlobalPalette(RgbPalette).Loop(0)
            .Frame(new byte[] { 0 })
            .GraphicControl(0).Frame(new byte[] { 1 })
            .GraphicControl(1).Frame(new byte[] { 2 })
            .Build();

        AnimationInfo allTwoAnimation = BuildAnimationForTest(allTwo, out _, out AnimationImportPlan allTwoPlan);
        AnimationInfo compatibilityAnimation = BuildAnimationForTest(compatibility, out _, out AnimationImportPlan compatibilityPlan);

        Assert.Equal(0.02f, allTwoPlan.SecondsPerFrame);
        Assert.Equal(0.02f, allTwoAnimation.SecondsPerFrame);
        Assert.Equal(0.1f, compatibilityPlan.SecondsPerFrame);
        Assert.Equal(0.1f, compatibilityAnimation.SecondsPerFrame);
        Assert.Equal(3, compatibilityAnimation.Schedule.FrameCount);
        for (int i = 0; i < 3; i++)
            Assert.Equal(0.1d, compatibilityAnimation.Schedule.GetDelaySeconds(i));
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(true, 65535)]
    public void OnlyAuthoredLoopZeroIsInfinite_FiniteAndAbsentStayRawAndUseDistinctPendingPreview(bool present, int count)
    {
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette);
        if (present)
            builder.Loop(count);
        byte[] gif = builder.Frame(new byte[] { 0 }).Build();

        GifDecodeResult raw = Decode(gif);
        AnimationInfo animation = BuildAnimationForTest(gif, out GifDecodeResult decoded, out _);
        FrameRepetition mapped = GifAnimationImportPolicy.GetGifRepetition(raw.Repetition);

        Assert.Equal(present, raw.Repetition.IsPresent);
        if (present)
            Assert.Equal(count, raw.Repetition.Count);
        else
            Assert.Equal(GifLoopCount.Absent, raw.Repetition);
        Assert.Equal(raw.Repetition, decoded.Repetition);
        Assert.Same(mapped, animation.Repetition);
        if (present && count == 0)
        {
            Assert.Same(FrameRepetition.Infinite, mapped);
            Assert.True(mapped.IsInfinite);
            Assert.False(mapped.CompletionRulesPending);
        }
        else
        {
            Assert.Same(FrameRepetition.PendingCompletionRules, mapped);
            Assert.NotSame(FrameRepetition.Infinite, mapped);
            Assert.False(mapped.IsInfinite);
            Assert.True(mapped.CompletionRulesPending);
            Assert.Equal(0, mapped.PassCount);
        }
    }

    [Fact]
    public void InfiniteVariableDelay_PresentsFrameZeroImmediately_FollowsEachAuthoredDelay_AndWrapsForever()
    {
        AnimationInfo animation = BuildAnimationForTest(VariableThreeFrameGif(), out _, out AnimationImportPlan plan);
        Sprite[] sprites = animation.Sprites;
        Assert.Equal(3, sprites.Length);
        Assert.Null(plan.SecondsPerFrame);
        Assert.True(animation.Repetition.IsInfinite);
        Assert.Equal(3, animation.Schedule.FrameCount);
        Assert.Equal(0.03d, animation.Schedule.GetDelaySeconds(0));
        Assert.Equal(0.07d, animation.Schedule.GetDelaySeconds(1));
        Assert.Equal(1.0d, animation.Schedule.GetDelaySeconds(2));

        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(sprites[0], presenter.Assign(animation, 10.0));
        Assert.Equal(0, presenter.FrameIndex);
        Assert.False(presenter.Completed);
        Assert.Same(sprites[0], presenter.Activate(10.0));
        Assert.Null(presenter.Update(10.029));
        Assert.Same(sprites[0], presenter.CurrentSprite);

        Assert.Same(sprites[1], presenter.Update(10.03));
        Assert.Null(presenter.Update(10.099));
        Assert.Same(sprites[2], presenter.Update(10.10));
        Assert.Null(presenter.Update(11.099));
        Assert.Same(sprites[0], presenter.Update(11.10));
        Assert.Equal(0, presenter.FrameIndex);
        Assert.False(presenter.Completed);

        // The second pass uses frame zero's new due time, then each displayed frame's own delay.
        Assert.Null(presenter.Update(11.129));
        Assert.Same(sprites[1], presenter.Update(11.13));
        double secondPassFrame2Due = 11.13 + 0.07;
        Assert.Null(presenter.Update(secondPassFrame2Due - 0.0005));
        Assert.Same(sprites[2], presenter.Update(secondPassFrame2Due));
        double secondPassWrapDue = secondPassFrame2Due + 1.0;
        Assert.Null(presenter.Update(secondPassWrapDue - 0.0005));
        Assert.Same(sprites[0], presenter.Update(secondPassWrapDue));
        Assert.False(presenter.Completed);
    }

    [Fact]
    public void DueUpdateAdvancesAtMostOneStep_ReanchorsDueToUpdateTime_AndNeverCatchesUpAfterStalls()
    {
        AnimationInfo animation = BuildAnimationForTest(VariableThreeFrameGif(), out _, out _);
        Sprite[] sprites = animation.Sprites;
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(sprites[0], presenter.Assign(animation, 10.0));
        Assert.Same(sprites[0], presenter.Activate(10.0));

        // More than two whole authored intervals late: only frame 0 -> frame 1 happens.
        Assert.Same(sprites[1], presenter.Update(20.0));
        Assert.Equal(1, presenter.FrameIndex);
        Assert.False(presenter.Completed);
        Assert.Null(presenter.Update(20.0));
        Assert.Null(presenter.Update(20.069));
        Assert.Same(sprites[2], presenter.Update(20.07));
        Assert.Equal(2, presenter.FrameIndex);

        // While frame 2 (one full second) is displayed, jump far ahead: only wrap to frame 0.
        Assert.Same(sprites[0], presenter.Update(200.0));
        Assert.Equal(0, presenter.FrameIndex);
        Assert.False(presenter.Completed);
        Assert.Null(presenter.Update(200.0));
        Assert.Null(presenter.Update(200.029));
        Assert.Same(sprites[1], presenter.Update(200.03));
        Assert.Null(presenter.Update(200.099));
        Assert.Same(sprites[2], presenter.Update(200.10));
        Assert.False(presenter.Completed);
    }

    [Fact]
    public void InactiveInfinite_RetainsIndexAndDueWithNoBacklog_OverdueReactivationAdvancesOnlyOnce()
    {
        AnimationInfo animation = BuildAnimationForTest(VariableThreeFrameGif(), out _, out _);
        Sprite[] sprites = animation.Sprites;
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(sprites[0], presenter.Assign(animation, 10.0));
        Assert.Same(sprites[0], presenter.Activate(10.0));
        Assert.Same(sprites[1], presenter.Update(10.03));
        Assert.Null(presenter.Update(10.099));

        presenter.Deactivate();
        Assert.False(presenter.IsActive);
        Assert.Null(presenter.Update(10.10));
        Assert.Null(presenter.Update(10.50));
        Assert.Null(presenter.Update(1000.0));
        Assert.Equal(1, presenter.FrameIndex);
        Assert.Same(sprites[1], presenter.CurrentSprite);
        Assert.False(presenter.Completed);

        // Retain frame 1 and the old due time. Overdue is consumed as one ordinary step to frame 2;
        // no skipped frames are replayed, and the new due is reactivation's rendered update + 1.0 s.
        Assert.Same(sprites[1], presenter.Activate(1000.0));
        Assert.Same(sprites[2], presenter.Update(1000.0));
        Assert.Equal(2, presenter.FrameIndex);
        Assert.Null(presenter.Update(1000.0));
        Assert.Null(presenter.Update(1000.999));
        Assert.Same(sprites[0], presenter.Update(1001.0));
        Assert.Null(presenter.Update(1001.029));
        Assert.Same(sprites[1], presenter.Update(1001.03));
        Assert.False(presenter.Completed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    public void FrameZeroAbsentZeroOrOneCentisecond_SchedulesFirstDueAtCompatibility100ms(int? rawDelay)
    {
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette).Loop(0);
        if (rawDelay.HasValue)
            builder.GraphicControl(rawDelay.Value);
        byte[] gif = builder.Frame(new byte[] { 0 }).GraphicControl(2).Frame(new byte[] { 1 }).Build();
        AnimationInfo animation = BuildAnimationForTest(gif, out GifDecodeResult decoded, out _);

        Assert.Equal(rawDelay.HasValue, decoded.Frames[0].Delay.IsPresent);
        Assert.Equal(0.1d, animation.Schedule.GetDelaySeconds(0));
        Assert.Equal(0.02d, animation.Schedule.GetDelaySeconds(1));
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(animation.Sprites[0], presenter.Assign(animation, 5.0));
        Assert.Same(animation.Sprites[0], presenter.Activate(5.0));
        Assert.Null(presenter.Update(5.099));
        Assert.Same(animation.Sprites[1], presenter.Update(5.1));
        Assert.Null(presenter.Update(5.119));
        Assert.Same(animation.Sprites[0], presenter.Update(5.12));
    }

    [Fact]
    public void OneFrameInfinite_StaysOnFrameZeroAtEveryDueTime_AndIsNeverCompleted()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette).Loop(0)
            .GraphicControl(7).Frame(new byte[] { 2 }).Build();
        AnimationInfo animation = BuildAnimationForTest(gif, out GifDecodeResult decoded, out _);
        Assert.Same(FrameRepetition.Infinite, animation.Repetition);
        Assert.Equal(new GifLoopCount(0), decoded.Repetition);
        Assert.Equal(new GifFrameDelay(7), decoded.Frames[0].Delay);
        Assert.Single(animation.Sprites);
        Assert.Equal(0.07f, animation.SecondsPerFrame);

        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(animation.Sprites[0], presenter.Assign(animation, 20.0));
        Assert.Same(animation.Sprites[0], presenter.Activate(20.0));
        Assert.Null(presenter.Update(20.069));
        Assert.Null(presenter.Update(20.07));
        Assert.Equal(0, presenter.FrameIndex);
        Assert.Same(animation.Sprites[0], presenter.CurrentSprite);
        Assert.False(presenter.Completed);
        Assert.Null(presenter.Update(20.08));
        Assert.Null(presenter.Update(20.14));
        Assert.Null(presenter.Update(1000000.0));
        Assert.Null(presenter.Update(2000000.0));
        Assert.True(presenter.IsActive);
        Assert.Equal(0, presenter.FrameIndex);
        Assert.Same(animation.Sprites[0], presenter.CurrentSprite);
        Assert.False(presenter.Completed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(3)]
    public void FiniteOrAbsentLoop_UsesExplicitInterimPreview_NotCompletedOrInfiniteClaim_Until50(int? finiteCount)
    {
        byte[] gif = VariableThreeFrameGif(loopZero: false, loopCount: finiteCount);
        AnimationInfo animation = BuildAnimationForTest(gif, out GifDecodeResult decoded, out _);
        Assert.Same(FrameRepetition.PendingCompletionRules, animation.Repetition);
        Assert.False(animation.Repetition.IsInfinite);
        Assert.True(animation.Repetition.CompletionRulesPending);
        Assert.Equal(finiteCount.HasValue, decoded.Repetition.IsPresent);
        if (finiteCount.HasValue)
            Assert.Equal(finiteCount.Value, decoded.Repetition.Count);

        // Interim preview only: even a would-be one-pass finite count wraps to frame zero without
        // ever reporting completion. Authored pass budgets/restart remain #50 work, not delivered here.
        Sprite[] sprites = animation.Sprites;
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Same(sprites[0], presenter.Assign(animation, 0.0));
        Assert.Same(sprites[0], presenter.Activate(0.0));
        Assert.Same(sprites[1], presenter.Update(0.03));
        Assert.Same(sprites[2], presenter.Update(0.10));
        Assert.Same(sprites[0], presenter.Update(1.10));
        Assert.False(presenter.Completed);
        presenter.Deactivate();
        Assert.Null(presenter.Update(50.0));
        Assert.Same(sprites[0], presenter.CurrentSprite);
        Assert.Same(sprites[0], presenter.Activate(50.0));
        Assert.Same(sprites[1], presenter.Update(50.0));
        Assert.Same(sprites[2], presenter.Update(50.07));
        Assert.Same(sprites[0], presenter.Update(51.07));
        Assert.False(presenter.Completed);
    }

    [Fact]
    public void DetachedAnimator_WithExplicitMonotonicTime_PresentsRenderedVariableDelaysAndOneStepWrap()
    {
        AnimationInfo animation = BuildAnimationForTest(VariableThreeFrameGif(), out _, out _);
        Sprite[] sprites = animation.Sprites;
        double now = 100.0;
        List<Sprite> shown = new List<Sprite>();
        ModImageAnimator animator = (ModImageAnimator)FormatterServices.GetUninitializedObject(typeof(ModImageAnimator));
        animator.InitializeForTests(() => now, shown.Add);

        animator.ActivateAnimation();
        Assert.Empty(shown);
        animator.Animation = animation;
        Assert.Single(shown);
        Assert.Same(sprites[0], shown[0]);

        now = 100.029;
        animator.UpdateAnimation();
        Assert.Single(shown);
        now = 100.03;
        animator.UpdateAnimation();
        Assert.Equal(2, shown.Count);
        Assert.Same(sprites[1], shown[1]);
        now = 100.10;
        animator.UpdateAnimation();
        Assert.Equal(3, shown.Count);
        Assert.Same(sprites[2], shown[2]);

        // A multi-interval stall produces one newly presented frame, not a backlog.
        now = 500.0;
        animator.UpdateAnimation();
        Assert.Equal(4, shown.Count);
        Assert.Same(sprites[0], shown[3]);
        animator.UpdateAnimation();
        Assert.Equal(4, shown.Count);

        // Disabled renders present nothing and retain frame 0. Re-enabling immediately presents
        // the retained frame; the first overdue rendered update advances only to frame 1.
        animator.DeactivateAnimation();
        now = 600.0;
        animator.UpdateAnimation();
        Assert.Equal(4, shown.Count);
        animator.ActivateAnimation();
        Assert.Equal(5, shown.Count);
        Assert.Same(sprites[0], shown[4]);
        animator.UpdateAnimation();
        Assert.Equal(6, shown.Count);
        Assert.Same(sprites[1], shown[5]);
        animator.UpdateAnimation();
        Assert.Equal(6, shown.Count);
        now = 600.069;
        animator.UpdateAnimation();
        Assert.Equal(6, shown.Count);
        now = 600.07;
        animator.UpdateAnimation();
        Assert.Equal(7, shown.Count);
        Assert.Same(sprites[2], shown[6]);
        now = 601.069;
        animator.UpdateAnimation();
        Assert.Equal(7, shown.Count);
        now = 601.07;
        animator.UpdateAnimation();
        Assert.Equal(8, shown.Count);
        Assert.Same(sprites[0], shown[7]);
        Assert.Same(animation, animator.Animation);
    }
}
