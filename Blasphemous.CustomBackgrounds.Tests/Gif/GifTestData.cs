using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.Text;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Small GIF byte fixtures constructed by tests, plus a separate suite of committed
/// binary GIFs with recorded provenance. The pure decoder receives byte arrays in both
/// cases; decoding never invokes a native image library, production encoder or network.
/// </summary>
internal static partial class GifTestData
{
    internal static readonly byte[][] RgbPalette =
    {
        new byte[] { 255, 0, 0 },
        new byte[] { 0, 255, 0 },
        new byte[] { 0, 0, 255 },
        new byte[] { 255, 255, 255 }
    };

    internal static GifDecodeLimits GenerousLimits(
        int width = 512,
        int height = 512,
        int frames = 16,
        long encoded = 1024 * 1024,
        long decoded = 16L * 1024 * 1024)
    {
        return new GifDecodeLimits(width, height, frames, encoded, decoded);
    }

    internal static GifBuilder Builder(int width, int height, bool gif89 = true)
    {
        return new GifBuilder(width, height, gif89 ? "GIF89a" : "GIF87a");
    }

    internal static GifDecodeResult Decode(byte[] bytes)
    {
        return GifDecoder.Decode(bytes, GenerousLimits());
    }

    internal static GifDecodeError AssertFailure(byte[] bytes, GifDecodeFailureKind kind, string cause, GifDecodeLimits? limits = null)
    {
        GifDecodeResult result = limits == null ? Decode(bytes) : GifDecoder.Decode(bytes, limits);
        Xunit.Assert.False(result.IsSuccess, "Expected a structured failure [" + cause + "].");
        Xunit.Assert.NotNull(result.Error);
        Xunit.Assert.Equal(kind, result.Error.Kind);
        Xunit.Assert.Equal(cause, result.Error.Cause);
        Xunit.Assert.Equal(0, result.CanvasWidth);
        Xunit.Assert.Equal(0, result.CanvasHeight);
        Xunit.Assert.Empty(result.Frames);
        Xunit.Assert.False(result.Repetition.IsPresent);
        Xunit.Assert.False(string.IsNullOrWhiteSpace(result.Error.Message));
        return result.Error;
    }

    internal static byte[] Pixels(params int[] rgba)
    {
        byte[] bytes = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i++)
            bytes[i] = checked((byte)rgba[i]);
        return bytes;
    }

    /// <summary>
    /// Reviewable full-canvas RGBA expectation. Each character is one top-down pixel:
    /// R/G/B/W are opaque primary RGB-palette entries and Y/C/M/K are opaque
    /// yellow/cyan/magenta/black local-palette entries. '.' is transparent black
    /// (RGBA 0,0,0,0), including untouched initial canvas, transparent raw indices
    /// and cleared disposal rectangles. Transparent pixels retain no RGB colour.
    /// </summary>
    internal static byte[] Rgba(params string[] rows)
    {
        var pixels = new List<byte>();
        foreach (string row in rows)
        {
            foreach (char symbol in row)
            {
                switch (symbol)
                {
                    case 'R': pixels.AddRange(new byte[] { 255, 0, 0, 255 }); break;
                    case 'G': pixels.AddRange(new byte[] { 0, 255, 0, 255 }); break;
                    case 'B': pixels.AddRange(new byte[] { 0, 0, 255, 255 }); break;
                    case 'W': pixels.AddRange(new byte[] { 255, 255, 255, 255 }); break;
                    case 'Y': pixels.AddRange(new byte[] { 255, 255, 0, 255 }); break;
                    case 'C': pixels.AddRange(new byte[] { 0, 255, 255, 255 }); break;
                    case 'M': pixels.AddRange(new byte[] { 255, 0, 255, 255 }); break;
                    case 'K': pixels.AddRange(new byte[] { 0, 0, 0, 255 }); break;
                    case '.': pixels.AddRange(new byte[] { 0, 0, 0, 0 }); break;
                    default: throw new ArgumentException("Unknown RGBA expectation symbol: " + symbol);
                }
            }
        }
        return pixels.ToArray();
    }

    internal static byte[] HexBytes(string hex)
    {
        if (string.IsNullOrEmpty(hex) || (hex.Length & 1) != 0)
            throw new ArgumentException("A fixture hex string must contain whole bytes.", nameof(hex));
        byte[] bytes = new byte[hex.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        return bytes;
    }
}

/// <summary>Minimal structural GIF writer used solely to make deterministic boundary fixtures.</summary>
internal sealed class GifBuilder
{
    private readonly List<byte> body = new List<byte>();
    private readonly int width;
    private readonly int height;
    private readonly string signature;
    private byte[]? globalPalette;

    internal GifBuilder(int width, int height, string signature)
    {
        this.width = width;
        this.height = height;
        this.signature = signature;
    }

    internal GifBuilder GlobalPalette(byte[][] colors)
    {
        globalPalette = PaletteBytes(colors, out _);
        return this;
    }

    internal GifBuilder GraphicControl(int delayCentiseconds, int? transparentIndex = null, int disposal = 0)
    {
        if (delayCentiseconds < 0 || delayCentiseconds > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(delayCentiseconds));
        AddGraphicControl(delayCentiseconds, transparentIndex, disposal);
        return this;
    }

    internal GifBuilder Loop(int count, string identifier = "NETSCAPE2.0")
    {
        if (count < 0 || count > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(count));
        byte[] ascii = Encoding.ASCII.GetBytes(identifier);
        body.Add(0x21);
        body.Add(0xFF);
        body.Add(11);
        body.AddRange(ascii);
        body.Add(3);
        body.Add(1);
        body.Add((byte)(count & 0xFF));
        body.Add((byte)(count >> 8));
        body.Add(0);
        return this;
    }

    internal GifBuilder Raw(params byte[] bytes)
    {
        body.AddRange(bytes);
        return this;
    }

    internal GifBuilder Frame(
        byte[]? paletteIndices,
        int left = 0,
        int top = 0,
        int? frameWidth = null,
        int? frameHeight = null,
        bool interlaced = false,
        bool localPalette = false,
        int minimumCodeSize = 2,
        bool includeEndCode = true,
        byte[][]? localColors = null,
        byte[]? rawLzw = null)
    {
        int frameW = frameWidth ?? width;
        int frameH = frameHeight ?? height;
        int localBits = 0;
        byte[]? local = localPalette ? PaletteBytes(localColors ?? GifTestData.RgbPalette, out localBits) : null;
        body.Add(0x2C);
        AddUInt16(body, left);
        AddUInt16(body, top);
        AddUInt16(body, frameW);
        AddUInt16(body, frameH);
        int packed = localPalette ? 0x80 | localBits : 0;
        if (interlaced)
            packed |= 0x40;
        body.Add((byte)packed);
        if (localPalette)
            body.AddRange(local!);
        body.Add((byte)minimumCodeSize);
        byte[] compressed = rawLzw ?? GifTestData.LzwEncode(paletteIndices!, minimumCodeSize, includeEndCode);
        int offset = 0;
        while (offset < compressed.Length)
        {
            int count = Math.Min(255, compressed.Length - offset);
            body.Add((byte)count);
            for (int i = 0; i < count; i++)
                body.Add(compressed[offset + i]);
            offset += count;
        }
        body.Add(0);
        return this;
    }

    internal byte[] Build(bool includeTrailer = true)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes(signature));
        AddUInt16(bytes, width);
        AddUInt16(bytes, height);
        if (globalPalette == null)
        {
            bytes.Add(0x70);
        }
        else
        {
            int entries = globalPalette.Length / 3;
            int bits = 0;
            while ((1 << bits) < entries)
                bits++;
            bytes.Add((byte)(0x80 | 0x70 | (bits - 1)));
        }
        bytes.Add(0x01); // background colour index (ignored for the initial transparent canvas)
        bytes.Add(0x00); // pixel aspect ratio
        if (globalPalette != null)
            bytes.AddRange(globalPalette);
        bytes.AddRange(body);
        if (includeTrailer)
            bytes.Add(0x3B);
        return bytes.ToArray();
    }

    private static byte[] PaletteBytes(byte[][] colors, out int packedBits)
    {
        if (colors == null || colors.Length < 2 || colors.Length > 256 || (colors.Length & (colors.Length - 1)) != 0)
            throw new ArgumentException("A GIF colour table needs a power-of-two count from 2 through 256.", nameof(colors));
        var result = new List<byte>();
        foreach (byte[] color in colors)
        {
            if (color == null || color.Length != 3)
                throw new ArgumentException("Each palette colour is exactly three RGB bytes.", nameof(colors));
            result.AddRange(color);
        }
        int bits = 0;
        while ((1 << bits) < colors.Length)
            bits++;
        packedBits = bits - 1;
        return result.ToArray();
    }

    private void AddGraphicControl(int delayCentiseconds, int? transparentIndex, int disposal)
    {
        byte[] block =
        {
            0x21, 0xF9, 0x04,
            (byte)((disposal << 2) | (transparentIndex.HasValue ? 1 : 0)),
            (byte)(delayCentiseconds & 0xFF), (byte)(delayCentiseconds >> 8),
            (byte)(transparentIndex ?? 0), 0x00
        };
        body.AddRange(block);
    }

    private static void AddUInt16(List<byte> destination, int value)
    {
        if (value < 0 || value > ushort.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(value));
        destination.Add((byte)(value & 0xFF));
        destination.Add((byte)(value >> 8));
    }
}

internal static partial class GifTestData
{
    /// <summary>Real GIF LZW coding with clear/EOI codes, variable code width and dictionary growth.</summary>
    internal static byte[] LzwEncode(byte[] indices, int minimumCodeSize, bool includeEndCode = true)
    {
        if (minimumCodeSize < 2 || minimumCodeSize > 8)
            throw new ArgumentOutOfRangeException(nameof(minimumCodeSize));
        if (indices == null)
            throw new ArgumentNullException(nameof(indices));

        int clear = 1 << minimumCodeSize;
        int end = clear + 1;
        var dictionary = new Dictionary<int, int>();
        int nextCode = end + 1;
        int codeSize = minimumCodeSize + 1;
        var writer = new GifBitWriter();
        writer.Write(clear, codeSize);
        if (indices.Length == 0)
        {
            if (includeEndCode)
                writer.Write(end, codeSize);
            return writer.Finish();
        }

        int prefix = indices[0];
        for (int i = 1; i < indices.Length; i++)
        {
            int suffix = indices[i];
            int key = (prefix << 8) | suffix;
            if (dictionary.TryGetValue(key, out int found))
            {
                prefix = found;
                continue;
            }

            writer.Write(prefix, codeSize);
            if (nextCode < 4096)
            {
                dictionary.Add(key, nextCode++);
                // The encoder's dictionary is one entry ahead of the decoder's: the
                // decoder only learns entry N when it receives the following code.
                // Widen after emitting a code after the decoder has widened, not before.
                if (nextCode > (1 << codeSize) && codeSize < 12)
                    codeSize++;
            }
            prefix = suffix;
        }
        writer.Write(prefix, codeSize);
        if (includeEndCode)
            writer.Write(end, codeSize);
        return writer.Finish();
    }
}

internal sealed class GifBitWriter
{
    private readonly List<byte> bytes = new List<byte>();
    private int accumulator;
    private int bitCount;

    internal void Write(int code, int width)
    {
        accumulator |= code << bitCount;
        bitCount += width;
        while (bitCount >= 8)
        {
            bytes.Add((byte)(accumulator & 0xFF));
            accumulator >>= 8;
            bitCount -= 8;
        }
    }

    internal byte[] Finish()
    {
        if (bitCount > 0)
        {
            bytes.Add((byte)(accumulator & 0xFF));
            accumulator = 0;
            bitCount = 0;
        }
        return bytes.ToArray();
    }
}
