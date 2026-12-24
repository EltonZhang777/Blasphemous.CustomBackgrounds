using System;
using System.Collections.ObjectModel;

namespace Blasphemous.CustomBackgrounds.Gif;

/// <summary>Broad, stable categories for a failed GIF decode.</summary>
public enum GifDecodeFailureKind
{
    /// <summary>The bytes do not have a complete supported GIF signature.</summary>
    InvalidOrUnsupportedSignature,
    /// <summary>The signature or container framing is invalid, truncated, or structurally inconsistent, including excess image-data bytes or sub-blocks, or nonzero padding bits after the end-of-information code.</summary>
    MalformedStructureOrImage,
    /// <summary>Container framing was accepted, but expanding the LZW codes or composing the decoded pixels failed, for example an invalid code, truncated code stream or incorrect pixel count.</summary>
    DecodeOrCompositionFailed,
    /// <summary>An explicit caller limit would be exceeded; no over-limit buffer is acquired.</summary>
    BudgetExceeded,
    /// <summary>The stream is well formed but uses a feature intentionally not implemented by this strict decoder, such as the Plain Text Extension.</summary>
    UnsupportedFeature
}

/// <summary>The explicit budget named by a <see cref="GifDecodeFailureKind.BudgetExceeded"/> failure.</summary>
public enum GifDecodeLimit
{
    /// <summary>No limit is associated with this failure.</summary>
    None,
    /// <summary><see cref="GifDecodeLimits.MaxCanvasWidth"/>.</summary>
    CanvasWidth,
    /// <summary><see cref="GifDecodeLimits.MaxCanvasHeight"/>.</summary>
    CanvasHeight,
    /// <summary><see cref="GifDecodeLimits.MaxFrameCount"/>.</summary>
    FrameCount,
    /// <summary><see cref="GifDecodeLimits.MaxEncodedInputBytes"/>.</summary>
    EncodedInputBytes,
    /// <summary><see cref="GifDecodeLimits.MaxDecodedMemoryBytes"/>.</summary>
    DecodedMemoryBytes
}

/// <summary>
/// A deterministic, author-facing diagnostic. <see cref="Cause"/> is a stable code;
/// offsets are zero-based byte offsets into the encoded input and frames are zero-based.
/// </summary>
public sealed class GifDecodeError
{
    /// <summary>The broad failure category.</summary>
    public GifDecodeFailureKind Kind { get; }

    /// <summary>A specific, stable machine-readable cause code.</summary>
    public string Cause { get; }

    /// <summary>A concrete explanation including the offending value or location where available.</summary>
    public string Message { get; }

    /// <summary>Zero-based encoded byte offset, when the failure is tied to an input position.</summary>
    public int? EncodedByteOffset { get; }

    /// <summary>Zero-based image index being processed, when applicable.</summary>
    public int? FrameIndex { get; }

    /// <summary>The named budget that failed, or <see cref="GifDecodeLimit.None"/>.</summary>
    public GifDecodeLimit Limit { get; }

    /// <summary>The caller-facing limit name, or null when this is not a budget failure.</summary>
    public string LimitName => Limit == GifDecodeLimit.None ? null : "Max" + Limit;

    /// <summary>The concrete observed amount for a budget failure, otherwise null.</summary>
    public long? ObservedValue { get; }

    /// <summary>The inclusive allowed amount for a budget failure, otherwise null.</summary>
    public long? AllowedValue { get; }

    internal GifDecodeError(
        GifDecodeFailureKind kind,
        string cause,
        string message,
        int? encodedByteOffset,
        int? frameIndex,
        GifDecodeLimit limit,
        long? observedValue,
        long? allowedValue)
    {
        Kind = kind;
        Cause = cause;
        Message = message;
        EncodedByteOffset = encodedByteOffset;
        FrameIndex = frameIndex;
        Limit = limit;
        ObservedValue = observedValue;
        AllowedValue = allowedValue;
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return Kind + " [" + Cause + "]: " + Message;
    }
}

/// <summary>
/// Raw Graphic Control Extension delay. Presence is kept separate from the raw
/// centisecond value, including an explicit zero. The decoder does not normalize it.
/// </summary>
public struct GifFrameDelay : IEquatable<GifFrameDelay>
{
    private readonly ushort centiseconds;

    /// <summary>Whether a Graphic Control Extension supplied a delay field for this frame.</summary>
    public bool IsPresent { get; }

    /// <summary>The raw unsigned 16-bit centisecond value; zero when absent.</summary>
    public int Centiseconds => centiseconds;

    /// <summary>The absence of a Graphic Control Extension delay field.</summary>
    public static GifFrameDelay Absent => default(GifFrameDelay);

    /// <summary>Creates an explicitly present raw delay without changing its units.</summary>
    public GifFrameDelay(int centiseconds)
    {
        if (centiseconds < 0 || centiseconds > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(centiseconds), centiseconds, "A raw GIF delay must fit in an unsigned 16-bit centisecond field.");
        this.centiseconds = (ushort)centiseconds;
        IsPresent = true;
    }

    /// <summary>Compares presence and raw value.</summary>
    public bool Equals(GifFrameDelay other)
    {
        return IsPresent == other.IsPresent && centiseconds == other.centiseconds;
    }

    /// <inheritdoc />
    public override bool Equals(object obj)
    {
        return obj is GifFrameDelay && Equals((GifFrameDelay)obj);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return (centiseconds << 1) | (IsPresent ? 1 : 0);
    }

    /// <summary>Compares presence and raw value.</summary>
    public static bool operator ==(GifFrameDelay left, GifFrameDelay right) => left.Equals(right);

    /// <summary>Compares presence and raw value.</summary>
    public static bool operator !=(GifFrameDelay left, GifFrameDelay right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString()
    {
        return IsPresent ? Centiseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " cs (raw)" : "absent (raw)";
    }
}

/// <summary>
/// Raw loop repetition from a recognized NETSCAPE2.0 or ANIMEXTS1.0 application
/// extension. Absence is distinct from an explicitly present zero. Playback semantics
/// (infinite for zero, one pass for absence, N+1 passes for finite N) are not applied here.
/// </summary>
public struct GifLoopCount : IEquatable<GifLoopCount>
{
    private readonly ushort count;

    /// <summary>Whether a recognized loop application extension was present.</summary>
    public bool IsPresent { get; }

    /// <summary>The raw unsigned 16-bit repetition count; zero when absent.</summary>
    public int Count => count;

    /// <summary>The absence of a loop extension.</summary>
    public static GifLoopCount Absent => default(GifLoopCount);

    /// <summary>Creates an explicitly present raw repetition count, including zero.</summary>
    public GifLoopCount(int count)
    {
        if (count < 0 || count > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(count), count, "A raw GIF repetition count must fit in an unsigned 16-bit field.");
        this.count = (ushort)count;
        IsPresent = true;
    }

    /// <summary>Compares presence and raw count.</summary>
    public bool Equals(GifLoopCount other)
    {
        return IsPresent == other.IsPresent && count == other.count;
    }

    /// <inheritdoc />
    public override bool Equals(object obj)
    {
        return obj is GifLoopCount && Equals((GifLoopCount)obj);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return (count << 1) | (IsPresent ? 1 : 0);
    }

    /// <summary>Compares presence and raw count.</summary>
    public static bool operator ==(GifLoopCount left, GifLoopCount right) => left.Equals(right);

    /// <summary>Compares presence and raw count.</summary>
    public static bool operator !=(GifLoopCount left, GifLoopCount right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString()
    {
        return IsPresent ? Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (raw)" : "absent (raw)";
    }
}

/// <summary>
/// One fully composed, logical-canvas RGBA32 frame in display order. Pixels are row-major
/// from the top row to the bottom row; each pixel is R, G, B, A in that byte order.
/// Opaque palette pixels have alpha 255. Transparent pixels use transparent black (0,0,0,0):
/// this includes the initially transparent canvas, skipped GCE-transparent raw indices that
/// have no prior opaque pixel, and disposal-2 rectangles cleared between displayed frames.
/// </summary>
public sealed class GifFrame
{
    private readonly byte[] rgbaPixels;

    /// <summary>Zero-based display-order index.</summary>
    public int Index { get; }

    /// <summary>The width of this logical-canvas frame.</summary>
    public int CanvasWidth { get; }

    /// <summary>The height of this logical-canvas frame.</summary>
    public int CanvasHeight { get; }

    /// <summary>Raw authored delay, with absence distinct from an explicit zero.</summary>
    public GifFrameDelay Delay { get; }

    internal GifFrame(int index, int canvasWidth, int canvasHeight, byte[] rgbaPixels, GifFrameDelay delay)
    {
        Index = index;
        CanvasWidth = canvasWidth;
        CanvasHeight = canvasHeight;
        this.rgbaPixels = rgbaPixels;
        Delay = delay;
    }

    /// <summary>
    /// Returns a caller-owned copy of the complete RGBA32 canvas bytes. Mutating the copy
    /// cannot alter the decoded result or any other caller's copy.
    /// </summary>
    public byte[] CopyRgbaPixels()
    {
        byte[] copy = new byte[rgbaPixels.Length];
        Buffer.BlockCopy(rgbaPixels, 0, copy, 0, rgbaPixels.Length);
        return copy;
    }
}

/// <summary>
/// The complete outcome of one decode: either a canvas, display-order composed frames
/// and raw loop metadata, or one structured error. There is no partially successful result.
/// </summary>
public sealed class GifDecodeResult
{
    private static readonly ReadOnlyCollection<GifFrame> NoFrames =
        new ReadOnlyCollection<GifFrame>(new GifFrame[0]);

    /// <summary>Whether a complete, budget-respecting frame set was produced.</summary>
    public bool IsSuccess => Error == null;

    /// <summary>The single structured failure, or null on success.</summary>
    public GifDecodeError Error { get; }

    /// <summary>Logical canvas width in pixels; zero on failure.</summary>
    public int CanvasWidth { get; }

    /// <summary>Logical canvas height in pixels; zero on failure.</summary>
    public int CanvasHeight { get; }

    /// <summary>Fully composed frames in display order; empty on failure.</summary>
    public ReadOnlyCollection<GifFrame> Frames { get; }

    /// <summary>Raw loop repetition metadata, independent of playback policy.</summary>
    public GifLoopCount Repetition { get; }

    private GifDecodeResult(
        GifDecodeError error,
        int canvasWidth,
        int canvasHeight,
        ReadOnlyCollection<GifFrame> frames,
        GifLoopCount repetition)
    {
        Error = error;
        CanvasWidth = canvasWidth;
        CanvasHeight = canvasHeight;
        Frames = frames;
        Repetition = repetition;
    }

    internal static GifDecodeResult Success(int canvasWidth, int canvasHeight, GifFrame[] frames, GifLoopCount repetition)
    {
        return new GifDecodeResult(null, canvasWidth, canvasHeight, new ReadOnlyCollection<GifFrame>(frames), repetition);
    }

    internal static GifDecodeResult Failure(GifDecodeError error)
    {
        return new GifDecodeResult(error, 0, 0, NoFrames, GifLoopCount.Absent);
    }
}
