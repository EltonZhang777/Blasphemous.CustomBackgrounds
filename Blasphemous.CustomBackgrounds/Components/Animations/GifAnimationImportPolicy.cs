using Blasphemous.CustomBackgrounds.Gif;
using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Pure GIF-to-animation presentation policy (#49). Raw delay and repetition remain intact
/// on the decoder result. This class is the one place that maps every composed frame's
/// intrinsic delay into the shared variable-delay schedule and classifies loop count zero.
/// </summary>
internal static class GifAnimationImportPolicy
{
    // ADR 0003 timing policy: absent, explicit zero and one centisecond use 100 ms.
    internal const double CompatibilityDelaySeconds = 0.1d;

    /// <summary>
    /// Converts one authored raw delay to a positive finite display interval in seconds.
    /// Absent, explicit zero and one centisecond use the compatibility delay; every value
    /// of at least two centiseconds is exactly encoded centiseconds / 100 seconds.
    /// This never rewrites the raw decoder metadata.
    /// </summary>
    internal static double GetFrameDelaySeconds(GifFrameDelay rawDelay)
    {
        if (!rawDelay.IsPresent || rawDelay.Centiseconds <= 1)
            return CompatibilityDelaySeconds;
        return rawDelay.Centiseconds / 100d;
    }

    /// <summary>#48-compatible name for the same per-frame normalization rule.</summary>
    internal static double GetSingleFrameHoldSeconds(GifFrameDelay rawDelay)
    {
        return GetFrameDelaySeconds(rawDelay);
    }

    /// <summary>
    /// Maps only an explicit authored loop count of zero to authoritative endless playback.
    /// Absent and finite nonzero counts retain their raw metadata for #50 and temporarily
    /// use a distinct non-completing preview rule. That interim rule never reports completion
    /// and is not a claim to implement #50 authored pass/restart semantics.
    /// </summary>
    internal static FrameRepetition GetGifRepetition(GifLoopCount rawRepetition)
    {
        if (rawRepetition.IsPresent && rawRepetition.Count == 0)
            return FrameRepetition.Infinite;
        return FrameRepetition.PendingCompletionRules;
    }

    /// <summary>
    /// Legacy #48 steady-hold helper retained for its existing policy tests only.
    /// The production GIF path uses <see cref="GetGifRepetition"/> for every authored frame count.
    /// </summary>
    internal static FrameRepetition GetSingleFrameRepetition(GifLoopCount rawRepetition)
    {
        return FrameRepetition.Infinite;
    }

    /// <summary>
    /// Builds the ordered variable-delay schedule from all authored frames. The schedule is
    /// a fresh immutable snapshot; decoder frames keep their original raw metadata.
    /// </summary>
    internal static FrameSchedule CreateGifSchedule(GifDecodeResult decoded)
    {
        if (decoded == null)
            throw new ArgumentNullException(nameof(decoded));
        if (!decoded.IsSuccess)
            throw new ArgumentException("A failed decode cannot produce an animation schedule.", nameof(decoded));
        if (decoded.Frames.Count == 0)
            throw new InvalidOperationException("A successful GIF decode must contain at least one composed frame.");

        double[] delays = new double[decoded.Frames.Count];
        for (int index = 0; index < delays.Length; index++)
        {
            GifFrame frame = decoded.Frames[index];
            if (frame == null)
                throw new InvalidOperationException("GIF frame " + index + " is missing.");
            delays[index] = GetFrameDelaySeconds(frame.Delay);
        }
        return new FrameSchedule(delays);
    }

    /// <summary>#48-compatible helper for a one-frame schedule.</summary>
    internal static FrameSchedule CreateSingleFrameSchedule(GifFrame frame)
    {
        if (frame == null)
            throw new ArgumentNullException(nameof(frame));
        return FrameSchedule.Uniform(1, GetSingleFrameHoldSeconds(frame.Delay));
    }

    /// <summary>
    /// Completes a GIF import plan from every composed frame and the logical canvas size.
    /// A uniform positive finite float interval is exposed only when all normalized frame
    /// delays are equal; a genuinely variable-delay plan has no scalar SecondsPerFrame.
    /// No cells are invented: each frame is a full-canvas animated sprite, not a grid cell.
    /// </summary>
    internal static AnimationImportPlan CreateGifPlan(AnimationImportPlan gifPlan, GifDecodeResult decoded)
    {
        if (gifPlan == null)
            throw new ArgumentNullException(nameof(gifPlan));
        if (decoded == null)
            throw new ArgumentNullException(nameof(decoded));
        if (!decoded.IsSuccess)
            throw new ArgumentException("A failed decode cannot produce an animation import plan.", nameof(decoded));
        if (!gifPlan.IsGif)
            throw new ArgumentException("The import plan did not select the GIF path.", nameof(gifPlan));
        if (decoded.Frames.Count == 0)
            throw new InvalidOperationException("A successful GIF decode must contain at least one composed frame.");

        double firstDelay = GetFrameDelaySeconds(decoded.Frames[0].Delay);
        bool uniform = true;
        for (int index = 1; index < decoded.Frames.Count; index++)
        {
            GifFrame frame = decoded.Frames[index];
            if (frame == null)
                throw new InvalidOperationException("GIF frame " + index + " is missing.");
            if (GetFrameDelaySeconds(frame.Delay) != firstDelay)
                uniform = false;
        }

        float? scalarInterval = null;
        float candidate = (float)firstDelay;
        if (uniform && candidate > 0f && !float.IsNaN(candidate) && !float.IsInfinity(candidate))
            scalarInterval = candidate;

        return new AnimationImportPlan(
            gifPlan.ContentKind,
            decoded.CanvasWidth,
            decoded.CanvasHeight,
            decoded.CanvasWidth,
            decoded.CanvasHeight,
            null,
            null,
            decoded.Frames.Count,
            scalarInterval,
            new AnimationCell[0]);
    }

    /// <summary>#48-compatible single-frame plan helper; production uses <see cref="CreateGifPlan"/>.</summary>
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
            throw new InvalidOperationException("The legacy single-frame plan helper requires exactly one composed GIF frame.");
        return CreateGifPlan(gifPlan, decoded);
    }
}
