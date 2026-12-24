using Blasphemous.CustomBackgrounds.Gif;
using System;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

public class GifDecoderCompositionTests
{
    [Fact]
    public void Gif87a_GlobalPalette_DecodesExactTopDownRgbaAndAbsentMetadata()
    {
        byte[] gif = Builder(2, 2, gif89: false)
            .GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1, 2, 3 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(2, result.CanvasWidth);
        Assert.Equal(2, result.CanvasHeight);
        Assert.False(result.Repetition.IsPresent);
        Assert.Equal(0, result.Repetition.Count);
        GifFrame frame = Assert.Single(result.Frames);
        Assert.Equal(0, frame.Index);
        Assert.Equal(2, frame.CanvasWidth);
        Assert.Equal(2, frame.CanvasHeight);
        Assert.Equal(GifFrameDelay.Absent, frame.Delay);
        Assert.False(frame.Delay.IsPresent);
        Assert.Equal(0, frame.Delay.Centiseconds);
        Assert.Equal(
            Pixels(
                255, 0, 0, 255, 0, 255, 0, 255,
                0, 0, 255, 255, 255, 255, 255, 255),
            frame.CopyRgbaPixels());
    }

    [Fact]
    public void Gif89a_LocalPaletteOverridesGlobalPaletteForImageData()
    {
        byte[][] local =
        {
            new byte[] { 1, 2, 3 },
            new byte[] { 40, 50, 60 },
            new byte[] { 100, 110, 120 },
            new byte[] { 200, 210, 220 }
        };
        byte[] gif = Builder(2, 1)
            .GlobalPalette(RgbPalette)
            .Frame(new byte[] { 1, 3 }, localPalette: true, localColors: local)
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            Pixels(40, 50, 60, 255, 200, 210, 220, 255),
            Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void Gif89a_Transparency_LeavesTransparentBlackAndOpaqueRgb()
    {
        byte[] gif = Builder(3, 2)
            .GlobalPalette(RgbPalette)
            .GraphicControl(7, transparentIndex: 1, disposal: 2)
            .Frame(new byte[] { 0, 1, 2, 1, 3, 0 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        GifFrame frame = Assert.Single(result.Frames);
        Assert.Equal(new GifFrameDelay(7), frame.Delay);
        Assert.True(frame.Delay.IsPresent);
        Assert.Equal(7, frame.Delay.Centiseconds);
        Assert.Equal(
            Pixels(
                255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 255, 255,
                0, 0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 255),
            frame.CopyRgbaPixels());
    }

    [Fact]
    public void GceWithoutTransparencyFlag_DoesNotTreatIndexAsTransparent()
    {
        byte[] gif = Builder(2, 1)
            .GlobalPalette(new[] { RgbPalette[0], RgbPalette[1] })
            .GraphicControl(5, transparentIndex: null, disposal: 1)
            .Frame(new byte[] { 0, 1 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.Equal(Pixels(255, 0, 0, 255, 0, 255, 0, 255), Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void SubRectangleFrame_ComposesOntoFullLogicalCanvasInDisplayCoordinates()
    {
        byte[] gif = Builder(4, 3)
            .GlobalPalette(RgbPalette)
            .Frame(new byte[] { 1, 2, 3, 0 }, left: 1, top: 1, frameWidth: 2, frameHeight: 2)
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.CanvasWidth);
        Assert.Equal(3, result.CanvasHeight);
        Assert.Equal(
            Pixels(
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                0, 0, 0, 0, 0, 255, 0, 255, 0, 0, 255, 255, 0, 0, 0, 0,
                0, 0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 255, 0, 0, 0, 0),
            Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(600)]
    [InlineData(65535)]
    public void Gce_RetainsRawDelayWithoutTimingNormalization(int rawCentiseconds)
    {
        byte[] gif = Builder(1, 1)
            .GlobalPalette(RgbPalette)
            .GraphicControl(rawCentiseconds)
            .Frame(new byte[] { 0 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        GifFrameDelay delay = Assert.Single(result.Frames).Delay;
        Assert.True(delay.IsPresent);
        Assert.Equal(rawCentiseconds, delay.Centiseconds);
        Assert.Equal(new GifFrameDelay(rawCentiseconds), delay);
    }

    [Fact]
    public void NoGce_IsDistinctFromAnExplicitZeroDelay()
    {
        byte[] withoutGce = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        byte[] withZero = Builder(1, 1).GlobalPalette(RgbPalette).GraphicControl(0).Frame(new byte[] { 0 }).Build();

        GifFrameDelay absent = Assert.Single(Decode(withoutGce).Frames).Delay;
        GifFrameDelay zero = Assert.Single(Decode(withZero).Frames).Delay;

        Assert.False(absent.IsPresent);
        Assert.True(zero.IsPresent);
        Assert.Equal(0, zero.Centiseconds);
        Assert.NotEqual(absent, zero);
        Assert.NotEqual(absent.GetHashCode(), zero.GetHashCode());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(1234)]
    [InlineData(65535)]
    public void NetscapeLoop_RetainsRawRepetitionIncludingZero(int rawCount)
    {
        byte[] gif = Builder(1, 1)
            .GlobalPalette(RgbPalette)
            .Loop(rawCount)
            .Frame(new byte[] { 0 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.True(result.Repetition.IsPresent);
        Assert.Equal(rawCount, result.Repetition.Count);
        Assert.Equal(new GifLoopCount(rawCount), result.Repetition);
    }

    [Fact]
    public void AnimextsLoop_AndCommentAndUnknownApplication_AreRecognizedWithoutChangingPixels()
    {
        byte[] gif = Builder(1, 1)
            .GlobalPalette(RgbPalette)
            .Raw(0x21, 0xFE, 3, (byte)'o', (byte)'k', (byte)'!', 0) // comment extension
            .Raw(0x21, 0xFF, 11, (byte)'U', (byte)'N', (byte)'K', (byte)'N', (byte)'O', (byte)'W', (byte)'N', (byte)'0', (byte)'0', (byte)'0', (byte)'1', 2, 0xAA, 0x55, 0)
            .Loop(321, "ANIMEXTS1.0")
            .Frame(new byte[] { 0 })
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.True(result.Repetition.IsPresent);
        Assert.Equal(321, result.Repetition.Count);
        Assert.Equal(Pixels(255, 0, 0, 255), Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void NoLoopExtension_IsDistinctFromExplicitZeroLoopCount()
    {
        byte[] noLoop = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        byte[] zeroLoop = Builder(1, 1).GlobalPalette(RgbPalette).Loop(0).Frame(new byte[] { 0 }).Build();

        GifLoopCount absent = Decode(noLoop).Repetition;
        GifLoopCount zero = Decode(zeroLoop).Repetition;

        Assert.False(absent.IsPresent);
        Assert.True(zero.IsPresent);
        Assert.Equal(0, zero.Count);
        Assert.NotEqual(absent, zero);
        Assert.NotEqual(absent.GetHashCode(), zero.GetHashCode());
        Assert.Equal(GifLoopCount.Absent, absent);
    }

    [Fact]
    public void LoopAfterImageBeforeTrailer_IsStillReturnedAsRawMetadata()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Loop(9).Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        Assert.True(result.Repetition.IsPresent);
        Assert.Equal(9, result.Repetition.Count);
    }

    [Fact]
    public void ReturnedPixelCopies_AreCallerOwnedAndDoNotMutateDecoderState()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        GifDecodeResult result = Decode(gif);
        GifFrame frame = Assert.Single(result.Frames);

        byte[] first = frame.CopyRgbaPixels();
        first[0] = 0;
        first[3] = 0;
        byte[] second = frame.CopyRgbaPixels();

        Assert.Equal(Pixels(255, 0, 0, 255), second);
        Assert.NotSame(first, second);
    }

    [Fact]
    public void InterlacedFrame_MapsEncodedRowOrdinalsThroughAllFourPasses()
    {
        // Canvas 1x9: encoded ordinal rows target display rows [0,8,4,2,6,1,3,5,7].
        // Supplying a palette index according to the target row makes any mis-mapping visible.
        byte[] encodedOrdinals = new byte[] { 0, 0, 0, 2, 2, 1, 3, 1, 3 };
        byte[] gif = Builder(1, 9)
            .GlobalPalette(RgbPalette)
            .Frame(encodedOrdinals, interlaced: true)
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        byte[] expected = new byte[9 * 4];
        int[] displayRowPalette = { 0, 1, 2, 3, 0, 1, 2, 3, 0 };
        for (int row = 0; row < 9; row++)
        {
            expected[row * 4] = RgbPalette[displayRowPalette[row]][0];
            expected[row * 4 + 1] = RgbPalette[displayRowPalette[row]][1];
            expected[row * 4 + 2] = RgbPalette[displayRowPalette[row]][2];
            expected[row * 4 + 3] = 255;
        }
        Assert.Equal(expected, Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void InterlacedSubRectangleFrame_UsesRowMappingThenCanvasOffset()
    {
        // 2x5 frame at left=1,top=2 on a 3x8 canvas: ordinal rows target [0,4,2,1,3].
        // Each row's two pixels carry its display-row palette index repeated.
        byte[] ordinals = { 0, 0, 0, 0, 2, 2, 1, 1, 3, 3 };
        byte[] gif = Builder(3, 8)
            .GlobalPalette(RgbPalette)
            .Frame(ordinals, left: 1, top: 2, frameWidth: 2, frameHeight: 5, interlaced: true)
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess);
        byte[] pixels = Assert.Single(result.Frames).CopyRgbaPixels();
        // The fixture stores, in encoded ordinal order, the palette index belonging
        // to each ordinal's target row. Assert the final top-down display rows:
        // target frame rows 0..4 received encoded ordinals 0,3,2,4,1 respectively.
        for (int frameRow = 0; frameRow < 5; frameRow++)
        {
            int paletteIndex = frameRow % 4;
            for (int column = 0; column < 2; column++)
            {
                int offset = ((2 + frameRow) * 3 + 1 + column) * 4;
                Assert.Equal(RgbPalette[paletteIndex][0], pixels[offset]);
                Assert.Equal(RgbPalette[paletteIndex][1], pixels[offset + 1]);
                Assert.Equal(RgbPalette[paletteIndex][2], pixels[offset + 2]);
                Assert.Equal(255, pixels[offset + 3]);
            }
        }
        // The rest of the canvas must remain untouched transparent black.
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 3; x++)
        {
            if (y >= 2 && y < 7 && x >= 1 && x < 3)
                continue;
            int offset = (y * 3 + x) * 4;
            string actual = pixels[offset] + "," + pixels[offset + 1] + "," + pixels[offset + 2] + "," + pixels[offset + 3];
            Assert.True(actual == "0,0,0,0", "Outside the frame at canvas (" + x + ", " + y + ") was " + actual);
        }
    }

    [Fact]
    public void InterlacedLargeRaster_DoesNotAcquireMappingArraysForEveryPixel()
    {
        const int width = 1024;
        const int height = 1024;
        const int canvasBytes = width * height * 4;
        // Programmatic, highly compressible input: one million opaque red pixels in all
        // four interlace passes. The explicit test-only limits are not product defaults.
        byte[] gif = Builder(width, height)
            .GlobalPalette(RgbPalette)
            .Frame(new byte[width * height], interlaced: true)
            .Build();
        var limits = new GifDecodeLimits(width, height, 1, 1024 * 1024, 32L * 1024 * 1024);

        long before = GC.GetAllocatedBytesForCurrentThread();
        GifDecodeResult result = GifDecoder.Decode(gif, limits);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(result.IsSuccess, result.Error?.Message);
        byte[] pixels = Assert.Single(result.Frames).CopyRgbaPixels();
        Assert.Equal(canvasBytes, pixels.Length);
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            Assert.Equal(255, pixels[offset]);
            Assert.Equal(0, pixels[offset + 1]);
            Assert.Equal(0, pixels[offset + 2]);
            Assert.Equal(255, pixels[offset + 3]);
        }
        // A per-pixel mapper allocating two arrays for each of these pixels would add about
        // 64 MiB on x64 in addition to the 5 MiB output/index buffers. A fixed 16 MiB
        // test ceiling leaves headroom for legitimate buffers while catching that regression.
        Assert.InRange(allocated, canvasBytes, 16L * 1024 * 1024);
    }

    [Fact]
    public void Lzw_DictionaryGrowthThroughTwelveBitCodes_RoundTripsLargeRaster()
    {
        const int width = 96;
        const int height = 96;
        var indices = new byte[width * height];
        uint state = 0xC0FFEE42u;
        for (int i = 0; i < indices.Length; i++)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            indices[i] = (byte)(state >> 24 & 3);
        }
        byte[] gif = Builder(width, height).GlobalPalette(RgbPalette).Frame(indices).Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        byte[] actual = Assert.Single(result.Frames).CopyRgbaPixels();
        Assert.Equal(indices.Length * 4, actual.Length);
        for (int i = 0; i < indices.Length; i++)
        {
            byte[] rgb = RgbPalette[indices[i]];
            Assert.Equal(rgb[0], actual[i * 4]);
            Assert.Equal(rgb[1], actual[i * 4 + 1]);
            Assert.Equal(rgb[2], actual[i * 4 + 2]);
            Assert.Equal(255, actual[i * 4 + 3]);
        }
    }

    [Fact]
    public void Lzw_KwKwKCode_ProducesRepeatedPreviousSequence()
    {
        // min=2: clear=4, EOI=5, next=6. clear(4), literal0, KwKwK(6), EOI(5).
        // The KwKwK code expands the previous literal plus its first byte: 0, 0, 0.
        var writer = new GifBitWriter();
        writer.Write(4, 3);
        writer.Write(0, 3);
        writer.Write(6, 3);
        writer.Write(5, 3);
        byte[] gif = Builder(3, 1).GlobalPalette(RgbPalette)
            .Frame(null, frameWidth: 3, frameHeight: 1, minimumCodeSize: 2, rawLzw: writer.Finish())
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(Pixels(255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255), Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void Lzw_MidStreamClearCode_ResetsDictionaryAndWidthThenContinues()
    {
        // min=2: clear=4, EOI=5. Two literals, reset, three literals. The final
        // literal creates decoder entry 7 -> next slot 8, so EOI is four bits.
        var writer = new GifBitWriter();
        writer.Write(4, 3);
        writer.Write(0, 3);
        writer.Write(1, 3);
        writer.Write(4, 3);
        writer.Write(2, 3);
        writer.Write(3, 3);
        writer.Write(0, 3);
        writer.Write(5, 4);
        byte[] gif = Builder(5, 1).GlobalPalette(RgbPalette)
            .Frame(null, frameWidth: 5, frameHeight: 1, rawLzw: writer.Finish())
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(
            Pixels(255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255, 255, 0, 0, 255),
            Assert.Single(result.Frames).CopyRgbaPixels());
    }

    [Fact]
    public void RawMetadataValueTypes_RejectOutOfRangeValuesAndKeepExplicitZeroPresent()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifFrameDelay(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifFrameDelay(65536));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifLoopCount(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GifLoopCount(65536));
        Assert.True(new GifLoopCount(0).IsPresent);
        Assert.True(new GifFrameDelay(0).IsPresent);
        Assert.Equal(new GifFrameDelay(42), new GifFrameDelay(42));
        Assert.Equal(new GifLoopCount(42), new GifLoopCount(42));
        Assert.Equal("42 (raw)", new GifLoopCount(42).ToString());
        Assert.Equal("absent (raw)", GifFrameDelay.Absent.ToString());
    }
}
