using Blasphemous.CustomBackgrounds.Gif;
using System;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// A failure in a later authored image must discard the whole result. Each case checks
/// the public structured category/cause/frame and that no earlier or invented frame leaks.
/// </summary>
public class GifMultiFrameFailureTests
{
    [Fact]
    public void TruncatedLaterImageDescriptor_ReportsThatFrameAndReturnsNoEarlierFrames()
    {
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1 })
            .Raw(0x2C, 0, 0, 0, 0)
            .Build();
        int secondSeparator = gif.Length - 6;

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedImageDescriptor");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(secondSeparator + 1, error.EncodedByteOffset);
        Assert.Contains("incomplete", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
    }

    [Fact]
    public void TruncatedLaterLocalColorTable_IsMalformedNotFilledFromGlobalPaletteOrZero()
    {
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1 })
            // Complete second descriptor (0..3 offsets/dimensions, packed 0x81 = LCT of 4 entries),
            // followed by only six of the twelve local-table bytes before the trailer.
            .Raw(0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x81, 1, 2, 3, 4, 5, 6)
            .Build();
        int secondSeparator = gif.Length - 17;
        int localTableOffset = secondSeparator + 10;

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedLocalColorTable");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(localTableOffset, error.EncodedByteOffset);
        Assert.Contains("declares 4 entries", error.Message);
        Assert.Contains("ends inside the table", error.Message);
    }

    [Fact]
    public void LaterInvalidLzwMinimumCodeSize_IsMalformedWithImageOneContext()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0 })
            .Raw(0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x00, 0x09)
            .Build();
        int minimumCodeSizeOffset = gif.Length - 2;

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "InvalidLzwMinimumCodeSize");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(minimumCodeSizeOffset, error.EncodedByteOffset);
        Assert.Contains("Image 1 declares LZW minimum code size 9", error.Message);
        Assert.Null(error.ObservedValue);
        Assert.Null(error.AllowedValue);
    }

    [Fact]
    public void LaterTruncatedImageSubBlock_IsMalformedAndDoesNotKeepTheFirstValidFrame()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0 })
            // Second 1x1 descriptor with no LCT, min code size 2, then a length-3
            // sub-block containing only one data byte before the appended trailer.
            .Raw(0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x00, 0x02, 0x03, 0x04)
            .Build();
        int lengthOffset = gif.Length - 3;

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedImageData");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(lengthOffset, error.EncodedByteOffset);
        Assert.Contains("declares 3 byte(s), with only 2 remaining", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
    }

    [Fact]
    public void LaterUndefinedLzwCode_IsStructuredDecodeFailureWithCodeAndFrameContext()
    {
        var writer = new GifBitWriter();
        writer.Write(4, 3); // clear
        writer.Write(0, 3); // valid literal; dictionary next slot is now 6
        writer.Write(7, 3); // undefined: above end code 5 and next slot 6
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0 })
            .Frame(null, frameWidth: 1, frameHeight: 1, minimumCodeSize: 2, rawLzw: writer.Finish())
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwCodeOutOfRange");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(7L, error.ObservedValue);
        Assert.Equal(5L, error.AllowedValue);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Contains("Image 1 read undefined LZW code 7", error.Message);
        Assert.Contains("next dictionary slot is 6", error.Message);
    }

    [Fact]
    public void LaterOpaquePaletteIndexOutsideItsLocalTable_IsNotMaskedOrClippedToEarlierFrames()
    {
        byte[][] localColors = { RgbPalette[0], RgbPalette[1] };
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1 })
            .Frame(new byte[] { 0, 2 }, frameWidth: 2, frameHeight: 1, localPalette: true, localColors: localColors)
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "PaletteIndexOutOfRange");

        Assert.Equal(1, error.FrameIndex);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Contains("Image 1 pixel at frame column 1, row 0", error.Message);
        Assert.Contains("colour-table index 2", error.Message);
        Assert.Contains("active palette has only 2 entries", error.Message);
        Assert.True(error.EncodedByteOffset.HasValue);
        Assert.Throws<ArgumentNullException>(() => GifDecoder.Decode(gif, null));
    }

    [Fact]
    public void TransparentRawIndexOutsideLocalPalette_IsSkippedWithoutLookupOrInventedColour()
    {
        byte[][] localColors = { RgbPalette[3], RgbPalette[1] };
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .GraphicControl(0, transparentIndex: 2)
            .Frame(new byte[] { 0, 1 })
            .GraphicControl(7, transparentIndex: 2)
            .Frame(new byte[] { 0, 2 }, frameWidth: 2, frameHeight: 1, localPalette: true, localColors: localColors)
            .Build();

        GifDecodeResult result = Decode(gif);

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(2, result.Frames.Count);
        Assert.Equal(Rgba("RG"), result.Frames[0].CopyRgbaPixels());
        // Index 2 is outside the two-entry LCT but is the GCE's transparent raw index:
        // it preserves retained green at the second pixel, while opaque raw index 0
        // paints white over the first. No palette lookup or invented colour is used.
        Assert.Equal(Rgba("WG"), result.Frames[1].CopyRgbaPixels());
        Assert.Equal(new GifFrameDelay(7), result.Frames[1].Delay);
    }

    [Fact]
    public void LaterFrameRectangleOutsideCanvas_FailsWithItsGeometryInsteadOfClipping()
    {
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1 })
            .Frame(new byte[] { 2 }, left: 2, top: 0, frameWidth: 1, frameHeight: 1)
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "FrameRectangleOutsideCanvas");

        Assert.Equal(1, error.FrameIndex);
        Assert.Contains("Image 1 rectangle left=2, top=0, width=1, height=1", error.Message);
        Assert.Contains("logical canvas 2x1", error.Message);
        Assert.Contains("clipping is not performed", error.Message);
    }

    [Fact]
    public void LaterEmptyFrameDimensions_AreRejectedBeforeAnySecondFrameIsExposed()
    {
        byte[] gif = Builder(2, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1 })
            .Frame(new byte[0], left: 0, top: 0, frameWidth: 0, frameHeight: 1)
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "InvalidFrameDimensions");

        Assert.Equal(1, error.FrameIndex);
        Assert.Contains("Image 1 declares an empty 0x1 frame rectangle", error.Message);
    }

    [Fact]
    public void LaterFrameWithoutLocalOrGlobalPalette_IsMissingColorTableNotAGlobalFallback()
    {
        byte[] gif = Builder(1, 1)
            .Frame(new byte[] { 0 }, localPalette: true)
            .Frame(new byte[] { 1 })
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "MissingColorTable");

        Assert.Equal(1, error.FrameIndex);
        Assert.Contains("Image 1 has no local colour table", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
    }

    [Fact]
    public void PlainTextAfterTwoComposedFrames_IsUnsupportedAndReturnsNoPartialFrameList()
    {
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette)
            .GraphicControl(4).Frame(new byte[] { 0 })
            .GraphicControl(5).Frame(new byte[] { 1 });
        byte[] prefix = builder.Build(includeTrailer: false);
        int extensionIntroducer = prefix.Length;
        byte[] gif = builder.Raw(0x21, 0x01).Loop(0).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.UnsupportedFeature, "PlainTextExtensionUnsupported");

        Assert.Equal(extensionIntroducer + 1, error.EncodedByteOffset);
        Assert.Equal(1, error.FrameIndex);
        Assert.Contains("Plain Text Extension (0x01)", error.Message);
        Assert.Contains("byte offset " + (extensionIntroducer + 1), error.Message);
        Assert.Contains("not supported by this raster decoder", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Null(error.ObservedValue);
        Assert.Null(error.AllowedValue);
    }

    [Fact]
    public void ManyValidFramesFollowedByTruncatedMetadata_ReturnOneStructuredFailureNotAnyPrefixFrames()
    {
        GifBuilder builder = Builder(3, 2).GlobalPalette(RgbPalette).Loop(0);
        for (int i = 0; i < 9; i++)
            builder.GraphicControl(2 + i).Frame(new byte[] { 0, 1, 2, 1, 2, 3 });
        byte[] prefix = builder.Build(includeTrailer: false);
        int commentIntroducer = prefix.Length;
        byte[] gif = builder.Raw(0x21, 0xFE, 5, (byte)'h', (byte)'e').Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedCommentExtension");

        Assert.Equal(prefix.Length, gif.Length - 6);
        Assert.Equal(commentIntroducer + 2, error.EncodedByteOffset);
        Assert.Equal(8, error.FrameIndex);
        Assert.Contains("declares 5 byte(s), with only 3 remaining", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
    }
}
