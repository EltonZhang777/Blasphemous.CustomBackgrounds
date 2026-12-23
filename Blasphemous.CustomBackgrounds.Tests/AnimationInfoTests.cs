using System;
using System.Runtime.Serialization;
using Blasphemous.CustomBackgrounds.Components.Animations;
using UnityEngine;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class AnimationInfoTests
{
    private static Sprite[] CreateSprites(int count)
    {
        Sprite[] sprites = new Sprite[count];
        for (int i = 0; i < count; i++)
            sprites[i] = (Sprite)FormatterServices.GetUninitializedObject(typeof(Sprite));

        return sprites;
    }

    [Fact]
    public void FrameRepetition_FiniteRequiresAtLeastOnePass_AndRulesExposeTheirMeaning()
    {
        Assert.True(FrameRepetition.Infinite.IsInfinite);
        Assert.Equal(0, FrameRepetition.Infinite.PassCount);

        Assert.False(FrameRepetition.Once.IsInfinite);
        Assert.Equal(1, FrameRepetition.Once.PassCount);

        FrameRepetition threePasses = FrameRepetition.Finite(3);
        Assert.False(threePasses.IsInfinite);
        Assert.Equal(3, threePasses.PassCount);

        Assert.Throws<ArgumentOutOfRangeException>(() => FrameRepetition.Finite(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameRepetition.Finite(-2));
    }

    [Fact]
    public void AnimationInfo_LegacyUniformConstructor_KeepsValidationAndMapsToIndefiniteUniformSchedule()
    {
        Assert.Throws<Exception>(() => new AnimationInfo(null, 0.5f));
        Assert.Throws<Exception>(() => new AnimationInfo(new Sprite[0], 0.5f));

        Sprite[] sprites = CreateSprites(3);
        float[] invalidIntervals = { 0f, -1f, float.NaN };
        foreach (float secondsPerFrame in invalidIntervals)
        {
            Assert.Throws<Exception>(() => new AnimationInfo(sprites, secondsPerFrame));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationInfo(sprites, float.PositiveInfinity));

        AnimationInfo animation = new AnimationInfo(sprites, 0.25f);

        Assert.Same(sprites, animation.Sprites);
        Assert.Equal(0.25f, animation.SecondsPerFrame);
        Assert.NotNull(animation.Schedule);
        Assert.Equal(3, animation.Schedule.FrameCount);
        for (int i = 0; i < 3; i++)
            Assert.Equal(0.25, animation.Schedule.GetDelaySeconds(i));
        Assert.True(animation.Repetition.IsInfinite);
    }

    [Fact]
    public void AnimationInfo_AdditiveConstructor_ValidatesInputs_AndCarriesExplicitTimingAndRepetition()
    {
        Sprite[] sprites = CreateSprites(3);
        FrameSchedule twoDelays = FrameSchedule.Uniform(2, 0.5);
        FrameSchedule variableDelays = new FrameSchedule(0.125, 0.5, 0.25);

        Assert.Throws<Exception>(() => new AnimationInfo(null, variableDelays, FrameRepetition.Infinite));
        Assert.Throws<Exception>(() => new AnimationInfo(new Sprite[0], variableDelays, FrameRepetition.Infinite));
        Assert.Throws<ArgumentNullException>(() => new AnimationInfo(sprites, null, FrameRepetition.Infinite));
        Assert.Throws<ArgumentNullException>(() => new AnimationInfo(sprites, variableDelays, null));
        Assert.Throws<ArgumentException>(() => new AnimationInfo(sprites, twoDelays, FrameRepetition.Infinite));

        AnimationInfo uniform = new AnimationInfo(sprites, FrameSchedule.Uniform(3, 0.25), FrameRepetition.Finite(2));

        Assert.Same(sprites, uniform.Sprites);
        Assert.Equal(0.25f, uniform.SecondsPerFrame);
        Assert.Equal(3, uniform.Schedule.FrameCount);
        Assert.False(uniform.Repetition.IsInfinite);
        Assert.Equal(2, uniform.Repetition.PassCount);

        AnimationInfo variable = new AnimationInfo(sprites, variableDelays, FrameRepetition.Once);

        Assert.Same(variableDelays, variable.Schedule);
        Assert.Equal(0.125, variable.Schedule.GetDelaySeconds(0));
        Assert.Equal(0.5, variable.Schedule.GetDelaySeconds(1));
        Assert.Equal(0.25, variable.Schedule.GetDelaySeconds(2));
        Assert.False(variable.Repetition.IsInfinite);
        Assert.Equal(1, variable.Repetition.PassCount);
        Assert.Throws<InvalidOperationException>(() => variable.SecondsPerFrame);
    }

    [Fact]
    public void AnimationInfo_AdditiveUniformSchedule_ExposesFloatScalarOnlyWhenRepresentableAsPositiveFiniteFloat()
    {
        Sprite[] sprites = CreateSprites(2);

        AnimationInfo representable = new AnimationInfo(sprites, FrameSchedule.Uniform(2, 0.25), FrameRepetition.Infinite);
        Assert.Equal(0.25f, representable.SecondsPerFrame);

        AnimationInfo floatMax = new AnimationInfo(sprites, FrameSchedule.Uniform(2, float.MaxValue), FrameRepetition.Infinite);
        Assert.Equal(float.MaxValue, floatMax.SecondsPerFrame);

        AnimationInfo floatEpsilon = new AnimationInfo(sprites, FrameSchedule.Uniform(2, float.Epsilon), FrameRepetition.Infinite);
        Assert.Equal(float.Epsilon, floatEpsilon.SecondsPerFrame);

        double[] unrepresentableDelays = { double.MaxValue, 1e-300, (double)float.MaxValue * 2.0 };
        foreach (double delay in unrepresentableDelays)
        {
            AnimationInfo animation = new AnimationInfo(sprites, FrameSchedule.Uniform(2, delay), FrameRepetition.Infinite);

            Assert.Equal(delay, animation.Schedule.GetDelaySeconds(0));
            Assert.Equal(delay, animation.Schedule.GetDelaySeconds(1));
            Assert.Throws<InvalidOperationException>(() => animation.SecondsPerFrame);
        }
    }

    [Fact]
    public void AnimationInfo_LegacyConstructor_RetainsRepresentableFloatIntervalsAtExtremes()
    {
        Sprite[] sprites = CreateSprites(2);

        AnimationInfo tiny = new AnimationInfo(sprites, float.Epsilon);
        Assert.Equal(float.Epsilon, tiny.SecondsPerFrame);
        Assert.Equal((double)float.Epsilon, tiny.Schedule.GetDelaySeconds(0));
        Assert.Equal((double)float.Epsilon, tiny.Schedule.GetDelaySeconds(1));

        AnimationInfo huge = new AnimationInfo(sprites, float.MaxValue);
        Assert.Equal(float.MaxValue, huge.SecondsPerFrame);
        Assert.Equal((double)float.MaxValue, huge.Schedule.GetDelaySeconds(0));
        Assert.Equal((double)float.MaxValue, huge.Schedule.GetDelaySeconds(1));
    }
}
