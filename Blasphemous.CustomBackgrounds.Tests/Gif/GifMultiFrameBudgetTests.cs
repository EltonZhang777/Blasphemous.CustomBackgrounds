using Blasphemous.CustomBackgrounds.Gif;
using System.Collections.Generic;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Explicit caller ceilings at the pure decoder boundary. These are byte-exact accounting
/// checks of cumulative retained composed frames plus live working buffers, not product
/// default recommendations or a complete peak-memory/caller pre-size certification (#51/#52).
/// </summary>
public class GifMultiFrameBudgetTests
{
    // canvas 2x1 = 8-byte RGBA; full-frame indices = 2 bytes; LZW scratch = 16384 bytes.
    private const long CompatibilityScratch = 16384;

    private static byte[] ThreeFullFramesWithDisposalZeroOneTwo()
    {
        return Builder(2, 1).GlobalPalette(RgbPalette).Loop(0)
            .GraphicControl(3, disposal: 0).Frame(new byte[] { 0, 1 })
            .GraphicControl(7, disposal: 1).Frame(new byte[] { 1, 2 })
            .GraphicControl(100, disposal: 2).Frame(new byte[] { 2, 3 })
            .Build();
    }

    private static byte[] ConsecutiveRestoreFrames()
    {
        return Builder(2, 1).GlobalPalette(RgbPalette).Loop(0)
            .GraphicControl(3, disposal: 0).Frame(new byte[] { 0, 0 })
            .GraphicControl(4, disposal: 3).Frame(new byte[] { 1, 2 })
            // Consecutive disposal 3 keeps the same pre-disposal baseline (red red),
            // not the displayed GB frame from which this subrectangle is painted.
            .GraphicControl(5, disposal: 3).Frame(new byte[] { 3 }, left: 0, top: 0, frameWidth: 1, frameHeight: 1)
            .GraphicControl(6, disposal: 0).Frame(new byte[] { 1 }, left: 1, top: 0, frameWidth: 1, frameHeight: 1)
            .Build();
    }

    [Fact]
    public void CumulativeRetainedFullCanvases_ExactBudgetForThreeFramesSucceedsWithCompleteRgbaAndRawMetadata()
    {
        byte[] gif = ThreeFullFramesWithDisposalZeroOneTwo();
        const long peakAtFrameTwo = 2 * 8 + 8 + 2 + CompatibilityScratch;
        var exact = new GifDecodeLimits(2, 1, 3, gif.Length, peakAtFrameTwo);

        GifDecodeResult result = GifDecoder.Decode(gif, exact);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(2, result.CanvasWidth);
        Assert.Equal(1, result.CanvasHeight);
        Assert.Equal(3, result.Frames.Count);
        Assert.Equal(new GifLoopCount(0), result.Repetition);
        var expected = new List<(byte[] Rgba, int Delay, int Disposal)>
        {
            (Rgba("RG"), 3, 0),
            (Rgba("GB"), 7, 1),
            (Rgba("BW"), 100, 2)
        };
        for (int i = 0; i < expected.Count; i++)
        {
            GifFrame frame = result.Frames[i];
            Assert.Equal(i, frame.Index);
            Assert.Equal(2, frame.CanvasWidth);
            Assert.Equal(1, frame.CanvasHeight);
            Assert.Equal(expected[i].Rgba, frame.CopyRgbaPixels());
            Assert.Equal(new GifFrameDelay(expected[i].Delay), frame.Delay);
        }
        Assert.Equal(16410L, peakAtFrameTwo);
    }

    [Theory]
    [InlineData(16394L, 1, 16402L)]
    [InlineData(16401L, 1, 16402L)]
    [InlineData(16402L, 2, 16410L)]
    [InlineData(16409L, 2, 16410L)]
    public void CumulativeRetainedFullCanvases_OneByteShortRejectsAtTheFirstFrameNeedingMore(long allowed, int failingFrame, long observed)
    {
        byte[] gif = ThreeFullFramesWithDisposalZeroOneTwo();
        var limits = new GifDecodeLimits(2, 1, 3, gif.Length, allowed);

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "DecodedMemoryBytesExceeded", limits);

        Assert.Equal(GifDecodeLimit.DecodedMemoryBytes, error.Limit);
        Assert.Equal("MaxDecodedMemoryBytes", error.LimitName);
        Assert.Equal(observed, error.ObservedValue);
        Assert.Equal(allowed, error.AllowedValue);
        Assert.Equal(failingFrame, error.FrameIndex);
        Assert.Contains("observed value is " + observed, error.Message);
        Assert.Contains("budget MaxDecodedMemoryBytes is " + allowed, error.Message);
        Assert.True(error.EncodedByteOffset.HasValue);
            Assert.True(error.EncodedByteOffset.HasValue);
            Assert.InRange(error.EncodedByteOffset.GetValueOrDefault(), 0, gif.Length - 1);
    }

    [Fact]
    public void DisposalThree_RestoreCopiesAreCountedWhileLive_AndConsecutiveRestoreFramesComposeCorrectly()
    {
        byte[] gif = ConsecutiveRestoreFrames();
        // Frame 0: output 8 + full indices 2 + scratch = 16394.
        // Frame 1 (0 -> 3): retained 8 + new output 8 + pre-draw restore snapshot 8 + full indices 2.
        // Frame 2 (3 -> 3): retained 16 + live restore 8 + clone/new output 8 + subrect index 1.
        // Frame 3 (3 -> 0): retained 24 + live restore 8 + clone/new output 8 + subrect index 1.
        const long peakAtFrameThree = 3 * 8 + 8 + 8 + 1 + CompatibilityScratch;
        var exact = new GifDecodeLimits(2, 1, 4, gif.Length, peakAtFrameThree);

        GifDecodeResult result = GifDecoder.Decode(gif, exact);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(4, result.Frames.Count);
        byte[][] expected =
        {
            Rgba("RR"), Rgba("GB"), Rgba("WR"), Rgba("RG")
        };
        int[] delays = { 3, 4, 5, 6 };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(i, result.Frames[i].Index);
            Assert.Equal(2, result.Frames[i].CanvasWidth);
            Assert.Equal(1, result.Frames[i].CanvasHeight);
            Assert.Equal(expected[i], result.Frames[i].CopyRgbaPixels());
            Assert.Equal(new GifFrameDelay(delays[i]), result.Frames[i].Delay);
        }
        Assert.Equal(new GifLoopCount(0), result.Repetition);
        Assert.Equal(16425L, peakAtFrameThree);
    }

    [Theory]
    [InlineData(16409L, 1, 16410L)]
    [InlineData(16410L, 2, 16417L)]
    [InlineData(16416L, 2, 16417L)]
    [InlineData(16417L, 3, 16425L)]
    [InlineData(16424L, 3, 16425L)]
    public void DisposalThree_LiveRestoreAndCloneAccountingRejectsBeforeAcquisitionWithoutPartialFrames(long allowed, int failingFrame, long observed)
    {
        byte[] gif = ConsecutiveRestoreFrames();
        var limits = new GifDecodeLimits(2, 1, 4, gif.Length, allowed);

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.BudgetExceeded, "DecodedMemoryBytesExceeded", limits);

        Assert.Equal(GifDecodeLimit.DecodedMemoryBytes, error.Limit);
        Assert.Equal(observed, error.ObservedValue);
        Assert.Equal(allowed, error.AllowedValue);
        Assert.Equal(failingFrame, error.FrameIndex);
        Assert.True(error.EncodedByteOffset.HasValue);
            Assert.True(error.EncodedByteOffset.HasValue);
            Assert.InRange(error.EncodedByteOffset.GetValueOrDefault(), 0, gif.Length - 1);
    }

    [Fact]
    public void CumulativeMemoryFailure_RetainsNoRawLoopOrEarlierAuthoredDelays()
    {
        byte[] gif = ThreeFullFramesWithDisposalZeroOneTwo();
        var onlyOneFrameWorth = new GifDecodeLimits(2, 1, 3, gif.Length, 16394);

        GifDecodeResult result = GifDecoder.Decode(gif, onlyOneFrameWorth);

        Assert.False(result.IsSuccess);
        Assert.Equal(GifDecodeFailureKind.BudgetExceeded, result.Error.Kind);
        Assert.Equal(1, result.Error.FrameIndex);
        Assert.Equal(0, result.CanvasWidth);
        Assert.Equal(0, result.CanvasHeight);
        Assert.Empty(result.Frames);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
        Assert.Equal("DecodedMemoryBytesExceeded", result.Error.Cause);
        Assert.Equal(GifDecodeLimit.DecodedMemoryBytes, result.Error.Limit);
        Assert.Equal(16402L, result.Error.ObservedValue);
        Assert.Equal(16394L, result.Error.AllowedValue);
    }
}
