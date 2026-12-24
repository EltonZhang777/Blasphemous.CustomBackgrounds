using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>
/// All-frames readiness gate for one Animated preparation. Each successfully created and validated frame
/// is accepted once. The presentation is ready only when every frame in the plan has been accepted; partial
/// sets never become ready and callers must still discard them on failure or cancellation.
/// </summary>
public sealed class StartupLogoAnimationPreparation
{
    private readonly bool[] _acceptedFrames;

    /// <summary>Creates an incomplete preparation gate for a validated plan.</summary>
    public StartupLogoAnimationPreparation(StartupLogoAnimationPlan plan)
    {
        Plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _acceptedFrames = new bool[plan.FrameCount];
    }

    /// <summary>The geometry and timing contract this preparation must satisfy.</summary>
    public StartupLogoAnimationPlan Plan { get; }

    /// <summary>Number of distinct frames accepted so far.</summary>
    public int PreparedFrameCount { get; private set; }

    /// <summary>True only after every planned frame has been accepted.</summary>
    public bool IsReady => PreparedFrameCount == Plan.FrameCount;

    /// <summary>
    /// Records one fully validated frame. Invalid indices, duplicates and late extra frames are refused
    /// without changing readiness.
    /// </summary>
    public bool TryAcceptFrame(int frameIndex, out string reason)
    {
        if (frameIndex < 0 || frameIndex >= Plan.FrameCount)
        {
            reason = $"frame index {frameIndex} is outside the planned range 0..{Plan.FrameCount - 1}";
            return false;
        }

        if (_acceptedFrames[frameIndex])
        {
            reason = $"frame {frameIndex} was already prepared; partial or duplicate frame sets cannot change readiness";
            return false;
        }

        _acceptedFrames[frameIndex] = true;
        PreparedFrameCount++;
        reason = null;
        return true;
    }
}
