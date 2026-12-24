using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Repetition rule for a frame clock: endless looping, a fixed number of complete passes,
/// or the explicit interim GIF preview rule whose authored finite/absent completion rules
/// are not yet implemented (#50).
/// </summary>
internal sealed class FrameRepetition
{
    private FrameRepetition(bool isInfinite, int passCount, bool completionRulesPending = false)
    {
        IsInfinite = isInfinite;
        PassCount = passCount;
        CompletionRulesPending = completionRulesPending;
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
    /// Interim GIF playback rule for an absent or finite nonzero authored loop count.
    /// The authored value remains raw on the decoder result; #50 owns completion/restart.
    /// Until then the shared clock previews the authored frames in an endless wrap without
    /// ever reporting <see cref="FrameClock.Completed"/> or claiming a finite pass budget.
    /// This is intentionally distinct from an authoritative loop-count-zero
    /// <see cref="Infinite"/> rule and is an internal replaceable policy seam, not a
    /// delivered #50 completion semantic.
    /// </summary>
    public static FrameRepetition PendingCompletionRules { get; } = new FrameRepetition(false, 0, true);

    /// <summary>
    /// Whether the animation repeats without end.
    /// </summary>
    public bool IsInfinite { get; }

    /// <summary>
    /// Whether this is the interim GIF preview rule awaiting #50 authored completion rules.
    /// Such a rule wraps indefinitely for presentation but is not authoritative infinity.
    /// </summary>
    public bool CompletionRulesPending { get; }

    /// <summary>
    /// Number of complete passes for a finite rule; zero for infinite or pending rules.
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
