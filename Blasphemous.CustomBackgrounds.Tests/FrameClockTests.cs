using System;
using Blasphemous.CustomBackgrounds.Components.Animations;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class FrameClockTests
{
    private static void AssertFrame(FrameClockResult result, int expectedFrameIndex, bool expectedCompleted)
    {
        Assert.Equal(expectedFrameIndex, result.FrameIndex);
        Assert.Equal(expectedCompleted, result.Completed);
    }

    [Fact]
    public void Activation_ShowsFrameZeroImmediately_AndSchedulesFromFrameZeroDelay()
    {
        FrameSchedule schedule = new FrameSchedule(0.125, 2.0, 0.25);
        FrameClock clock = new FrameClock(schedule, FrameRepetition.Infinite);

        Assert.False(clock.IsActive);
        Assert.False(clock.Completed);
        Assert.Equal(0, clock.FrameIndex);

        FrameClockResult activated = clock.Activate(10.0);

        Assert.True(clock.IsActive);
        AssertFrame(activated, 0, false);
        AssertFrame(clock.Update(10.124), 0, false);
        AssertFrame(clock.Update(10.125), 1, false);
        AssertFrame(clock.Update(12.124), 1, false);
        AssertFrame(clock.Update(12.125), 2, false);
        AssertFrame(clock.Update(12.374), 2, false);
        AssertFrame(clock.Update(12.375), 0, false);
    }

    [Fact]
    public void InfiniteMultiFrame_ShowsEveryFrameForItsFullInterval_ThenWrapsToFrameZero()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(4, 0.25), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.10), 0, false);
        AssertFrame(clock.Update(0.25), 1, false);
        AssertFrame(clock.Update(0.49), 1, false);
        AssertFrame(clock.Update(0.50), 2, false);
        AssertFrame(clock.Update(0.74), 2, false);
        AssertFrame(clock.Update(0.75), 3, false);
        AssertFrame(clock.Update(0.99), 3, false);
        AssertFrame(clock.Update(1.00), 0, false);
        AssertFrame(clock.Update(1.25), 1, false);
        AssertFrame(clock.Update(1.50), 2, false);
        AssertFrame(clock.Update(1.75), 3, false);
        AssertFrame(clock.Update(2.00), 0, false);

        Assert.False(clock.Completed);
    }

    [Fact]
    public void UniformOneSecondDelay_HoldsEachFrameForOneSecond()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 1.0), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(5.0), 0, false);
        AssertFrame(clock.Update(5.999), 0, false);
        AssertFrame(clock.Update(6.0), 1, false);
        AssertFrame(clock.Update(6.999), 1, false);
        AssertFrame(clock.Update(7.0), 2, false);
        AssertFrame(clock.Update(7.999), 2, false);
        AssertFrame(clock.Update(8.0), 0, false);
        AssertFrame(clock.Update(8.999), 0, false);
        AssertFrame(clock.Update(9.0), 1, false);

        Assert.False(clock.Completed);
    }

    [Fact]
    public void OneFrameInfinite_StaysOnFrameZero_AndNeverCompletes()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(1, 0.5), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);

        double[] updateTimes = { 0.25, 0.499, 0.5, 0.75, 1.0, 5.0, 1000.0 };
        foreach (double time in updateTimes)
        {
            AssertFrame(clock.Update(time), 0, false);
            Assert.Equal(0, clock.FrameIndex);
            Assert.False(clock.Completed);
        }

        Assert.True(clock.IsActive);
    }

    [Fact]
    public void StallAcrossSeveralIntervals_AdvancesAtMostOnce_AndSchedulesFromUpdateTime()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(4, 0.5), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.1), 0, false);
        AssertFrame(clock.Update(10.0), 1, false);
        AssertFrame(clock.Update(10.0), 1, false);
        AssertFrame(clock.Update(10.499), 1, false);
        AssertFrame(clock.Update(10.5), 2, false);
        AssertFrame(clock.Update(10.5), 2, false);
        AssertFrame(clock.Update(10.999), 2, false);
        AssertFrame(clock.Update(11.0), 3, false);
        AssertFrame(clock.Update(11.0), 3, false);

        Assert.False(clock.Completed);
    }

    [Fact]
    public void StallOnVariableSchedule_UsesNewlyDisplayedFramesDelayForNextDueTime()
    {
        FrameClock clock = new FrameClock(new FrameSchedule(0.5, 2.0, 0.25), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(10.0), 1, false);
        AssertFrame(clock.Update(11.999), 1, false);
        AssertFrame(clock.Update(12.0), 2, false);
        AssertFrame(clock.Update(12.249), 2, false);
        AssertFrame(clock.Update(12.25), 0, false);
        AssertFrame(clock.Update(12.749), 0, false);
        AssertFrame(clock.Update(12.75), 1, false);

        Assert.False(clock.Completed);
    }

    [Fact]
    public void Inactive_RetainsFrameAndDueTime_WithoutAdvancing()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 0.5), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);

        clock.Deactivate();
        Assert.False(clock.IsActive);

        AssertFrame(clock.Update(1.0), 1, false);
        AssertFrame(clock.Update(5.0), 1, false);
        AssertFrame(clock.Update(50.0), 1, false);
        Assert.Equal(1, clock.FrameIndex);
        Assert.False(clock.Completed);
    }

    [Fact]
    public void ReactivationBeforeDueTime_KeepsOriginalDueTime()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 0.5), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(10.0), 0, false);
        AssertFrame(clock.Update(10.1), 0, false);
        clock.Deactivate();

        AssertFrame(clock.Update(10.2), 0, false);
        AssertFrame(clock.Update(10.3), 0, false);
        AssertFrame(clock.Activate(10.4), 0, false);
        AssertFrame(clock.Update(10.499), 0, false);
        AssertFrame(clock.Update(10.5), 1, false);

        Assert.False(clock.Completed);
    }

    [Fact]
    public void OverdueReactivation_MakesAtMostOneNormalAdvance()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(4, 0.5), FrameRepetition.Infinite);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);
        clock.Deactivate();

        AssertFrame(clock.Update(100.0), 1, false);
        AssertFrame(clock.Update(101.0), 1, false);
        Assert.False(clock.Completed);

        AssertFrame(clock.Activate(100.0), 1, false);
        AssertFrame(clock.Update(100.0), 2, false);
        AssertFrame(clock.Update(100.0), 2, false);
        AssertFrame(clock.Update(100.499), 2, false);
        AssertFrame(clock.Update(100.5), 3, false);
        AssertFrame(clock.Update(100.5), 3, false);
        AssertFrame(clock.Update(101.0), 0, false);

        Assert.False(clock.Completed);
    }
}
