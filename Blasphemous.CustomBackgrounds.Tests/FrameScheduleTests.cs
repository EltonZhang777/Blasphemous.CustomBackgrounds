using System;
using Blasphemous.CustomBackgrounds.Components.Animations;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class FrameScheduleTests
{
    [Fact]
    public void FrameSchedule_RejectsNullEmptyNonPositiveAndNonFiniteDelays()
    {
        Assert.Throws<ArgumentNullException>(() => new FrameSchedule((double[])null!));
        Assert.Throws<ArgumentException>(() => new FrameSchedule());

        double[][] invalidDelays =
        {
            new[] { 0.0 },
            new[] { -0.5 },
            new[] { double.NaN },
            new[] { double.PositiveInfinity },
            new[] { double.NegativeInfinity },
            new[] { 0.5, 0.0 },
            new[] { 0.5, -0.25 },
        };

        foreach (double[] delays in invalidDelays)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new FrameSchedule(delays));
        }
    }

    [Fact]
    public void FrameSchedule_Uniform_RejectsInvalidFrameCountAndInterval()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameSchedule.Uniform(0, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameSchedule.Uniform(-2, 0.5));

        double[] invalidIntervals = { 0.0, -1.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
        foreach (double secondsPerFrame in invalidIntervals)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => FrameSchedule.Uniform(3, secondsPerFrame));
        }

        FrameSchedule schedule = FrameSchedule.Uniform(3, 0.25);

        Assert.Equal(3, schedule.FrameCount);
        Assert.Equal(0.25, schedule.GetDelaySeconds(0));
        Assert.Equal(0.25, schedule.GetDelaySeconds(1));
        Assert.Equal(0.25, schedule.GetDelaySeconds(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.GetDelaySeconds(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => schedule.GetDelaySeconds(3));
    }

    [Fact]
    public void FrameSchedule_CopiesDelays_SoCallerMutationDoesNotAlterSchedule()
    {
        double[] delays = { 0.25, 0.75 };
        FrameSchedule schedule = new FrameSchedule(delays);

        delays[0] = 5.0;
        delays[1] = 10.0;

        Assert.Equal(0.25, schedule.GetDelaySeconds(0));
        Assert.Equal(0.75, schedule.GetDelaySeconds(1));
    }

    [Fact]
    public void FrameClock_RejectsNullInputs_AndNonFiniteMonotonicTime()
    {
        Assert.Throws<ArgumentNullException>(() => new FrameClock(null, FrameRepetition.Infinite));
        Assert.Throws<ArgumentNullException>(() => new FrameClock(FrameSchedule.Uniform(2, 0.5), null));

        FrameClock clock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Infinite);
        double[] invalidTimes = { double.NaN, double.PositiveInfinity, double.NegativeInfinity };

        foreach (double time in invalidTimes)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Activate(time));
            Assert.False(clock.IsActive);
            Assert.Equal(0, clock.FrameIndex);
        }

        clock.Activate(0.0);
        foreach (double time in invalidTimes)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => clock.Update(time));
            Assert.True(clock.IsActive);
            Assert.Equal(0, clock.FrameIndex);
            Assert.False(clock.Completed);
        }

        Assert.Equal(1, clock.Update(0.5).FrameIndex);
    }
}
