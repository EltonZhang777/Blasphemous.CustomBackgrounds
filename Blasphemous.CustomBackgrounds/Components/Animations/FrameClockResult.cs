namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// The frame selected by a <see cref="FrameClock"/> and whether its finite run has completed.
/// </summary>
internal struct FrameClockResult
{
    /// <summary>
    /// Zero-based index of the frame to display.
    /// </summary>
    public int FrameIndex { get; }

    /// <summary>
    /// Whether a finite animation has shown its final frame for its full delay.
    /// Always false for an infinitely repeating animation.
    /// </summary>
    public bool Completed { get; }

    /// <summary>
    /// Creates a clock result.
    /// </summary>
    /// <param name="frameIndex">Zero-based index of the frame to display.</param>
    /// <param name="completed">Whether the finite animation has completed.</param>
    public FrameClockResult(int frameIndex, bool completed)
    {
        FrameIndex = frameIndex;
        Completed = completed;
    }
}
