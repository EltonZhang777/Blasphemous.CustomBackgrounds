using System;
using Blasphemous.CustomBackgrounds.Components.Animations;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class FrameClockDeadlineTests
{
    private static void AssertFrame(FrameClockResult result, int expectedFrameIndex, bool expectedCompleted)
    {
        Assert.Equal(expectedFrameIndex, result.FrameIndex);
        Assert.Equal(expectedCompleted, result.Completed);
    }

    [Fact]
    public void Activate_UnrepresentableDeadline_ThrowsWithoutChangingState()
    {
        const double hugeDelay = 1e308;
        FrameClock overflowClock = new FrameClock(FrameSchedule.Uniform(2, hugeDelay), FrameRepetition.Infinite);

        Assert.Throws<ArgumentOutOfRangeException>(() => overflowClock.Activate(double.MaxValue));
        Assert.False(overflowClock.IsActive);
        Assert.Equal(0, overflowClock.FrameIndex);
        Assert.False(overflowClock.Completed);
        AssertFrame(overflowClock.Activate(0.0), 0, false);

        double largeTime = 1e20;
        Assert.Equal(largeTime, largeTime + 0.5);
        FrameClock roundingClock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Infinite);

        Assert.Throws<ArgumentOutOfRangeException>(() => roundingClock.Activate(largeTime));
        Assert.False(roundingClock.IsActive);
        Assert.Equal(0, roundingClock.FrameIndex);
        Assert.False(roundingClock.Completed);
        AssertFrame(roundingClock.Activate(0.0), 0, false);

        FrameClock finiteClock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Finite(2));
        AssertFrame(finiteClock.Activate(0.0), 0, false);
        AssertFrame(finiteClock.Update(0.5), 1, false);
        finiteClock.Deactivate();

        Assert.Throws<ArgumentOutOfRangeException>(() => finiteClock.Activate(largeTime));
        Assert.False(finiteClock.IsActive);
        Assert.Equal(1, finiteClock.FrameIndex);
        Assert.False(finiteClock.Completed);
        AssertFrame(finiteClock.Activate(10.0), 0, false);
    }

    [Fact]
    public void Update_MidFrameUnrepresentableDeadline_ThrowsAndKeepsState()
    {
        double largeTime = 1e20;
        Assert.Equal(largeTime, largeTime + 0.5);
        FrameClock roundingClock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Infinite);

        AssertFrame(roundingClock.Activate(0.0), 0, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => roundingClock.Update(largeTime));
        Assert.True(roundingClock.IsActive);
        Assert.Equal(0, roundingClock.FrameIndex);
        Assert.False(roundingClock.Completed);

        AssertFrame(roundingClock.Update(0.499), 0, false);
        AssertFrame(roundingClock.Update(0.5), 1, false);
        AssertFrame(roundingClock.Update(1.0), 0, false);

        const double hugeDelay = 1e308;
        FrameClock overflowClock = new FrameClock(FrameSchedule.Uniform(2, hugeDelay), FrameRepetition.Infinite);
        AssertFrame(overflowClock.Activate(0.0), 0, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => overflowClock.Update(hugeDelay));
        Assert.True(overflowClock.IsActive);
        Assert.Equal(0, overflowClock.FrameIndex);
        Assert.False(overflowClock.Completed);
        AssertFrame(overflowClock.Update(0.5 * hugeDelay), 0, false);
    }

    [Fact]
    public void Update_InfiniteWrapUnrepresentableDeadline_ThrowsAndKeepsFinalFrameState()
    {
        double largeTime = 1e20;
        Assert.Equal(largeTime, largeTime + 0.5);
        FrameClock roundingClock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Infinite);

        AssertFrame(roundingClock.Activate(0.0), 0, false);
        AssertFrame(roundingClock.Update(0.5), 1, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => roundingClock.Update(largeTime));
        Assert.True(roundingClock.IsActive);
        Assert.Equal(1, roundingClock.FrameIndex);
        Assert.False(roundingClock.Completed);
        AssertFrame(roundingClock.Update(0.999), 1, false);
        AssertFrame(roundingClock.Update(1.0), 0, false);
        AssertFrame(roundingClock.Update(1.5), 1, false);

        FrameClock overflowClock = new FrameClock(new FrameSchedule(1e308, 1e300), FrameRepetition.Infinite);
        AssertFrame(overflowClock.Activate(0.0), 0, false);
        AssertFrame(overflowClock.Update(1e308), 1, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => overflowClock.Update(double.MaxValue));
        Assert.True(overflowClock.IsActive);
        Assert.Equal(1, overflowClock.FrameIndex);
        Assert.False(overflowClock.Completed);
        AssertFrame(overflowClock.Update(1e308), 1, false);
    }

    [Fact]
    public void Update_FinitePassWrapUnrepresentableDeadline_ThrowsWithoutConsumingPassOrState()
    {
        double largeTime = 1e20;
        Assert.Equal(largeTime, largeTime + 0.5);
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(2, 0.5), FrameRepetition.Finite(2));

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Update(largeTime));
        Assert.True(clock.IsActive);
        Assert.Equal(1, clock.FrameIndex);
        Assert.False(clock.Completed);

        AssertFrame(clock.Update(0.999), 1, false);
        AssertFrame(clock.Update(1.0), 0, false);
        AssertFrame(clock.Update(1.5), 1, false);
        AssertFrame(clock.Update(1.999), 1, false);
        AssertFrame(clock.Update(2.0), 1, true);
        AssertFrame(clock.Update(10.0), 1, true);
    }
}
