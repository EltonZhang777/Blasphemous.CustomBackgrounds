using Blasphemous.CustomBackgrounds.Components.Animations;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class FrameClockFiniteTests
{
    private static void AssertFrame(FrameClockResult result, int expectedFrameIndex, bool expectedCompleted)
    {
        Assert.Equal(expectedFrameIndex, result.FrameIndex);
        Assert.Equal(expectedCompleted, result.Completed);
    }

    [Fact]
    public void FiniteOnce_PlaysSinglePass_DwellsFinalFrameForFullDelay_ThenCompletesAndHoldsIt()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 0.5), FrameRepetition.Once);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.499), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);
        AssertFrame(clock.Update(0.999), 1, false);
        AssertFrame(clock.Update(1.0), 2, false);
        AssertFrame(clock.Update(1.499), 2, false);
        Assert.False(clock.Completed);
        Assert.Equal(2, clock.FrameIndex);

        AssertFrame(clock.Update(1.5), 2, true);
        Assert.True(clock.Completed);
        AssertFrame(clock.Update(1.5), 2, true);
        AssertFrame(clock.Update(2.0), 2, true);
        AssertFrame(clock.Update(100.0), 2, true);
        Assert.Equal(2, clock.FrameIndex);

        Assert.True(clock.IsActive);
    }

    [Fact]
    public void FiniteThreePasses_PlaysEachFrameInOrderForItsFullDelay_ThenHoldsFinalFrameCompleted()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(2, 0.25), FrameRepetition.Finite(3));

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.25), 1, false);
        AssertFrame(clock.Update(0.5), 0, false);
        AssertFrame(clock.Update(0.75), 1, false);
        AssertFrame(clock.Update(1.0), 0, false);
        AssertFrame(clock.Update(1.25), 1, false);
        AssertFrame(clock.Update(1.499), 1, false);
        Assert.False(clock.Completed);

        AssertFrame(clock.Update(1.5), 1, true);
        Assert.True(clock.Completed);
        AssertFrame(clock.Update(2.0), 1, true);
        AssertFrame(clock.Update(100.0), 1, true);
        Assert.Equal(1, clock.FrameIndex);
    }

    [Fact]
    public void OneFrameFinite_DwellsItsDelay_ThenCompletesAndHoldsFrameZero()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(1, 0.25), FrameRepetition.Once);

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.249), 0, false);
        Assert.False(clock.Completed);

        AssertFrame(clock.Update(0.25), 0, true);
        Assert.True(clock.Completed);
        AssertFrame(clock.Update(0.25), 0, true);
        AssertFrame(clock.Update(0.5), 0, true);
        AssertFrame(clock.Update(100.0), 0, true);
    }

    [Fact]
    public void OneFrameFiniteMultiplePasses_CompletesOnlyAfterFinalPassDwells()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(1, 0.25), FrameRepetition.Finite(3));

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.25), 0, false);
        AssertFrame(clock.Update(0.5), 0, false);
        Assert.False(clock.Completed);
        AssertFrame(clock.Update(0.75), 0, true);
        Assert.True(clock.Completed);
        AssertFrame(clock.Update(10.0), 0, true);
    }

    [Fact]
    public void FiniteAnimation_ReactivationAfterCompletion_StartsFreshRunAtFrameZero()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 0.5), FrameRepetition.Finite(2));

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);
        AssertFrame(clock.Update(1.0), 2, false);
        AssertFrame(clock.Update(1.5), 0, false);
        AssertFrame(clock.Update(2.0), 1, false);
        AssertFrame(clock.Update(2.5), 2, false);
        AssertFrame(clock.Update(2.999), 2, false);
        AssertFrame(clock.Update(3.0), 2, true);
        AssertFrame(clock.Update(4.0), 2, true);
        AssertFrame(clock.Update(5.0), 2, true);

        clock.Deactivate();
        AssertFrame(clock.Update(6.0), 2, true);
        Assert.True(clock.Completed);

        AssertFrame(clock.Activate(10.0), 0, false);
        Assert.False(clock.Completed);
        AssertFrame(clock.Update(10.499), 0, false);
        AssertFrame(clock.Update(10.5), 1, false);
        AssertFrame(clock.Update(11.0), 2, false);
        AssertFrame(clock.Update(11.5), 0, false);
        AssertFrame(clock.Update(12.0), 1, false);
        AssertFrame(clock.Update(12.5), 2, false);
        AssertFrame(clock.Update(12.999), 2, false);
        AssertFrame(clock.Update(13.0), 2, true);

        clock.Deactivate();
        AssertFrame(clock.Activate(20.0), 0, false);
        AssertFrame(clock.Update(20.5), 1, false);
        AssertFrame(clock.Update(21.0), 2, false);
        AssertFrame(clock.Update(21.5), 0, false);
        AssertFrame(clock.Update(22.0), 1, false);
        AssertFrame(clock.Update(22.5), 2, false);
        AssertFrame(clock.Update(23.0), 2, true);
        AssertFrame(clock.Update(30.0), 2, true);
    }

    [Fact]
    public void FiniteAnimation_ReactivationMidPass_RestartsAtFrameZeroWithFreshBudget()
    {
        FrameClock clock = new FrameClock(FrameSchedule.Uniform(3, 0.5), FrameRepetition.Finite(2));

        AssertFrame(clock.Activate(0.0), 0, false);
        AssertFrame(clock.Update(0.5), 1, false);
        AssertFrame(clock.Update(1.0), 2, false);
        AssertFrame(clock.Update(1.5), 0, false);
        clock.Deactivate();

        AssertFrame(clock.Update(2.0), 0, false);
        AssertFrame(clock.Update(10.0), 0, false);
        Assert.False(clock.Completed);

        AssertFrame(clock.Activate(10.0), 0, false);
        Assert.False(clock.Completed);
        AssertFrame(clock.Update(10.5), 1, false);
        AssertFrame(clock.Update(11.0), 2, false);
        AssertFrame(clock.Update(11.5), 0, false);
        AssertFrame(clock.Update(12.0), 1, false);
        AssertFrame(clock.Update(12.5), 2, false);
        AssertFrame(clock.Update(12.999), 2, false);
        AssertFrame(clock.Update(13.0), 2, true);
        AssertFrame(clock.Update(20.0), 2, true);
    }
}
