using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

public class GifDecoderBudgetTests
{
    // These are test inputs for contract boundaries only, never production defaults.
    private const long FixedLzwScratchBytes = 16384L;

    public static IEnumerable<object[]> NonPositiveLimitCases()
    {
        yield return new object[] { 0, 2, 2, 10L, 10L, "maxCanvasWidth" };
        yield return new object[] { -1, 2, 2, 10L, 10L, "maxCanvasWidth" };
        yield return new object[] { 2, 0, 2, 10L, 10L, "maxCanvasHeight" };
        yield return new object[] { 2, -4, 2, 10L, 10L, "maxCanvasHeight" };
        yield return new object[] { 2, 2, 0, 10L, 10L, "maxFrameCount" };
        yield return new object[] { 2, 2, -3, 10L, 10L, "maxFrameCount" };
        yield return new object[] { 2, 2, 2, 0L, 10L, "maxEncodedInputBytes" };
        yield return new object[] { 2, 2, 2, -10L, 10L, "maxEncodedInputBytes" };
        yield return new object[] { 2, 2, 2, 10L, 0L, "maxDecodedMemoryBytes" };
        yield return new object[] { 2, 2, 2, 10L, -10L, "maxDecodedMemoryBytes" };
    }

    [Theory]
    [MemberData(nameof(NonPositiveLimitCases))]
    public void Limits_RequireEveryExplicitPositiveValueWithoutDefaults(int width, int height, int frames, long encoded, long decoded, string parameterName)
    {
        ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(
            () => new GifDecodeLimits(width, height, frames, encoded, decoded));

        Assert.Equal(parameterName, error.ParamName);
    }

    [Fact]
    public void Limits_PreserveExactlyTheCallerSuppliedExplicitValues()
    {
        var limits = new GifDecodeLimits(7, 11, 3, 123L, 456L);

        Assert.Equal(7, limits.MaxCanvasWidth);
        Assert.Equal(11, limits.MaxCanvasHeight);
        Assert.Equal(3, limits.MaxFrameCount);
        Assert.Equal(123L, limits.MaxEncodedInputBytes);
        Assert.Equal(456L, limits.MaxDecodedMemoryBytes);
    }

    private static void AssertBudget(
        GifDecodeError error,
        GifDecodeLimit limit,
        string expectedName,
        long observed,
        long allowed,
        int? expectedOffset,
        int? expectedFrame = null)
    {
        Assert.Equal(GifDecodeFailureKind.BudgetExceeded, error.Kind);
        Assert.Equal(limit, error.Limit);
        Assert.Equal(expectedName, error.LimitName);
        Assert.Equal(observed, error.ObservedValue);
        Assert.Equal(allowed, error.AllowedValue);
        Assert.Equal(expectedOffset, error.EncodedByteOffset);
        Assert.Equal(expectedFrame, error.FrameIndex);
        Assert.Contains(expectedName, error.Message);
        Assert.Contains(observed.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message);
        Assert.Contains(allowed.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message);
    }

    [Fact]
    public void EncodedInputBytes_IsInclusiveAndCheckedBeforeSignatureOrAllocation()
    {
        byte[] valid = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        var exact = new GifDecodeLimits(1, 1, 1, valid.Length, FixedLzwScratchBytes + 8);
        Assert.True(GifDecoder.Decode(valid, exact).IsSuccess);

        var tooSmall = new GifDecodeLimits(1, 1, 1, valid.Length - 1, FixedLzwScratchBytes + 8);
        GifDecodeError error = AssertFailure(valid, GifDecodeFailureKind.BudgetExceeded, "EncodedInputBytesExceeded", tooSmall);
        AssertBudget(error, GifDecodeLimit.EncodedInputBytes, "MaxEncodedInputBytes", valid.Length, valid.Length - 1, null);

        byte[] invalidSignature = { 1, 2, 3, 4, 5 };
        var oneByte = new GifDecodeLimits(1, 1, 1, 4, 1);
        GifDecodeError beforeSignature = AssertFailure(invalidSignature, GifDecodeFailureKind.BudgetExceeded, "EncodedInputBytesExceeded", oneByte);
        AssertBudget(beforeSignature, GifDecodeLimit.EncodedInputBytes, "MaxEncodedInputBytes", 5, 4, null);
    }

    [Fact]
    public void CanvasWidth_IsInclusiveAndRejectedBeforePaletteAllocationOrImageDecode()
    {
        byte[] gif = Builder(3, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2 }).Build();
        Assert.True(GifDecoder.Decode(gif, new GifDecodeLimits(3, 1, 1, gif.Length, 1024 * 1024)).IsSuccess);

        var tooSmall = new GifDecodeLimits(2, 1, 1, gif.Length, 1024 * 1024);
        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "CanvasWidthExceeded", tooSmall);
        AssertBudget(error, GifDecodeLimit.CanvasWidth, "MaxCanvasWidth", 3, 2, 6);
        Assert.Contains("observed value is 3", error.Message);
        Assert.Contains("at encoded byte offset 6", error.Message);
        Assert.Contains("before acquiring", error.Message);
    }

    [Fact]
    public void CanvasHeight_IsInclusiveAndRejectedBeforePaletteAllocationOrImageDecode()
    {
        byte[] gif = Builder(1, 4).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2, 3 }).Build();
        Assert.True(GifDecoder.Decode(gif, new GifDecodeLimits(1, 4, 1, gif.Length, 1024 * 1024)).IsSuccess);

        var tooSmall = new GifDecodeLimits(1, 3, 1, gif.Length, 1024 * 1024);
        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "CanvasHeightExceeded", tooSmall);
        AssertBudget(error, GifDecodeLimit.CanvasHeight, "MaxCanvasHeight", 4, 3, 8);
        Assert.Contains("observed value is 4", error.Message);
    }

    [Fact]
    public void DecodedMemory_ProjectionEqualsCanvasRgbaPlusIndexImagePlusScratch_AtInclusiveBoundary()
    {
        const int width = 3;
        const int height = 2;
        byte[] gif = Builder(width, height).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2, 3, 0, 1 }).Build();
        long projected = width * height * 4L + width * height + FixedLzwScratchBytes;
        Assert.Equal(16414L, projected);

        var exact = new GifDecodeLimits(width, height, 1, gif.Length, projected);
        GifDecodeResult success = GifDecoder.Decode(gif, exact);
        Assert.True(success.IsSuccess, success.Error?.ToString());

        var oneLess = new GifDecodeLimits(width, height, 1, gif.Length, projected - 1);
        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "DecodedMemoryBytesExceeded", oneLess);
        AssertBudget(error, GifDecodeLimit.DecodedMemoryBytes, "MaxDecodedMemoryBytes", projected, projected - 1, 36, 0);
        Assert.Contains("16414", error.Message);
        Assert.Contains("16413", error.Message);
    }

    [Fact]
    public void DecodedMemory_UsesFullCanvasButOnlySubrectangleIndexStorage()
    {
        // Canvas 4x3 RGBA=48; 2x2 index image=4; scratch=16384; total=16436.
        byte[] gif = Builder(4, 3).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1, 2, 3 }, left: 1, top: 1, frameWidth: 2, frameHeight: 2).Build();
        long projected = 4L * 3L * 4L + 2L * 2L + FixedLzwScratchBytes;
        Assert.Equal(16436L, projected);

        GifDecodeResult exact = GifDecoder.Decode(gif, new GifDecodeLimits(4, 3, 1, gif.Length, projected));
        GifDecodeResult oneLess = GifDecoder.Decode(gif, new GifDecodeLimits(4, 3, 1, gif.Length, projected - 1));

        Assert.True(exact.IsSuccess);
        Assert.Equal(4, exact.CanvasWidth);
        Assert.Equal(3, exact.CanvasHeight);
        AssertBudget(oneLess.Error, GifDecodeLimit.DecodedMemoryBytes, "MaxDecodedMemoryBytes", 16436, 16435, oneLess.Error.EncodedByteOffset!.Value, 0);
        Assert.Null(oneLess.Error.LimitName == "MaxDecodedMemoryBytes" ? null : "wrong limit");
    }

    [Fact]
    public void HugeCanvasAndFrameProjection_StaysWideBeforeAllocationAndReportsBudget()
    {
        // Real header/descriptor bytes declare the largest 16-bit dimensions. Only one tiny
        // compressed sub-block is supplied: the projection must reject before any huge buffer.
        byte[] gif = Builder(ushort.MaxValue, ushort.MaxValue)
            .GlobalPalette(RgbPalette)
            .Raw(
                0x2C, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x00,
                0x02, 0x01, 0x00, 0x00)
            .Build();
        long observed = 65535L * 65535L * 4L + 65535L * 65535L + FixedLzwScratchBytes;
        Assert.Equal(21474197509L, observed);
        Assert.True(observed > int.MaxValue, "The projected total must exceed int.MaxValue while remaining representable as long.");

        var caller = new GifDecodeLimits(65535, 65535, 1, long.MaxValue, 1024L);
        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "DecodedMemoryBytesExceeded", caller);
        AssertBudget(error, GifDecodeLimit.DecodedMemoryBytes, "MaxDecodedMemoryBytes", observed, 1024, error.EncodedByteOffset!.Value, 0);
        Assert.NotNull(error.EncodedByteOffset);
        Assert.True(error.EncodedByteOffset.Value > 0 && error.EncodedByteOffset.Value < gif.Length);
    }

    [Fact]
    public void SingleArrayRepresentabilityLimit_IsNotMisreportedAsABudgetLimit()
    {
        byte[] gif = Builder(ushort.MaxValue, ushort.MaxValue)
            .GlobalPalette(RgbPalette)
            .Raw(
                0x2C, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0xFF, 0x00,
                0x02, 0x01, 0x00, 0x00)
            .Build();
        var hugeExplicitBudget = new GifDecodeLimits(65535, 65535, 1, long.MaxValue, long.MaxValue);

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "DecodedBufferNotRepresentable", hugeExplicitBudget);

        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Null(error.LimitName);
        Assert.Contains("4294836225 bytes", error.Message);
        Assert.Contains("exceed this runtime's single-array limit", error.Message);
        Assert.False(GifDecoder.Decode(new byte[] { 1, 2, 3 }, hugeExplicitBudget).Error.Kind == GifDecodeFailureKind.DecodeOrCompositionFailed);
    }

    [Fact]
    public void FrameCount_AtLimitDecodes_SecondImageWithinBudgetIsFullyComposed()
    {
        byte[] oneFrame = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        byte[] twoFrames = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Frame(new byte[] { 1 }).Build();
        var atOne = new GifDecodeLimits(1, 1, 1, 1024, 1024 * 1024);

        Assert.True(GifDecoder.Decode(oneFrame, atOne).IsSuccess);
        GifDecodeError count = AssertFailure(twoFrames, GifDecodeFailureKind.BudgetExceeded, "FrameCountExceeded", atOne);
        AssertBudget(count, GifDecodeLimit.FrameCount, "MaxFrameCount", 2, 1, 40, 1);

        // With room for two descriptors, both complete logical canvases are returned in order;
        // #49 replaces the old tracer's MultiFrameNotSupported result, never a one-frame partial.
        var atTwo = new GifDecodeLimits(1, 1, 2, 1024, 1024 * 1024);
        GifDecodeResult result = GifDecoder.Decode(twoFrames, atTwo);
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(2, result.Frames.Count);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, result.Frames[0].CopyRgbaPixels());
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, result.Frames[1].CopyRgbaPixels());
        Assert.Equal(GifFrameDelay.Absent, result.Frames[0].Delay);
        Assert.Equal(GifFrameDelay.Absent, result.Frames[1].Delay);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
    }

    [Fact]
    public void BudgetFailures_DoNotReturnRawLoopMetadataOrCanvasAsIfPartiallyDecoded()
    {
        byte[] gif = Builder(3, 1).GlobalPalette(RgbPalette).Loop(5).GraphicControl(99).Frame(new byte[] { 0, 1, 2 }).Build();
        var tooSmall = new GifDecodeLimits(2, 1, 1, gif.Length, long.MaxValue);

        GifDecodeResult result = GifDecoder.Decode(gif, tooSmall);

        Assert.False(result.IsSuccess);
        Assert.Equal(GifDecodeLimit.CanvasWidth, result.Error.Limit);
        Assert.Equal(0, result.CanvasWidth);
        Assert.Equal(0, result.CanvasHeight);
        Assert.Empty(result.Frames);
        Assert.False(result.Repetition.IsPresent);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
    }
}
