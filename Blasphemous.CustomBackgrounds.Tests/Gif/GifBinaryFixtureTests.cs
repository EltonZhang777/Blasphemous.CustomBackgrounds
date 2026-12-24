using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Real, committed GIF binary fixtures. Expected RGBA below is asserted independently
/// at the pure decoder boundary from the authored canvas dimensions, palettes and pixels.
/// Only reading these source fixtures uses file I/O; GifDecoder itself receives byte[].
/// </summary>
public class GifBinaryFixtureTests
{
    private static string FixtureDirectory =>
        Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Gif", "Fixtures");

    private static byte[] ReadFixture(string name)
    {
        return File.ReadAllBytes(Path.Combine(FixtureDirectory, name));
    }

    [Fact]
    public void CommittedGifBinaries_MatchRecordedSha256Manifest_WithNoUnlistedFixtures()
    {
        string directory = FixtureDirectory;
        var actualFiles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string path in Directory.GetFiles(directory, "*.gif", SearchOption.TopDirectoryOnly))
            actualFiles.Add(Path.GetFileName(path));
        var manifestFiles = new SortedSet<string>(StringComparer.Ordinal);

        using (SHA256 sha = SHA256.Create())
        {
            foreach (string rawLine in File.ReadAllLines(Path.Combine(directory, "SHA256SUMS.txt")))
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                    continue;
                string[] columns = line.Split(new[] { "  " }, StringSplitOptions.None);
                Assert.Equal(2, columns.Length);
                Assert.Equal(64, columns[0].Length);
                manifestFiles.Add(columns[1]);
                string digest = BitConverter.ToString(sha.ComputeHash(ReadFixture(columns[1]))).Replace("-", string.Empty).ToLowerInvariant();
                Assert.Equal(columns[0], digest);
            }
        }

        Assert.Equal(6, manifestFiles.Count);
        Assert.Equal(manifestFiles, actualFiles);
    }

    [Fact]
    public void Pillow12_3_0_SingleGif87a_OnePixel_MatchesRawTopDownRgba()
    {
        GifDecodeResult result = DecodeFixture("01_pillow_single_gif87a_1x1.gif");

        Assert.Equal(1, result.CanvasWidth);
        Assert.Equal(1, result.CanvasHeight);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
        GifFrame frame = Assert.Single(result.Frames);
        AssertFrame(frame, 0, 1, 1, GifFrameDelay.Absent, new byte[] { 0xB9, 0x17, 0x16, 0xFF });
    }

    [Fact]
    public void SingleGif89a_Gct_BottomRightEdgeSubrect_TransparentRawIndexAndInitialCanvas()
    {
        GifDecodeResult result = DecodeFixture("02_single_89a_gct_subrect_transparent.gif");

        Assert.Equal(3, result.CanvasWidth);
        Assert.Equal(2, result.CanvasHeight);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
        GifFrame frame = Assert.Single(result.Frames);
        AssertFrame(frame, 0, 3, 2, new GifFrameDelay(0), Rgba("...", "..B"));
    }

    [Fact]
    public void MultiGif89a_RawDelaysAbsent0To65535_FullCanvasDeltas_ExplicitLoopZero()
    {
        GifDecodeResult result = DecodeFixture("03_multi_89a_raw_delays_delta_loop0.gif");

        Assert.Equal(2, result.CanvasWidth);
        Assert.Equal(1, result.CanvasHeight);
        Assert.Equal(new GifLoopCount(0), result.Repetition);
        Assert.True(result.Repetition.IsPresent);
        Assert.Equal(0, result.Repetition.Count);
        Assert.Equal(7, result.Frames.Count);
        byte[][] expectedRgba = { Rgba("RG"), Rgba("GB"), Rgba("BB"), Rgba("WB"), Rgba("WB"), Rgba("RB"), Rgba("GW") };
        var expectedDelays = new[]
        {
            GifFrameDelay.Absent,
            new GifFrameDelay(0),
            new GifFrameDelay(1),
            new GifFrameDelay(2),
            new GifFrameDelay(7),
            new GifFrameDelay(100),
            new GifFrameDelay(65535)
        };
        for (int i = 0; i < expectedRgba.Length; i++)
        {
            AssertFrame(result.Frames[i], i, 2, 1, expectedDelays[i], expectedRgba[i]);
            Assert.Equal(i != 0, result.Frames[i].Delay.IsPresent);
        }
        Assert.Equal(65535, result.Frames[6].Delay.Centiseconds);
    }

    [Fact]
    public void MultiGif89a_DisposalZeroOneTwoThree_SubrectClearAndRestore_FiniteLoopCountPreservedRaw()
    {
        GifDecodeResult result = DecodeFixture("04_multi_89a_disposal0123_loopfinite.gif");

        Assert.Equal(2, result.CanvasWidth);
        Assert.Equal(2, result.CanvasHeight);
        Assert.Equal(new GifLoopCount(2), result.Repetition);
        Assert.True(result.Repetition.IsPresent);
        // Disposal 2 clears its right column to transparent black, not the GCT background
        // colour. Disposal 3 restores the baseline from before its frame was painted,
        // including when another restore frame follows it.
        byte[][] expectedRgba = { Rgba("RG", "GB"), Rgba("WW", "GB"), Rgba("WB", "GW"), Rgba("W.", "RB"), Rgba("W.", "RW") };
        Assert.Equal(5, result.Frames.Count);
        for (int i = 0; i < expectedRgba.Length; i++)
        {
            AssertFrame(result.Frames[i], i, 2, 2, new GifFrameDelay(2 + i), expectedRgba[i]);
        }
    }

    [Fact]
    public void MultiGif87a_LctOverridesGct_InterlacedRightBottomSubrect_ThenTopLeftCorner()
    {
        GifDecodeResult result = DecodeFixture("05_multi_87a_lct_interlaced_edges.gif");

        Assert.Equal(3, result.CanvasWidth);
        Assert.Equal(4, result.CanvasHeight);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
        Assert.Equal(3, result.Frames.Count);
        AssertFrame(result.Frames[0], 0, 3, 4, GifFrameDelay.Absent, Rgba("RGB", "WWR", "GBW", "BRG"));
        // Stored interlace pass rows are source rows 0, 2, 1 for a height-three frame.
        AssertFrame(result.Frames[1], 1, 3, 4, GifFrameDelay.Absent, Rgba("RGB", "WYC", "GCM", "BMK"));
        AssertFrame(result.Frames[2], 2, 3, 4, GifFrameDelay.Absent, Rgba("KGB", "WYC", "GCM", "BMK"));
    }

    [Fact]
    public void MultiGif89a_NoGct_PerFrameLcts_BenignCommentAndApplicationBlocks_AnimextsFiniteLoop()
    {
        GifDecodeResult result = DecodeFixture("06_multi_89a_lcts_benign_extensions_loop1.gif");

        Assert.Equal(2, result.CanvasWidth);
        Assert.Equal(1, result.CanvasHeight);
        Assert.Equal(new GifLoopCount(1), result.Repetition);
        Assert.True(result.Repetition.IsPresent);
        Assert.Equal(2, result.Frames.Count);
        // The first image covers only the right pixel. The unpainted left pixel uses the
        // decoder's transparent-black initial canvas; the opaque right pixel uses LCT[0].
        AssertFrame(result.Frames[0], 0, 2, 1, GifFrameDelay.Absent, Rgba(".Y"));
        // The second local RGBW table overrides the first LCT for its own full-width image.
        AssertFrame(result.Frames[1], 1, 2, 1, new GifFrameDelay(2), Rgba("WB"));
    }

    private static GifDecodeResult DecodeFixture(string name)
    {
        GifDecodeResult result = Decode(ReadFixture(name));
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Null(result.Error);
        return result;
    }

    private static void AssertFrame(GifFrame frame, int index, int width, int height, GifFrameDelay delay, byte[] expectedRgba)
    {
        Assert.Equal(index, frame.Index);
        Assert.Equal(width, frame.CanvasWidth);
        Assert.Equal(height, frame.CanvasHeight);
        Assert.Equal(delay, frame.Delay);
        Assert.Equal(expectedRgba, frame.CopyRgbaPixels());
    }
}
