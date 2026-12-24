using System;

namespace Blasphemous.CustomBackgrounds.Gif;

/// <summary>
/// Explicit upper bounds supplied by the caller for one decode operation.
/// The decoder has no implicit or recommended defaults; policy belongs to the caller.
/// </summary>
public sealed class GifDecodeLimits
{
    /// <summary>Maximum logical canvas width in pixels.</summary>
    public int MaxCanvasWidth { get; }

    /// <summary>Maximum logical canvas height in pixels.</summary>
    public int MaxCanvasHeight { get; }

    /// <summary>Maximum number of image descriptors the operation may encounter.</summary>
    public int MaxFrameCount { get; }

    /// <summary>Maximum size in bytes of the encoded GIF input.</summary>
    public long MaxEncodedInputBytes { get; }

    /// <summary>
    /// Maximum projected managed memory for this single-frame tracer: the RGBA canvas,
    /// the palette-index working image, and the fixed LZW scratch tables.
    /// Caller-owned copies are not part of this decoder-local measurement.
    /// </summary>
    public long MaxDecodedMemoryBytes { get; }

    /// <summary>
    /// Creates a complete set of positive, explicit limits. Zero, negatives and omitted
    /// values are rejected rather than filled in with a default.
    /// </summary>
    public GifDecodeLimits(
        int maxCanvasWidth,
        int maxCanvasHeight,
        int maxFrameCount,
        long maxEncodedInputBytes,
        long maxDecodedMemoryBytes)
    {
        if (maxCanvasWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCanvasWidth), maxCanvasWidth, "The canvas width limit must be positive and explicit.");
        if (maxCanvasHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxCanvasHeight), maxCanvasHeight, "The canvas height limit must be positive and explicit.");
        if (maxFrameCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxFrameCount), maxFrameCount, "The frame count limit must be positive and explicit.");
        if (maxEncodedInputBytes <= 0L)
            throw new ArgumentOutOfRangeException(nameof(maxEncodedInputBytes), maxEncodedInputBytes, "The encoded input limit must be positive and explicit.");
        if (maxDecodedMemoryBytes <= 0L)
            throw new ArgumentOutOfRangeException(nameof(maxDecodedMemoryBytes), maxDecodedMemoryBytes, "The decoded memory limit must be positive and explicit.");

        MaxCanvasWidth = maxCanvasWidth;
        MaxCanvasHeight = maxCanvasHeight;
        MaxFrameCount = maxFrameCount;
        MaxEncodedInputBytes = maxEncodedInputBytes;
        MaxDecodedMemoryBytes = maxDecodedMemoryBytes;
    }
}
