using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Text;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

public class GifDecoderMalformedTests
{
    private static GifBuilder PaletteBuilder(int width = 1, int height = 1, bool gif89 = true)
    {
        return Builder(width, height, gif89).GlobalPalette(RgbPalette);
    }

    private static byte[] SimpleValid()
    {
        return PaletteBuilder().Frame(new byte[] { 0 }).Build();
    }

    [Theory]
    [InlineData("")]
    [InlineData("G")]
    [InlineData("GIF")]
    [InlineData("GIF8")]
    [InlineData("GIF87")]
    [InlineData("GIF89")]
    public void ShortOrIncompleteSignature_IsClassifiedWithoutReadingPastInput(string ascii)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(ascii);

        GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.InvalidOrUnsupportedSignature, "IncompleteSignature");

        Assert.Equal(0, error.EncodedByteOffset);
        Assert.Contains(bytes.Length + " byte(s)", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Null(error.LimitName);
    }

    [Theory]
    [InlineData("PNG\r\n\x1a\n")]
    [InlineData("GIF88a")]
    [InlineData("GIF89b")]
    [InlineData("gif89a")]
    [InlineData("JPG89a")]
    [InlineData("GIF90a")]
    [InlineData("\0\0\0\0\0\0")]
    public void UnsupportedOrInvalidSixByteSignature_IsClassifiedFromBytes(string ascii)
    {
        GifDecodeError error = AssertFailure(Encoding.ASCII.GetBytes(ascii), GifDecodeFailureKind.InvalidOrUnsupportedSignature, "InvalidOrUnsupportedSignature");

        Assert.Equal(0, error.EncodedByteOffset);
        Assert.Contains("GIF87a or GIF89a", error.Message);
        Assert.Contains("0x", error.Message);
    }

    [Fact]
    public void NullArguments_AreProgrammingErrorsNotStructuredInputFailures()
    {
        Assert.Throws<ArgumentNullException>(() => GifDecoder.Decode(null, GenerousLimits()));
        Assert.Throws<ArgumentNullException>(() => GifDecoder.Decode(new byte[0], null));
    }

    [Fact]
    public void IncompleteLogicalScreenDescriptor_IsMalformedAtItsStart()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("GIF89a\u0001\u0000\u0001");

        GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedLogicalScreenDescriptor");

        Assert.Equal(6, error.EncodedByteOffset);
        Assert.Contains("incomplete", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ZeroLogicalDimensions_AreRejectedRatherThanUsedAsEmptyCanvas()
    {
        GifDecodeError zeroWidth = AssertFailure(Builder(0, 1).Build(), GifDecodeFailureKind.MalformedStructureOrImage, "ZeroLogicalScreenWidth");
        GifDecodeError zeroHeight = AssertFailure(Builder(1, 0).Build(), GifDecodeFailureKind.MalformedStructureOrImage, "ZeroLogicalScreenHeight");

        Assert.Equal(6, zeroWidth.EncodedByteOffset);
        Assert.Equal(8, zeroHeight.EncodedByteOffset);
        Assert.Contains("zero", zeroWidth.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("zero", zeroHeight.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TruncatedGlobalColorTable_IsMalformedRatherThanZeroFilled()
    {
        byte[] bytes = SimpleValid();
        Array.Resize(ref bytes, 14); // signature + LSD + only one of twelve global-palette bytes

        GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedGlobalColorTable");

        Assert.Equal(13, error.EncodedByteOffset);
        Assert.Contains("declares 4 entries", error.Message);
        Assert.Contains("ends inside the table", error.Message);
    }

    [Fact]
    public void MissingTrailer_MissingImage_AndTrailingData_AreDistinctMalformedCauses()
    {
        byte[] valid = SimpleValid();
        byte[] noTrailer = PaletteBuilder().Frame(new byte[] { 0 }).Build(includeTrailer: false);
        byte[] noImage = PaletteBuilder().Build();
        byte[] trailing = new byte[valid.Length + 1];
        Buffer.BlockCopy(valid, 0, trailing, 0, valid.Length);

        GifDecodeError missingTrailer = AssertFailure(noTrailer, GifDecodeFailureKind.MalformedStructureOrImage, "MissingTrailer");
        GifDecodeError missingImage = AssertFailure(noImage, GifDecodeFailureKind.MalformedStructureOrImage, "MissingImage");
        GifDecodeError afterTrailer = AssertFailure(trailing, GifDecodeFailureKind.MalformedStructureOrImage, "TrailingDataAfterTrailer");

        Assert.Equal(noTrailer.Length, missingTrailer.EncodedByteOffset);
        Assert.Contains("0x3B", missingTrailer.Message);
        Assert.Equal(25, missingImage.EncodedByteOffset);
        Assert.Equal(valid.Length, afterTrailer.EncodedByteOffset);
        Assert.Contains("1 trailing byte", afterTrailer.Message);
    }

    [Fact]
    public void UnknownBlockIntroducer_FailsAtItsOffset()
    {
        byte[] gif = PaletteBuilder().Raw(0x99).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "UnknownBlockIntroducer");

        Assert.Equal(25, error.EncodedByteOffset);
        Assert.Contains("0x99", error.Message);
    }

    [Fact]
    public void TruncatedImageDescriptor_AndReservedDescriptorBits_AreMalformed()
    {
        byte[] shortDescriptor = PaletteBuilder().Raw(0x2C, 0x00, 0x00, 0x00).Build(includeTrailer: false);
        GifDecodeError truncated = AssertFailure(shortDescriptor, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedImageDescriptor");
        Assert.Equal(26, truncated.EncodedByteOffset);
        Assert.Contains("incomplete", truncated.Message, StringComparison.OrdinalIgnoreCase);

        byte[] reserved = SimpleValid();
        Assert.Equal(0x00, reserved[34]);
        reserved[34] = 0x08;
        GifDecodeError bits = AssertFailure(reserved, GifDecodeFailureKind.MalformedStructureOrImage, "ReservedImageDescriptorBits");
        Assert.Equal(34, bits.EncodedByteOffset);
        Assert.Contains("0x08", bits.Message);
    }

    [Fact]
    public void TruncatedLocalColorTable_IsMalformedAtTheTableStart()
    {
        byte[] gif = PaletteBuilder().Raw(
            0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0x81, // local table, four entries
            10, 20, 30).Build(); // only one of twelve declared bytes

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedLocalColorTable");

        Assert.Equal(35, error.EncodedByteOffset);
        Assert.Contains("4 entries", error.Message);
    }

    [Fact]
    public void ImageSubBlocksWithoutZeroTerminator_AreMalformedEvenIfTrailerBytesFollow()
    {
        byte[] gif = SimpleValid();
        Assert.Equal(0x00, gif[gif.Length - 2]);
        gif[gif.Length - 2] = 0x50;

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedImageData");

        Assert.Equal(gif.Length - 2, error.EncodedByteOffset);
        Assert.Contains("80 byte(s)", error.Message);
    }

    [Fact]
    public void TruncatedGraphicControl_InvalidBlockSize_AndMissingTerminator_AreMalformed()
    {
        byte[] truncated = PaletteBuilder().Raw(0x21, 0xF9, 0x04).Build(includeTrailer: false);
        GifDecodeError truncation = AssertFailure(truncated, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedGraphicControlExtension");
        Assert.Equal(28, truncation.EncodedByteOffset);

        byte[] badSize = PaletteBuilder().Raw(0x21, 0xF9, 0x03, 0, 0, 0, 0, 0).Build();
        GifDecodeError size = AssertFailure(badSize, GifDecodeFailureKind.MalformedStructureOrImage, "InvalidGraphicControlBlockSize");
        Assert.Equal(27, size.EncodedByteOffset);
        Assert.Contains("was 3", size.Message);

        byte[] badTerminator = PaletteBuilder().Raw(0x21, 0xF9, 0x04, 0, 0, 0, 0, 1).Build();
        GifDecodeError terminator = AssertFailure(badTerminator, GifDecodeFailureKind.MalformedStructureOrImage, "MissingGraphicControlTerminator");
        Assert.Equal(32, terminator.EncodedByteOffset);
        Assert.Contains("0x01", terminator.Message);
    }

    [Theory]
    [InlineData(0xE0, "ReservedGraphicControlBits")]
    [InlineData(0x10, "ReservedDisposalMethod")]
    public void ReservedGraphicControlFields_AreNotIgnored(int packed, string expectedCause)
    {
        byte[] gif = PaletteBuilder().Raw(0x21, 0xF9, 0x04, (byte)packed, 0, 0, 0, 0).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, expectedCause);

        Assert.Equal(28, error.EncodedByteOffset);
        if (expectedCause == "ReservedDisposalMethod")
        {
            Assert.Contains("disposal method 4", error.Message);
            Assert.Contains("only 0..3 are defined", error.Message);
        }
        else
        {
            Assert.Contains("0x" + packed.ToString("X2"), error.Message);
        }
    }

    [Fact]
    public void DuplicateOrDanglingGraphicControl_IsMalformedRatherThanInheritingControl()
    {
        byte[] duplicate = PaletteBuilder().GraphicControl(2).GraphicControl(3).Frame(new byte[] { 0 }).Build();
        byte[] dangling = PaletteBuilder().GraphicControl(4).Build();

        GifDecodeError repeated = AssertFailure(duplicate, GifDecodeFailureKind.MalformedStructureOrImage, "DuplicateGraphicControlExtension");
        GifDecodeError unconsumed = AssertFailure(dangling, GifDecodeFailureKind.MalformedStructureOrImage, "DanglingGraphicControlExtension");

        Assert.Equal(34, repeated.EncodedByteOffset);
        Assert.Contains("byte 26", repeated.Message);
        Assert.Equal(26, unconsumed.EncodedByteOffset);
    }

    [Fact]
    public void RecognizedLoopExtension_RejectsMissingCountDuplicateCountAndTruncation()
    {
        byte[] header = Encoding.ASCII.GetBytes("NETSCAPE2.0");
        byte[] noCount = PaletteBuilder().Raw(0x21, 0xFF, 11).Raw(header).Raw(0x00).Frame(new byte[] { 0 }).Build();
        GifDecodeError missing = AssertFailure(noCount, GifDecodeFailureKind.MalformedStructureOrImage, "MissingLoopSubBlock");
        Assert.Equal(26, missing.EncodedByteOffset);
        Assert.Contains("NETSCAPE2.0", missing.Message);

        byte[] duplicateSubBlock = PaletteBuilder().Raw(0x21, 0xFF, 11).Raw(header)
            .Raw(3, 1, 0, 0, 3, 1, 0, 0, 0).Frame(new byte[] { 0 }).Build();
        GifDecodeError repeatedSub = AssertFailure(duplicateSubBlock, GifDecodeFailureKind.MalformedStructureOrImage, "DuplicateLoopSubBlock");
        Assert.Contains("more than one loop-count", repeatedSub.Message);

        byte[] duplicateExtension = PaletteBuilder().Loop(1).Loop(2).Frame(new byte[] { 0 }).Build();
        GifDecodeError repeatedExtension = AssertFailure(duplicateExtension, GifDecodeFailureKind.MalformedStructureOrImage, "DuplicateLoopExtension");
        Assert.Contains("second NETSCAPE2.0", repeatedExtension.Message);

        byte[] truncated = PaletteBuilder().Raw(0x21, 0xFF, 11).Raw(header).Raw(3, 1).Build(includeTrailer: false);
        GifDecodeError cut = AssertFailure(truncated, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedLoopExtension");
        Assert.Contains("3 byte(s)", cut.Message);
    }

    [Fact]
    public void ApplicationCommentAndUnknownExtensions_ValidateFramingInsteadOfIgnoringTruncation()
    {
        byte[] badAppHeader = PaletteBuilder().Raw(0x21, 0xFF, 10).Build(includeTrailer: false);
        GifDecodeError appSize = AssertFailure(badAppHeader, GifDecodeFailureKind.MalformedStructureOrImage, "InvalidApplicationExtensionHeaderSize");
        Assert.Equal(27, appSize.EncodedByteOffset);
        Assert.Contains("declares 10", appSize.Message);

        byte[] truncatedApp = PaletteBuilder().Raw(0x21, 0xFF, 11, (byte)'N', (byte)'E', (byte)'T').Build(includeTrailer: false);
        GifDecodeError appId = AssertFailure(truncatedApp, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedApplicationExtensionIdentifier");
        Assert.Equal(28, appId.EncodedByteOffset);

        byte[] truncatedUnknownApp = PaletteBuilder().Raw(0x21, 0xFF, 11).Raw(Encoding.ASCII.GetBytes("SOMETHING01")).Raw(5, 1, 2).Build(includeTrailer: false);
        GifDecodeError appBlocks = AssertFailure(truncatedUnknownApp, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedApplicationExtension");
        Assert.Contains("5 byte(s)", appBlocks.Message);

        byte[] truncatedComment = PaletteBuilder().Raw(0x21, 0xFE, 5, 1, 2).Build(includeTrailer: false);
        GifDecodeError comment = AssertFailure(truncatedComment, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedCommentExtension");
        Assert.Contains("5 byte(s)", comment.Message);

        byte[] truncatedUnknown = PaletteBuilder().Raw(0x21, 0x77, 5, 1).Build(includeTrailer: false);
        GifDecodeError unknown = AssertFailure(truncatedUnknown, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedUnknownExtension");
        Assert.Contains("0x77", unknown.Message);
        Assert.Contains("5 byte(s)", unknown.Message);
    }

    [Fact]
    public void PlainTextExtension_IsAnExplicitUnsupportedFeatureNotMalformedGarbage()
    {
        byte[] gif = PaletteBuilder().Raw(0x21, 0x01, 12, 0, 0, 0, 0, 1, 0, 1, 0, 8, 8, 1, 0).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.UnsupportedFeature, "PlainTextExtensionUnsupported");

        Assert.Equal(26, error.EncodedByteOffset);
        Assert.Contains("Plain Text Extension", error.Message);
    }

    [Fact]
    public void MultipleImages_AreFullyComposedInDisplayOrderInsteadOfTracerUnsupported()
    {
        byte[] gif = PaletteBuilder().Frame(new byte[] { 0 }).Frame(new byte[] { 1 }).Build();

        GifDecodeResult result = GifDecoder.Decode(gif, GenerousLimits());

        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal(2, result.Frames.Count);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, result.Frames[0].CopyRgbaPixels());
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, result.Frames[1].CopyRgbaPixels());
    }

    [Fact]
    public void MissingColorTable_AndEmptyOrOutsideFrameRectangles_AreCompositionFailuresWithDetails()
    {
        byte[] noPalette = Builder(1, 1).Frame(new byte[] { 0 }).Build();
        GifDecodeError missing = AssertFailure(noPalette, GifDecodeFailureKind.DecodeOrCompositionFailed, "MissingColorTable");
        Assert.Equal(0, missing.FrameIndex);
        Assert.Contains("no global colour table", missing.Message);

        byte[] zeroDims = PaletteBuilder(1, 1).Frame(new byte[0], frameWidth: 0, frameHeight: 0).Build();
        GifDecodeError empty = AssertFailure(zeroDims, GifDecodeFailureKind.DecodeOrCompositionFailed, "InvalidFrameDimensions");
        Assert.Contains("0x0", empty.Message);

        byte[] outsideWidth = PaletteBuilder(2, 2).Frame(new byte[9], left: 0, top: 0, frameWidth: 3, frameHeight: 2).Build();
        GifDecodeError wide = AssertFailure(outsideWidth, GifDecodeFailureKind.DecodeOrCompositionFailed, "FrameRectangleOutsideCanvas");
        Assert.Equal(0, wide.FrameIndex);
        Assert.Contains("left=0", wide.Message);
        Assert.Contains("width=3", wide.Message);
        Assert.Contains("2x2", wide.Message);
        Assert.Contains("clipping is not performed", wide.Message);

        byte[] outsideHeight = PaletteBuilder(2, 2).Frame(new byte[9], left: 1, top: 1, frameWidth: 2, frameHeight: 2).Build();
        GifDecodeError tall = AssertFailure(outsideHeight, GifDecodeFailureKind.DecodeOrCompositionFailed, "FrameRectangleOutsideCanvas");
        Assert.Contains("top=1", tall.Message);
        Assert.Contains("height=2", tall.Message);
    }

    [Fact]
    public void PaletteIndexOutsideActiveColorTable_IsNotMaskedOrClipped()
    {
        byte[] gif = PaletteBuilder(2, 1).Frame(new byte[] { 0, 5 }, minimumCodeSize: 3).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "PaletteIndexOutOfRange");

        Assert.Equal(0, error.FrameIndex);
        Assert.Contains("column 1, row 0", error.Message);
        Assert.Contains("index 5", error.Message);
        Assert.Contains("only 4 entries", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(255)]
    public void InvalidLzwMinimumCodeSize_IsMalformedRatherThanClamped(int declaredMinimum)
    {
        byte[] gif = PaletteBuilder(1, 1)
            .Frame(new byte[0], frameWidth: 1, frameHeight: 1, minimumCodeSize: declaredMinimum, rawLzw: new byte[0])
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.MalformedStructureOrImage, "InvalidLzwMinimumCodeSize");

        Assert.Equal(35, error.EncodedByteOffset);
        Assert.Contains("size " + declaredMinimum, error.Message);
        Assert.Contains("no clamping", error.Message);
    }

    private static byte[] RawPixels(int width, int height, int minimumCodeSize, params int[] codes)
    {
        var writer = new GifBitWriter();
        foreach (int code in codes)
            writer.Write(code, minimumCodeSize + 1);
        return PaletteBuilder(width, height)
            .Frame(null, frameWidth: width, frameHeight: height, minimumCodeSize: minimumCodeSize, rawLzw: writer.Finish())
            .Build();
    }

    [Fact]
    public void Lzw_InvalidFirstCode_AndUndefinedCode_HaveConcreteCauseValueAndOffset()
    {
        // min=2, clear=4, EOI=5, next free=6.
        byte[] invalidFirst = RawPixels(1, 1, 2, 4, 6);
        GifDecodeError first = AssertFailure(invalidFirst, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwInvalidFirstCode");
        Assert.Equal(38, first.EncodedByteOffset);
        Assert.Equal(0, first.FrameIndex);
        Assert.Contains("after reset is 6", first.Message);
        Assert.Contains("below clear code 4", first.Message);
        Assert.Equal(6L, first.ObservedValue);
        Assert.Equal(3L, first.AllowedValue);
        Assert.Equal(GifDecodeLimit.None, first.Limit);

        byte[] undefined = RawPixels(2, 1, 2, 4, 0, 7);
        GifDecodeError outOfRange = AssertFailure(undefined, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwCodeOutOfRange");
        Assert.Equal(39, outOfRange.EncodedByteOffset);
        Assert.Contains("undefined LZW code 7", outOfRange.Message);
        Assert.Contains("next dictionary slot is 6", outOfRange.Message);
        Assert.Equal(7L, outOfRange.ObservedValue);
        Assert.Equal(5L, outOfRange.AllowedValue);
    }

    [Fact]
    public void Lzw_StreamEndingBeforeEoi_IsTruncatedNotZeroPadded()
    {
        // Six real bits (clear, literal) and only two padding bits remain; width three cannot fabricate a code.
        var writer = new GifBitWriter();
        writer.Write(4, 3);
        writer.Write(0, 3);
        byte[] gif = PaletteBuilder(1, 1)
            .Frame(null, frameWidth: 1, frameHeight: 1, minimumCodeSize: 2, rawLzw: writer.Finish())
            .Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwTruncatedData");

        Assert.Equal(39, error.EncodedByteOffset);
        Assert.Contains("after 1 of 1 pixel(s)", error.Message);
        Assert.Contains("without an end-of-information code", error.Message);
    }

    [Fact]
    public void Lzw_OutputOverflow_IsRejectedInsteadOfIgnoringExtraPixels()
    {
        byte[] gif = PaletteBuilder(1, 1).Frame(new byte[] { 0, 1 }).Build();

        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwOutputOverflow");

        Assert.Contains("exceeded its expected 1 pixel(s)", error.Message);
        Assert.Contains("palette index 1", error.Message);
        Assert.Equal(36, error.EncodedByteOffset);
        Assert.Equal(0, error.FrameIndex);
    }

    [Fact]
    public void Lzw_TooFewPixelsAtEoi_IsMismatchRatherThanPaddingOrPartialImage()
    {
        byte[] gif = PaletteBuilder(2, 2).Frame(new byte[] { 0, 1, 2 }).Build();
        GifDecodeError error = AssertFailure(gif, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwDecodedPixelCountMismatch");
        Assert.Contains("after 3 pixel(s)", error.Message);
        Assert.Contains("requires exactly 4", error.Message);
        Assert.True(error.EncodedByteOffset.HasValue);

        byte[] onlyEoi = PaletteBuilder(1, 1).Frame(new byte[0]).Build();
        GifDecodeError none = AssertFailure(onlyEoi, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwDecodedPixelCountMismatch");
        Assert.Contains("after 0 pixel(s)", none.Message);
        Assert.Contains("requires exactly 1", none.Message);
    }

    // An actual Pillow-produced GIF87a raster: 1x1, min code size 8, EOI ends
    // five bits into the final LZW data byte. Those five unused bits are zero.
    private const string PillowOnePixelGif =
        "47494638376101000100810000B917160000000000000000002C000000000100010000080400010404003B";

    [Fact]
    public void PillowGif87a_ZeroPaddedFinalLzwByte_IsAcceptedAndDecodesTheExactPixel()
    {
        byte[] bytes = HexBytes(PillowOnePixelGif);
        Assert.Equal(43, bytes.Length);

        GifDecodeResult result = Decode(bytes);

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(1, result.CanvasWidth);
        Assert.Equal(1, result.CanvasHeight);
        GifFrame frame = Assert.Single(result.Frames);
        Assert.Equal(new byte[] { 0xB9, 0x17, 0x16, 0xFF }, frame.CopyRgbaPixels());
        Assert.Equal(GifFrameDelay.Absent, frame.Delay);
        Assert.Equal(GifLoopCount.Absent, result.Repetition);
    }

    [Fact]
    public void PillowGif87a_NonzeroUnusedBitsAfterEoi_AreMalformedRatherThanPadding()
    {
        byte[] bytes = HexBytes(PillowOnePixelGif);
        Assert.Equal(0x04, bytes[40]); // low three bits finish EOI; the upper five are padding
        bytes[40] = 0x0C; // EOI itself is unchanged; the first unused padding bit becomes nonzero

        GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.MalformedStructureOrImage, "LzwNonZeroPaddingBits");

        Assert.Equal(40, error.EncodedByteOffset);
        Assert.Equal(0, error.FrameIndex);
        Assert.Contains("5 unused padding bit(s)", error.Message);
        Assert.Contains("0x01", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);
        Assert.Null(error.ObservedValue);
        Assert.Null(error.AllowedValue);
    }

    [Fact]
    public void PillowGif87a_CompleteExtraBytesInSameSubBlockAfterEoi_AreMalformedEvenWhenZero()
    {
        // The first counterexample: original length 04 -> 06 and two bytes inserted
        // before the terminator. EOI still finishes inside the original final byte.
        byte[] extraNonzero = HexBytes(
            "47494638376101000100810000B917160000000000000000002C000000000100010000080600010404FFFF003B");
        byte[] extraZero = (byte[])extraNonzero.Clone();
        extraZero[41] = 0x00;
        extraZero[42] = 0x00;

        foreach (byte[] bytes in new[] { extraNonzero, extraZero })
        {
            GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.MalformedStructureOrImage, "LzwDataAfterEndCode");
            Assert.Equal(41, error.EncodedByteOffset);
            Assert.Equal(0, error.FrameIndex);
            Assert.Contains("2 complete unread data byte(s)", error.Message);
            Assert.Contains("offset 41", error.Message);
            Assert.Equal(GifDecodeLimit.None, error.Limit);
        }
    }

    [Fact]
    public void PillowGif87a_ExtraSubBlockAfterEoi_IsMalformedRatherThanIgnored()
    {
        // The second counterexample: the original length-04 sub-block is followed
        // by a complete length-02 sub-block containing FF FF before the terminator.
        byte[] bytes = HexBytes(
            "47494638376101000100810000B917160000000000000000002C00000000010001000008040001040402FFFF003B");

        GifDecodeError error = AssertFailure(bytes, GifDecodeFailureKind.MalformedStructureOrImage, "LzwExtraSubBlockAfterEndCode");

        Assert.Equal(41, error.EncodedByteOffset);
        Assert.Equal(0, error.FrameIndex);
        Assert.Contains("another sub-block", error.Message);
        Assert.Contains("0x02", error.Message);
        Assert.Contains("offset 41", error.Message);
        Assert.Equal(GifDecodeLimit.None, error.Limit);

        // Even after the original terminator, a new data sub-block is not legal:
        // outer block framing sees its 0x02 length byte as an unknown introducer.
        byte[] afterTerminator = HexBytes(
            "47494638376101000100810000B917160000000000000000002C0000000001000100000804000104040002FFFF003B");
        GifDecodeError outside = AssertFailure(afterTerminator, GifDecodeFailureKind.MalformedStructureOrImage, "UnknownBlockIntroducer");
        Assert.Equal(42, outside.EncodedByteOffset);
        Assert.Contains("0x02", outside.Message);
    }

    [Fact]
    public void PillowGif87a_TruncationsNearEoi_DoNotUseZeroPaddingOrReturnPartialFrames()
    {
        byte[] valid = HexBytes(PillowOnePixelGif);

        // Well-framed sub-block and terminator, but only three data bytes: the
        // EOI has six of its nine bits and cannot be completed from zero padding.
        byte[] shortenedCodeStream = new byte[42];
        Buffer.BlockCopy(valid, 0, shortenedCodeStream, 0, 40);
        shortenedCodeStream[36] = 3;
        shortenedCodeStream[40] = 0;
        shortenedCodeStream[41] = 0x3B;
        GifDecodeError truncatedCode = AssertFailure(shortenedCodeStream, GifDecodeFailureKind.DecodeOrCompositionFailed, "LzwTruncatedData");
        Assert.Equal(41, truncatedCode.EncodedByteOffset);
        Assert.Contains("after 1 of 1 pixel(s)", truncatedCode.Message);
        Assert.Contains("without an end-of-information code", truncatedCode.Message);

        // All four data bytes remain, but both the required zero sub-block
        // terminator and the trailer are missing.
        byte[] noTerminator = new byte[41];
        Buffer.BlockCopy(valid, 0, noTerminator, 0, noTerminator.Length);
        GifDecodeError missingTerminator = AssertFailure(noTerminator, GifDecodeFailureKind.MalformedStructureOrImage, "TruncatedImageData");
        Assert.Equal(41, missingTerminator.EncodedByteOffset);

        // Image data is complete and terminated, but there is no GIF trailer.
        byte[] noTrailer = new byte[42];
        Buffer.BlockCopy(valid, 0, noTrailer, 0, noTrailer.Length);
        GifDecodeError missingTrailer = AssertFailure(noTrailer, GifDecodeFailureKind.MalformedStructureOrImage, "MissingTrailer");
        Assert.Equal(42, missingTrailer.EncodedByteOffset);
    }

    [Fact]
    public void EveryProperPrefix_ProducesStructuredFailureWithoutPartialFramesOrEscape()
    {
        byte[] complete = PaletteBuilder(3, 2).Loop(3).GraphicControl(7, transparentIndex: 1).Frame(new byte[] { 0, 1, 2, 1, 3, 0 }).Build();
        for (int length = 0; length < complete.Length; length++)
        {
            byte[] prefix = new byte[length];
            Buffer.BlockCopy(complete, 0, prefix, 0, length);

            GifDecodeResult result = GifDecoder.Decode(prefix, GenerousLimits());

            Assert.False(result.IsSuccess, "Prefix length " + length + " unexpectedly decoded.");
            Assert.NotNull(result.Error);
            Assert.NotEqual(GifDecodeFailureKind.BudgetExceeded, result.Error.Kind);
            Assert.Empty(result.Frames);
            Assert.Equal(0, result.CanvasWidth);
            Assert.Equal(0, result.CanvasHeight);
            Assert.False(string.IsNullOrEmpty(result.Error.Cause));
            Assert.False(string.IsNullOrEmpty(result.Error.Message));
        }
    }
}
