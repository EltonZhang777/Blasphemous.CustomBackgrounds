using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Blasphemous.CustomBackgrounds.Components.Animations;
using UnityEngine;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class FrameAnimationPresenterTests
{
    private static Sprite[] CreateSprites(int count)
    {
        Sprite[] sprites = new Sprite[count];
        for (int i = 0; i < count; i++)
            sprites[i] = (Sprite)FormatterServices.GetUninitializedObject(typeof(Sprite));

        return sprites;
    }

    private static ModImageAnimator CreateDetachedAnimator(Func<double> monotonicTime, Action<Sprite> presentSprite)
    {
        ModImageAnimator animator = (ModImageAnimator)FormatterServices.GetUninitializedObject(typeof(ModImageAnimator));
        animator.InitializeForTests(monotonicTime, presentSprite);
        return animator;
    }

    [Fact]
    public void LegacyUniformAnimationInfo_AssignedThroughAdapter_RepeatsEveryFrameUniformlyForever()
    {
        Sprite[] sprites = CreateSprites(3);
        AnimationInfo animation = new AnimationInfo(sprites, 0.5f);

        Assert.Same(sprites, animation.Sprites);
        Assert.Equal(0.5f, animation.SecondsPerFrame);

        double now = 0.0;
        List<Sprite> presentedSprites = new List<Sprite>();
        ModImageAnimator animator = CreateDetachedAnimator(() => now, presentedSprites.Add);

        // AddComponent enables the animator before callers assign the legacy Animation property.
        animator.ActivateAnimation();
        Assert.Null(animator.Animation);
        Assert.Empty(presentedSprites);

        // Assign through the existing public animator surface.
        animator.Animation = animation;

        Assert.Same(animation, animator.Animation);
        Assert.Single(presentedSprites);
        Assert.Same(sprites[0], presentedSprites[0]);

        int[] presentedOrder = { 1, 2, 0, 1, 2, 0, 1, 2, 0, 1, 2, 0 };
        int expectedPresentationCount = 1;
        double dueTime = 0.5;
        foreach (int expectedIndex in presentedOrder)
        {
            now = dueTime - 0.1;
            animator.UpdateAnimation();
            Assert.Equal(expectedPresentationCount, presentedSprites.Count);

            now = dueTime;
            animator.UpdateAnimation();

            expectedPresentationCount++;
            Assert.Equal(expectedPresentationCount, presentedSprites.Count);
            Assert.Same(sprites[expectedIndex], presentedSprites[presentedSprites.Count - 1]);
            Assert.Same(animation, animator.Animation);
            dueTime += 0.5;
        }

        // The same infinite uniform run is retained across a real disable/enable transition.
        now = 6.1;
        animator.DeactivateAnimation();
        now = 6.5;
        animator.UpdateAnimation();
        Assert.Equal(expectedPresentationCount, presentedSprites.Count);

        now = 10.0;
        animator.ActivateAnimation();
        expectedPresentationCount++;
        Assert.Equal(expectedPresentationCount, presentedSprites.Count);
        Assert.Same(sprites[0], presentedSprites[presentedSprites.Count - 1]);

        animator.UpdateAnimation();
        expectedPresentationCount++;
        Assert.Equal(expectedPresentationCount, presentedSprites.Count);
        Assert.Same(sprites[1], presentedSprites[presentedSprites.Count - 1]);

        animator.UpdateAnimation();
        Assert.Equal(expectedPresentationCount, presentedSprites.Count);
    }

    [Fact]
    public void InfinitePresentation_RetainsFrameAcrossDeactivation_AndOverdueReactivationAdvancesOnce()
    {
        Sprite[] sprites = CreateSprites(4);
        AnimationInfo animation = new AnimationInfo(sprites, FrameSchedule.Uniform(4, 0.5), FrameRepetition.Infinite);
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();

        Assert.Equal(0.5f, animation.SecondsPerFrame);
        Assert.Same(sprites[0], presenter.Assign(animation, 0.0));
        Assert.Null(presenter.Update(50.0));
        Assert.Equal(0, presenter.FrameIndex);

        Assert.Same(sprites[0], presenter.Activate(100.0));
        Assert.Null(presenter.Update(100.499));
        Assert.Same(sprites[1], presenter.Update(100.5));
        Assert.Equal(1, presenter.FrameIndex);

        presenter.Deactivate();
        Assert.False(presenter.IsActive);
        Assert.Null(presenter.Update(200.0));
        Assert.Equal(1, presenter.FrameIndex);

        Assert.Same(sprites[1], presenter.Activate(200.0));
        Assert.Same(sprites[2], presenter.Update(200.0));
        Assert.Null(presenter.Update(200.0));
        Assert.Same(sprites[2], presenter.CurrentSprite);
        Assert.Null(presenter.Update(200.499));
        Assert.Same(sprites[3], presenter.Update(200.5));
        Assert.Same(sprites[0], presenter.Update(201.0));
        Assert.False(presenter.Completed);
    }

    [Fact]
    public void VariableFinitePresentation_ReportsCompletedHoldsFinalSprite_AndRestartsFreshOnReactivation()
    {
        Sprite[] sprites = CreateSprites(3);
        AnimationInfo animation = new AnimationInfo(sprites, new FrameSchedule(0.25, 0.75, 0.5), FrameRepetition.Finite(2));

        Assert.Throws<InvalidOperationException>(() => animation.SecondsPerFrame);

        FrameAnimationPresenter presenter = new FrameAnimationPresenter();
        Assert.Null(presenter.Activate(0.0));
        Assert.Same(sprites[0], presenter.Assign(animation, 0.0));

        Assert.False(presenter.Completed);
        Assert.Null(presenter.Update(0.249));
        Assert.Same(sprites[1], presenter.Update(0.25));
        Assert.Null(presenter.Update(0.999));
        Assert.Same(sprites[2], presenter.Update(1.0));
        Assert.Null(presenter.Update(1.499));
        Assert.False(presenter.Completed);
        Assert.Same(sprites[0], presenter.Update(1.5));
        Assert.Null(presenter.Update(1.749));
        Assert.Same(sprites[1], presenter.Update(1.75));
        Assert.Null(presenter.Update(2.499));
        Assert.Same(sprites[2], presenter.Update(2.5));
        Assert.Null(presenter.Update(2.999));
        Assert.False(presenter.Completed);

        Assert.Null(presenter.Update(3.0));
        Assert.True(presenter.Completed);
        Assert.Equal(2, presenter.FrameIndex);
        Assert.Same(sprites[2], presenter.CurrentSprite);
        Assert.Null(presenter.Update(10.0));
        Assert.True(presenter.Completed);

        presenter.Deactivate();
        Assert.Null(presenter.Update(11.0));
        Assert.True(presenter.Completed);

        Assert.Same(sprites[0], presenter.Activate(20.0));
        Assert.False(presenter.Completed);
        Assert.Equal(0, presenter.FrameIndex);
        Assert.Null(presenter.Update(20.249));
        Assert.Same(sprites[1], presenter.Update(20.25));
        Assert.Null(presenter.Update(20.999));
        Assert.Same(sprites[2], presenter.Update(21.0));
        Assert.Same(sprites[0], presenter.Update(21.5));
        Assert.Same(sprites[1], presenter.Update(21.75));
        Assert.Same(sprites[2], presenter.Update(22.5));
        Assert.Null(presenter.Update(23.0));
        Assert.True(presenter.Completed);
        Assert.Same(sprites[2], presenter.CurrentSprite);
    }

    [Fact]
    public void AssignNull_ClearsAnimation_WithoutChangingActivationOrPresentingSprite()
    {
        Sprite[] sprites = CreateSprites(2);
        AnimationInfo animation = new AnimationInfo(sprites, 0.5f);
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();

        Assert.Null(presenter.Activate(0.0));
        Assert.Same(sprites[0], presenter.Assign(animation, 0.0));

        Assert.Null(presenter.Assign(null, 0.1));
        Assert.Null(presenter.Animation);
        Assert.Null(presenter.CurrentSprite);
        Assert.True(presenter.IsActive);
        Assert.False(presenter.Completed);
        Assert.Null(presenter.Update(1.0));
    }

    [Fact]
    public void Assign_WhenActivationThrows_KeepsPreviousAnimationAndClockState()
    {
        Sprite[] oldSprites = CreateSprites(2);
        Sprite[] rejectedSprites = CreateSprites(2);
        AnimationInfo oldAnimation = new AnimationInfo(oldSprites, 0.5f);
        AnimationInfo rejectedAnimation = new AnimationInfo(rejectedSprites, FrameSchedule.Uniform(2, 1e-300), FrameRepetition.Infinite);
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();

        Assert.Null(presenter.Activate(0.0));
        Assert.Same(oldSprites[0], presenter.Assign(oldAnimation, 0.0));
        Assert.Same(oldSprites[1], presenter.Update(0.5));
        Assert.Equal(1, presenter.FrameIndex);

        Assert.Throws<ArgumentOutOfRangeException>(() => presenter.Assign(rejectedAnimation, 1.0));

        Assert.True(presenter.IsActive);
        Assert.Same(oldAnimation, presenter.Animation);
        Assert.Equal(1, presenter.FrameIndex);
        Assert.False(presenter.Completed);
        Assert.Same(oldSprites[1], presenter.CurrentSprite);
        Assert.Null(presenter.Update(0.999));
        Assert.Same(oldSprites[0], presenter.Update(1.0));
    }

    [Fact]
    public void Activate_WhenClockActivationThrows_DoesNotMarkPresenterActive()
    {
        Sprite[] sprites = CreateSprites(2);
        AnimationInfo animation = new AnimationInfo(sprites, FrameSchedule.Uniform(2, 1e-300), FrameRepetition.Infinite);
        FrameAnimationPresenter presenter = new FrameAnimationPresenter();

        Assert.Same(sprites[0], presenter.Assign(animation, 0.0));
        Assert.False(presenter.IsActive);

        Assert.Throws<ArgumentOutOfRangeException>(() => presenter.Activate(1.0));

        Assert.False(presenter.IsActive);
        Assert.Same(animation, presenter.Animation);
        Assert.Equal(0, presenter.FrameIndex);
        Assert.False(presenter.Completed);
        Assert.Same(sprites[0], presenter.CurrentSprite);
        Assert.Null(presenter.Update(1.0));

        Assert.Same(sprites[0], presenter.Activate(0.0));
        Assert.True(presenter.IsActive);
        Assert.Same(sprites[1], presenter.Update(1e-300));
    }

    [Fact]
    public void ModImageAnimator_FailedAnimationAssignment_KeepsPreviousAnimationAndPresentedState()
    {
        Sprite[] oldSprites = CreateSprites(2);
        Sprite[] rejectedSprites = CreateSprites(2);
        AnimationInfo oldAnimation = new AnimationInfo(oldSprites, 0.5f);
        AnimationInfo rejectedAnimation = new AnimationInfo(rejectedSprites, FrameSchedule.Uniform(2, 1e-300), FrameRepetition.Infinite);
        double now = 0.0;
        List<Sprite> presentedSprites = new List<Sprite>();
        ModImageAnimator animator = CreateDetachedAnimator(() => now, presentedSprites.Add);

        animator.ActivateAnimation();
        animator.Animation = oldAnimation;
        now = 0.5;
        animator.UpdateAnimation();

        Assert.Same(oldAnimation, animator.Animation);
        Assert.Equal(2, presentedSprites.Count);
        Assert.Same(oldSprites[1], presentedSprites[1]);

        now = 1.0;
        Assert.Throws<ArgumentOutOfRangeException>(() => { animator.Animation = rejectedAnimation; });

        Assert.Same(oldAnimation, animator.Animation);
        Assert.Equal(2, presentedSprites.Count);
        Assert.Same(oldSprites[1], presentedSprites[presentedSprites.Count - 1]);

        animator.UpdateAnimation();

        Assert.Equal(3, presentedSprites.Count);
        Assert.Same(oldSprites[0], presentedSprites[2]);
    }

    [Fact]
    public void ModImageAnimator_FailedActivation_DoesNotPresentOrReplaceAssignedAnimation()
    {
        Sprite[] sprites = CreateSprites(2);
        AnimationInfo animation = new AnimationInfo(sprites, FrameSchedule.Uniform(2, 1e-300), FrameRepetition.Infinite);
        double now = 0.0;
        List<Sprite> presentedSprites = new List<Sprite>();
        ModImageAnimator animator = CreateDetachedAnimator(() => now, presentedSprites.Add);

        animator.Animation = animation;
        Assert.Single(presentedSprites);
        Assert.Same(sprites[0], presentedSprites[0]);

        now = 1.0;
        Assert.Throws<ArgumentOutOfRangeException>(() => animator.ActivateAnimation());

        Assert.Same(animation, animator.Animation);
        Assert.Single(presentedSprites);

        animator.UpdateAnimation();

        Assert.Single(presentedSprites);

        Sprite[] replacementSprites = CreateSprites(2);
        AnimationInfo replacement = new AnimationInfo(replacementSprites, 0.5f);
        animator.Animation = replacement;
        Assert.Same(replacement, animator.Animation);
        Assert.Equal(2, presentedSprites.Count);
        Assert.Same(replacementSprites[0], presentedSprites[1]);

        now = 1.5;
        animator.UpdateAnimation();
        Assert.Equal(2, presentedSprites.Count);

        animator.ActivateAnimation();
        Assert.Equal(3, presentedSprites.Count);
        Assert.Same(replacementSprites[0], presentedSprites[2]);

        now = 2.0;
        animator.UpdateAnimation();
        Assert.Equal(4, presentedSprites.Count);
        Assert.Same(replacementSprites[1], presentedSprites[3]);
    }
}
