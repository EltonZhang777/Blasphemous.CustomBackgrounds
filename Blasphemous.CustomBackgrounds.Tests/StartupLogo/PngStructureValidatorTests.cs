using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class PngStructureValidatorTests
{
    [Fact]
    public void CompletePng_WithRequiredChunks_IsAcceptedAndReportsHeader()
    {
        byte[] png = BuildPng(320, 180);

        bool valid = PngStructureValidator.Validate(png, out PngHeader? header, out string? reason);

        Assert.True(valid, reason);
        Assert.Null(reason);
        Assert.Equal(320, header!.Width);
        Assert.Equal(180, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);
    }

    [Fact]
    public void AncillaryChunksBeforeAndAfterImageData_AreAllowed()
    {
        byte[] png = BuildPng(16, 8, ("tEXt", new byte[] { 1, 2 }), ("tIME", new byte[] { 3, 4 }));
        byte[] withTrailingAncillary = InsertChunkAfterData(png, "tEXt", new byte[] { 5 });

        Assert.True(PngStructureValidator.Validate(withTrailingAncillary, out PngHeader? header, out string? reason), reason);
        Assert.Equal(16, header!.Width);
    }

    [Fact]
    public void IndexedPng_WithPaletteBeforeData_IsAccepted()
    {
        byte[] png = BuildPng(
            4,
            4,
            bitDepth: 8,
            colorType: 3,
            extraBeforeData: new[] { ("PLTE", new byte[] { 0, 0, 0, 255, 255, 255 }) });

        Assert.True(PngStructureValidator.Validate(png, out _, out string? reason), reason);
    }

    [Fact]
    public void IndexedPng_WithoutPalette_IsRejected()
    {
        byte[] png = BuildPng(4, 4, bitDepth: 8, colorType: 3);

        Assert.False(PngStructureValidator.Validate(png, out PngHeader? header, out string? reason));
        Assert.Null(header);
        Assert.Contains("palette", reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3 })]
    public void MissingOrEmptyInput_IsRejected(byte[]? input)
    {
        Assert.False(PngStructureValidator.Validate(input!, out PngHeader? header, out string? reason));
        Assert.Null(header);
        Assert.NotNull(reason);
    }

    [Fact]
    public void InvalidSignature_IsRejected()
    {
        byte[] png = BuildPng(2, 2);
        png[1] = 1;

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("signature", reason);
    }

    [Fact]
    public void CorruptChunkCrc_IsRejectedBeforeAnyDecode()
    {
        byte[] png = BuildPng(2, 2);
        int crcByte = 8 + 8 + 13;
        png[crcByte] ^= 0x5a;

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("CRC", reason);
    }

    [Fact]
    public void TruncatedIdat_IsRejected()
    {
        byte[] png = BuildPng(2, 2);
        byte[] truncated = png.Take(png.Length - 20).ToArray();

        Assert.False(PngStructureValidator.Validate(truncated, out _, out string? reason));
        Assert.NotNull(reason);
    }

    [Fact]
    public void MissingIend_IsRejected()
    {
        byte[] png = BuildPng(2, 2);
        byte[] withoutEnd = png.Take(png.Length - 12).ToArray();

        Assert.False(PngStructureValidator.Validate(withoutEnd, out _, out string? reason));
        Assert.Contains("IEND", reason);
    }

    [Fact]
    public void TrailingBytesAfterIend_AreRejected()
    {
        byte[] png = BuildPng(2, 2).Concat(new byte[] { 0 }).ToArray();

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("follow", reason);
    }

    [Fact]
    public void MissingImageData_IsRejected()
    {
        byte[] png = Signature
            .Concat(Chunk("IHDR", Header(2, 2)))
            .Concat(Chunk("IEND", new byte[] { }))
            .ToArray();

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("IEND", reason);
    }

    [Fact]
    public void DuplicateHeader_IsRejected()
    {
        byte[] png = BuildPng(2, 2, extraBeforeData: new[] { ("IHDR", Header(2, 2)) });

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("IHDR", reason);
    }

    [Fact]
    public void UnknownCriticalChunk_IsRejected()
    {
        byte[] png = BuildPng(2, 2, extraBeforeData: new[] { ("ABCD", new byte[] { 1 }) });

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("critical", reason);
    }

    [Theory]
    [InlineData(0u, 2u)]
    [InlineData(2u, 0u)]
    [InlineData((uint)int.MaxValue, 2u)]
    [InlineData(16385u, 2u)]
    [InlineData(2u, 16385u)]
    public void ZeroOrExcessiveDimensions_AreRejected(uint width, uint height)
    {
        byte[] png = BuildRawPng(width, height, new[] { Chunk("IHDR", Header(width, height)) }, new byte[] { });

        Assert.False(PngStructureValidator.Validate(png, out PngHeader? header, out string? reason));
        Assert.Null(header);
        Assert.Contains("dimensions", reason);
    }

    [Theory]
    [InlineData(3840u, 2160u)]
    [InlineData(4096u, 4096u)]
    public void CommonAndBudgetBoundaryDimensions_AreAcceptedBeforeDecode(uint width, uint height)
    {
        Assert.Equal(64L * 1024 * 1024, PngStructureValidator.MaximumDecodedRgbaBytes);

        byte[] png = BuildRawPng(width, height, new[] { Chunk("IHDR", Header(width, height)) }, new byte[] { });

        Assert.True(PngStructureValidator.Validate(png, out PngHeader? header, out string? reason), reason);
        Assert.Equal((int)width, header!.Width);
        Assert.Equal((int)height, header.Height);
    }

    [Theory]
    [InlineData(4097u, 4096u)]
    [InlineData(8192u, 4096u)]
    [InlineData(7680u, 4320u)]
    public void DimensionsExceedingDecodedRgbaBudget_AreRejectedBeforeDecode(uint width, uint height)
    {
        byte[] png = BuildRawPng(width, height, new[] { Chunk("IHDR", Header(width, height)) }, new byte[] { });

        Assert.False(PngStructureValidator.Validate(png, out PngHeader? header, out string? reason));
        Assert.Null(header);
        Assert.Contains("decoded RGBA memory budget", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, 8)]
    [InlineData(6, 4)]
    [InlineData(2, 4)]
    [InlineData(3, 16)]
    [InlineData(4, 4)]
    [InlineData(0, 3)]
    [InlineData(0, 32)]
    public void InvalidColorTypeOrDepth_IsRejected(int colorType, int bitDepth)
    {
        byte[] png = BuildPng(2, 2, bitDepth: bitDepth, colorType: colorType);

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("IHDR", reason);
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 0)]
    [InlineData(0, 0, 2)]
    public void InvalidCompressionFilterOrInterlace_IsRejected(int compression, int filter, int interlace)
    {
        byte[] header = Header(2, 2);
        header[10] = (byte)compression;
        header[11] = (byte)filter;
        header[12] = (byte)interlace;
        byte[] png = BuildRawPng(2, 2, new[] { Chunk("IHDR", header) }, new byte[] { });

        Assert.False(PngStructureValidator.Validate(png, out _, out string? reason));
        Assert.Contains("IHDR", reason);
    }

    [Theory]
    [InlineData(1)]
    public void InterlacedValidHeader_IsAccepted(int interlace)
    {
        byte[] header = Header(2, 2, bitDepth: 8, colorType: 0);
        header[12] = (byte)interlace;
        byte[] png = BuildRawPng(2, 2, new[] { Chunk("IHDR", header) }, new byte[] { });

        Assert.True(PngStructureValidator.Validate(png, out _, out string? reason), reason);
    }

    [Fact]
    public void NonConsecutiveImageData_AndDuplicateIend_AreRejected()
    {
        byte[] png = BuildPng(2, 2);
        byte[] interrupted = InsertChunkAfterData(png, "tEXt", new byte[] { 1 });
        int iendStart = interrupted.Length - 12;
        byte[] nonConsecutive = interrupted.Take(iendStart)
            .Concat(Chunk("IDAT", new byte[] { 7 }))
            .Concat(interrupted.Skip(iendStart))
            .ToArray();
        byte[] duplicateIend = png.Concat(png.Skip(png.Length - 12)).ToArray();

        Assert.False(PngStructureValidator.Validate(nonConsecutive, out _, out string? reason));
        Assert.Contains("IDAT", reason);
        Assert.False(PngStructureValidator.Validate(duplicateIend, out _, out _));
    }

    [Fact]
    public void FirstChunkNotIhdr_AndInvalidChunkType_AreRejected()
    {
        byte[] png = BuildPng(2, 2);
        byte[] reordered = Signature.Concat(Chunk("tEXt", new byte[] { 1 })).Concat(png.Skip(8)).ToArray();
        byte[] invalidType = BuildPng(2, 2, extraBeforeData: new[] { ("ab1d", new byte[] { 1 }) });

        Assert.False(PngStructureValidator.Validate(reordered, out _, out string? reason));
        Assert.Contains("IHDR", reason);
        Assert.False(PngStructureValidator.Validate(invalidType, out _, out _));
    }

    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    private static byte[] Header(
        uint width,
        uint height,
        int bitDepth = 8,
        int colorType = 6,
        int compression = 0,
        int filter = 0,
        int interlace = 0)
    {
        byte[] header = new byte[13];
        WriteUInt32(header, 0, width);
        WriteUInt32(header, 4, height);
        header[8] = (byte)bitDepth;
        header[9] = (byte)colorType;
        header[10] = (byte)compression;
        header[11] = (byte)filter;
        header[12] = (byte)interlace;
        return header;
    }

    private static byte[] BuildPng(
        uint width,
        uint height,
        params (string Type, byte[] Data)[] extraBeforeData)
    {
        return BuildPng(width, height, 8, 6, extraBeforeData);
    }

    private static byte[] BuildPng(
        uint width,
        uint height,
        int bitDepth,
        int colorType,
        params (string Type, byte[] Data)[] extraBeforeData)
    {
        byte[] header = Header(width, height, bitDepth, colorType);
        return BuildRawPng(width, height, new[] { Chunk("IHDR", header) }.Concat(
            extraBeforeData.Select(c => Chunk(c.Type, c.Data))).ToArray(), new byte[] { });
    }

    private static byte[] BuildRawPng(uint width, uint height, byte[][] beforeData, byte[] afterData)
    {
        List<byte> chunks = new();
        chunks.AddRange(Signature);
        foreach (byte[] chunk in beforeData)
        {
            chunks.AddRange(chunk);
        }

        chunks.AddRange(Chunk("IDAT", new byte[] { 120, 156, 3, 0, 0, 0, 0, 1 }));
        chunks.AddRange(afterData);
        chunks.AddRange(Chunk("IEND", new byte[] { }));
        return chunks.ToArray();
    }

    private static byte[] InsertChunkAfterData(byte[] png, string type, byte[] data)
    {
        int iendStart = png.Length - 12;
        return png.Take(iendStart).Concat(Chunk(type, data)).Concat(png.Skip(iendStart)).ToArray();
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        byte[] result = new byte[12 + data.Length];
        WriteUInt32(result, 0, (uint)data.Length);
        for (int i = 0; i < 4; i++)
        {
            result[4 + i] = (byte)type[i];
        }

        Array.Copy(data, 0, result, 8, data.Length);
        WriteUInt32(result, 8 + data.Length, Crc(result, 4, data.Length + 4));
        return result;
    }

    private static void WriteUInt32(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }

    private static uint Crc(byte[] data, int offset, int count)
    {
        uint crc = 0xffffffffu;
        for (int i = 0; i < count; i++)
        {
            crc ^= data[offset + i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xffffffffu;
    }
}
