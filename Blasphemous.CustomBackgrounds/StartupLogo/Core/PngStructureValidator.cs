using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Dimensions read from a structurally complete PNG header.</summary>
public sealed class PngHeader
{
    internal PngHeader(int width, int height, int bitDepth, int colorType)
    {
        Width = width;
        Height = height;
        BitDepth = bitDepth;
        ColorType = colorType;
    }

    /// <summary>Image width in pixels.</summary>
    public int Width { get; }

    /// <summary>Image height in pixels.</summary>
    public int Height { get; }

    /// <summary>PNG sample depth.</summary>
    public int BitDepth { get; }

    /// <summary>PNG color type.</summary>
    public int ColorType { get; }
}

/// <summary>
/// Pure structural PNG validation performed before expensive Unity decoding. It checks the signature,
/// chunk boundaries and CRCs, header fields, required image data and the terminal IEND with no trailing bytes.
/// </summary>
public static class PngStructureValidator
{
    /// <summary>Maximum RGBA32 pixel allocation permitted for one decoded startup logo (64 MiB).</summary>
    public const long MaximumDecodedRgbaBytes = 64L * 1024 * 1024;

    private const int MaxDimension = 16384;
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Validates one complete PNG byte sequence and returns its header when structurally valid.</summary>
    public static bool Validate(byte[] data, out PngHeader header, out string reason)
    {
        header = null;
        reason = null;
        if (data == null || data.Length < 8)
        {
            reason = "the file is too short to be a PNG";
            return false;
        }

        for (int i = 0; i < Signature.Length; i++)
        {
            if (data[i] != Signature[i])
            {
                reason = "the PNG signature is invalid";
                return false;
            }
        }

        int offset = 8;
        bool sawHeader = false;
        bool sawPalette = false;
        bool sawData = false;
        bool imageDataClosed = false;
        bool dataEnded = false;
        int width = 0;
        int height = 0;
        int bitDepth = 0;
        int colorType = 0;
        while (offset < data.Length)
        {
            if (dataEnded)
            {
                reason = "bytes follow the PNG IEND chunk";
                return false;
            }

            if (data.Length - offset < 12)
            {
                reason = "a PNG chunk is truncated";
                return false;
            }

            uint length = ReadUInt32(data, offset);
            if (length > 0x7fffffffu || length > (uint)(data.Length - offset - 12))
            {
                reason = "a PNG chunk length exceeds the remaining file";
                return false;
            }

            int dataOffset = offset + 8;
            int chunkLength = (int)length;
            string type = ReadType(data, offset + 4);
            if (type == null)
            {
                reason = "a PNG chunk type is not ASCII";
                return false;
            }

            uint storedCrc = ReadUInt32(data, dataOffset + chunkLength);
            uint actualCrc = Crc(data, offset + 4, chunkLength + 4);
            if (storedCrc != actualCrc)
            {
                reason = "PNG chunk " + type + " has an invalid CRC";
                return false;
            }

            if (!sawHeader && type != "IHDR")
            {
                reason = "IHDR is not the first PNG chunk";
                return false;
            }

            if (IsCritical(type) && type != "IHDR" && type != "PLTE" && type != "IDAT" && type != "IEND")
            {
                reason = "unsupported critical PNG chunk " + type;
                return false;
            }

            if (type == "IHDR")
            {
                if (sawHeader || chunkLength != 13)
                {
                    reason = "the PNG contains a duplicate or malformed IHDR";
                    return false;
                }

                uint rawWidth = ReadUInt32(data, dataOffset);
                uint rawHeight = ReadUInt32(data, dataOffset + 4);
                if (rawWidth == 0 || rawHeight == 0 || rawWidth > MaxDimension || rawHeight > MaxDimension)
                {
                    reason = "PNG dimensions are zero, too large or unsupported";
                    return false;
                }

                if ((long)rawWidth * rawHeight * 4L > MaximumDecodedRgbaBytes)
                {
                    reason = "PNG dimensions exceed the decoded RGBA memory budget";
                    return false;
                }

                width = (int)rawWidth;
                height = (int)rawHeight;
                bitDepth = data[dataOffset + 8];
                colorType = data[dataOffset + 9];
                if (!IsValidDepth(colorType, bitDepth)
                    || data[dataOffset + 10] != 0
                    || data[dataOffset + 11] != 0
                    || (data[dataOffset + 12] != 0 && data[dataOffset + 12] != 1))
                {
                    reason = "the PNG IHDR uses invalid depth, color, compression, filter or interlace fields";
                    return false;
                }

                sawHeader = true;
            }
            else if (type == "PLTE")
            {
                if (sawPalette || sawData || chunkLength == 0 || chunkLength % 3 != 0 || chunkLength > 768)
                {
                    reason = "the PNG palette chunk is misplaced or malformed";
                    return false;
                }

                sawPalette = true;
            }
            else if (type == "IDAT")
            {
                if (dataEnded || imageDataClosed || chunkLength == 0)
                {
                    reason = "the PNG contains an empty or misplaced IDAT chunk";
                    return false;
                }

                if (colorType == 3 && !sawPalette)
                {
                    reason = "the indexed PNG has no palette before its image data";
                    return false;
                }

                sawData = true;
            }
            else
            {
                if (sawData)
                {
                    imageDataClosed = true;
                }
            }

            if (type == "IEND")
            {
                if (chunkLength != 0 || !sawData)
                {
                    reason = "the PNG IEND is malformed or precedes image data";
                    return false;
                }

                dataEnded = true;
            }

            offset = dataOffset + chunkLength + 4;
        }

        if (!sawHeader || offset != data.Length || !dataEnded)
        {
            reason = "the PNG is missing a complete terminal IEND chunk";
            return false;
        }

        header = new PngHeader(width, height, bitDepth, colorType);
        return true;
    }

    private static bool IsValidDepth(int colorType, int depth)
    {
        switch (colorType)
        {
            case 0:
                return depth == 1 || depth == 2 || depth == 4 || depth == 8 || depth == 16;
            case 2:
            case 4:
            case 6:
                return depth == 8 || depth == 16;
            case 3:
                return depth == 1 || depth == 2 || depth == 4 || depth == 8;
            default:
                return false;
        }
    }

    private static bool IsCritical(string type)
    {
        return (type[0] & 32) == 0;
    }

    private static string ReadType(byte[] data, int offset)
    {
        char[] chars = new char[4];
        for (int i = 0; i < 4; i++)
        {
            byte value = data[offset + i];
            if (!((value >= 65 && value <= 90) || (value >= 97 && value <= 122)))
            {
                return null;
            }

            chars[i] = (char)value;
        }

        return new string(chars);
    }

    private static uint ReadUInt32(byte[] data, int offset)
    {
        return ((uint)data[offset] << 24)
            | ((uint)data[offset + 1] << 16)
            | ((uint)data[offset + 2] << 8)
            | data[offset + 3];
    }

    private static uint Crc(byte[] data, int offset, int count)
    {
        uint crc = 0xffffffffu;
        for (int i = 0; i < count; i++)
        {
            crc = CrcTable[(crc ^ data[offset + i]) & 0xffu] ^ (crc >> 8);
        }

        return crc ^ 0xffffffffu;
    }

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < table.Length; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1u) != 0 ? 0xedb88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
