using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// An ordered, immutable sequence of per-frame display delays in seconds.
/// Fixed-grid spritesheets use a uniform schedule; variable-delay animations supply one delay per frame.
/// </summary>
internal sealed class FrameSchedule
{
    private readonly double[] _frameDelaysSeconds;

    /// <summary>
    /// Creates a schedule from the display delay of each frame, in display order.
    /// </summary>
    /// <param name="frameDelaysSeconds">Positive finite delay in seconds for each frame, in display order.</param>
    public FrameSchedule(params double[] frameDelaysSeconds)
    {
        if (frameDelaysSeconds == null)
            throw new ArgumentNullException(nameof(frameDelaysSeconds));
        if (frameDelaysSeconds.Length == 0)
            throw new ArgumentException("A frame schedule must contain at least one frame delay.", nameof(frameDelaysSeconds));

        for (int i = 0; i < frameDelaysSeconds.Length; i++)
            ValidateDelay(frameDelaysSeconds[i], nameof(frameDelaysSeconds));

        _frameDelaysSeconds = (double[])frameDelaysSeconds.Clone();
    }

    /// <summary>
    /// Number of frames in the schedule.
    /// </summary>
    public int FrameCount => _frameDelaysSeconds.Length;

    /// <summary>
    /// Creates a schedule in which every frame is displayed for the same interval.
    /// </summary>
    /// <param name="frameCount">Number of frames in the animation.</param>
    /// <param name="secondsPerFrame">Positive finite display interval, in seconds, for each frame.</param>
    public static FrameSchedule Uniform(int frameCount, double secondsPerFrame)
    {
        if (frameCount < 1)
            throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "A uniform frame schedule requires at least one frame.");
        ValidateDelay(secondsPerFrame, nameof(secondsPerFrame));

        double[] delays = new double[frameCount];
        for (int i = 0; i < delays.Length; i++)
            delays[i] = secondsPerFrame;

        return new FrameSchedule(delays);
    }

    /// <summary>
    /// Gets the display delay of a frame, in seconds.
    /// </summary>
    /// <param name="frameIndex">Zero-based frame index.</param>
    public double GetDelaySeconds(int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= _frameDelaysSeconds.Length)
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "Frame index is outside the schedule.");

        return _frameDelaysSeconds[frameIndex];
    }

    private static void ValidateDelay(double delaySeconds, string paramName)
    {
        if (double.IsNaN(delaySeconds) || double.IsInfinity(delaySeconds) || delaySeconds <= 0)
            throw new ArgumentOutOfRangeException(paramName, delaySeconds, "Frame delays must be positive and finite seconds.");
    }
}
