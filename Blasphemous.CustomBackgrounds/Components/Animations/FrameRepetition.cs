using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Repetition rule for a frame clock: either endless looping or a fixed number of complete passes.
/// </summary>
internal sealed class FrameRepetition
{
    private FrameRepetition(bool isInfinite, int passCount)
    {
        IsInfinite = isInfinite;
        PassCount = passCount;
    }

    /// <summary>
    /// Repeats the frame schedule without end. Fixed-grid spritesheets use this rule.
    /// </summary>
    public static FrameRepetition Infinite { get; } = new FrameRepetition(true, 0);

    /// <summary>
    /// Plays the frame schedule exactly once.
    /// </summary>
    public static FrameRepetition Once { get; } = new FrameRepetition(false, 1);

    /// <summary>
    /// Whether the animation repeats without end.
    /// </summary>
    public bool IsInfinite { get; }

    /// <summary>
    /// Number of complete passes for a finite rule; zero when <see cref="IsInfinite"/> is true.
    /// </summary>
    public int PassCount { get; }

    /// <summary>
    /// Creates a rule that plays a fixed number of complete passes before completing.
    /// </summary>
    /// <param name="passes">Total number of complete passes, including the initial pass.</param>
    public static FrameRepetition Finite(int passes)
    {
        if (passes < 1)
            throw new ArgumentOutOfRangeException(nameof(passes), passes, "A finite repetition requires at least one complete pass.");

        return new FrameRepetition(false, passes);
    }
}
