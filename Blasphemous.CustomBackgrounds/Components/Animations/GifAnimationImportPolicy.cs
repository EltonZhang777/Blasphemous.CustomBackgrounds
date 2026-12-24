using Blasphemous.CustomBackgrounds.Gif;
using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Pure GIF-to-animation presentation policy for the #48 single-frame tracer. Raw delay and
/// repetition stay intact in the decoder result; this class is the one place that translates
/// them into the existing shared animation surface. Multi-frame composition, general timing
/// and authored repetition playback are deliberately left for #49/#50 to replace here.
/// </summary>
internal static class GifAnimationImportPolicy
{
    // ADR 0003 timing policy, applied here only to the one steady hold interval of the tracer.
    internal const double CompatibilityDelaySeconds = 0.1d;

    /// <summary>
    /// Converts raw authored centiseconds to the existing animation clock's positive seconds.
    /// Absent, explicit zero and one centisecond use the compatibility delay; every value of
    /// at least two centiseconds is exact hundredths of a second. This is not a raw metadata rewrite.
    /// </summary>
    internal static double GetSingleFrameHoldSeconds(GifFrameDelay rawDelay)
    {
        if (!rawDelay.IsPresent || rawDelay.Centiseconds <= 1)
            return CompatibilityDelaySeconds;
        return rawDelay.Centiseconds / 100d;
    }

    /// <summary>
    /// The #48 tracer presents its one composed canvas as an endless steady hold. Authored
    /// finite/absent loop counts remain separately available on the decoder result for #49/#50.
    /// </summary>
    internal static FrameRepetition GetSingleFrameRepetition(GifLoopCount rawRepetition)
    {
        return FrameRepetition.Infinite;
    }

    internal static FrameSchedule CreateSingleFrameSchedule(GifFrame frame)
    {
        if (frame == null)
            throw new ArgumentNullException(nameof(frame));
        return FrameSchedule.Uniform(1, GetSingleFrameHoldSeconds(frame.Delay));
    }

    /// <summary>
    /// Completes the decoded plan using the actual logical canvas. The canvas dimensions become
    /// the animated sprite size/fitting basis; the plan carries one full-canvas frame, not a grid.
    /// </summary>
    internal static AnimationImportPlan CreateSingleFramePlan(AnimationImportPlan gifPlan, GifDecodeResult decoded)
    {
        if (gifPlan == null)
            throw new ArgumentNullException(nameof(gifPlan));
        if (decoded == null)
            throw new ArgumentNullException(nameof(decoded));
        if (!decoded.IsSuccess)
            throw new ArgumentException("A failed decode cannot produce an animation import plan.", nameof(decoded));
        if (!gifPlan.IsGif)
            throw new ArgumentException("The import plan did not select the GIF path.", nameof(gifPlan));
        if (decoded.Frames.Count != 1)
            throw new InvalidOperationException("The #48 tracer requires exactly one composed GIF frame.");

        double holdSeconds = GetSingleFrameHoldSeconds(decoded.Frames[0].Delay);
        return new AnimationImportPlan(
            gifPlan.ContentKind,
            decoded.CanvasWidth,
            decoded.CanvasHeight,
            decoded.CanvasWidth,
            decoded.CanvasHeight,
            null,
            null,
            1,
            (float)holdSeconds,
            new AnimationCell[0]);
    }
}
