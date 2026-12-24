using System;
using System.Linq;
using Blasphemous.CustomBackgrounds.Music.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class MusicMediaValidatorTests
{
    [Theory]
    [InlineData(8, 1)]
    [InlineData(16, 1)]
    [InlineData(16, 2)]
    [InlineData(24, 1)]
    [InlineData(24, 2)]
    [InlineData(32, 2)]
    public void Wav_AcceptsUncompressedIntegerLinearPcm(int bits, short channels)
    {
        byte[] bytes = MusicTestData.PcmWav(new short[80], 8000, channels, (short)bits);
        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Wav, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(MusicFileFormat.Wav, info.Format);
        Assert.Equal(bits, info.BitsPerSample);
        Assert.Equal(channels, info.Channels);
        Assert.Equal(8000, info.SampleRate);
        Assert.Equal(80, info.FrameCount);
        Assert.Equal(0.01, info.DurationSeconds, 10);
        Assert.Null(error);
    }

    private static byte[] Riff(params byte[][] chunks)
    {
        int size = 12 + chunks.Sum(chunk => chunk.Length);
        byte[] result = new byte[size];
        MusicTestData.WriteAscii(result, 0, "RIFF");
        MusicTestData.WriteU32(result, 4, (uint)(size - 8));
        MusicTestData.WriteAscii(result, 8, "WAVE");
        int offset = 12;
        foreach (byte[] chunk in chunks)
        {
            Buffer.BlockCopy(chunk, 0, result, offset, chunk.Length);
            offset += chunk.Length;
        }

        return result;
    }

    private static byte[] Chunk(string id, byte[] payload, bool pad = true)
    {
        byte[] result = new byte[8 + payload.Length + (pad && (payload.Length & 1) != 0 ? 1 : 0)];
        MusicTestData.WriteAscii(result, 0, id);
        MusicTestData.WriteU32(result, 4, (uint)payload.Length);
        Buffer.BlockCopy(payload, 0, result, 8, payload.Length);
        return result;
    }

    private static byte[] Fmt(byte[] wav)
    {
        byte[] payload = new byte[16];
        Buffer.BlockCopy(wav, 20, payload, 0, 16);
        return payload;
    }

    [Fact]
    public void Wav_AcceptsOtherChunksAndOddChunkAlignmentPad()
    {
        byte[] source = MusicTestData.PcmWav(new short[4], 8000, 1, 16);
        byte[] bytes = Riff(Chunk("LIST", new byte[] { 1, 2, 3 }), Chunk("fmt ", Fmt(source)), Chunk("data", source.Skip(44).ToArray()));
        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Wav, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(4, info.FrameCount);
    }

    [Fact]
    public void Wav_AcceptsValidDataChunkBeforeFmt()
    {
        byte[] source = MusicTestData.PcmWav(new short[4], 8000, 1, 16);
        byte[] bytes = Riff(Chunk("data", source.Skip(44).ToArray()), Chunk("fmt ", Fmt(source)));
        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Wav, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(4, info.FrameCount);
    }

    public static TheoryData<string> BadWavCases => new TheoryData<string>
    {
        "empty", "short", "random", "mp3-renamed", "float-tag3", "adpcm-tag2", "compressed-tag85", "missing-data",
        "duplicate-data", "empty-data", "partial-frame", "missing-fmt", "duplicate-fmt", "short-fmt", "zero-channels",
        "zero-rate", "weird-bits", "bad-block-align", "bad-byte-rate", "extensible-cb", "fmt17-truncated-extension", "fmt18-trailing",
        "riff-short", "riff-long", "chunk-overrun", "odd-chunk-no-pad",
    };

    [Fact]
    public void Wav_AcceptsPcmfmtWithZeroLengthExtension()
    {
        byte[] source = MusicTestData.PcmWav(new short[4], 8000, 1, 16);
        byte[] fmt = Fmt(source).Concat(new byte[] { 0, 0 }).ToArray();
        byte[] bytes = Riff(Chunk("fmt ", fmt), Chunk("data", source.Skip(44).ToArray()));
        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Wav, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(4, info.FrameCount);
    }

    [Theory]
    [MemberData(nameof(BadWavCases))]
    public void Wav_RejectsMalformedOrUnsupported(string kind)
    {
        byte[] bytes = MakeBadWav(kind);
        bool accepted = MusicMediaValidator.TryValidate(MusicFileFormat.Wav, bytes, out MusicMediaInfo? info, out string? error);
        Assert.False(accepted, kind + " unexpectedly accepted");
        Assert.Null(info);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    private static byte[] MakeBadWav(string kind)
    {
        byte[] source = MusicTestData.PcmWav(new short[40], 8000, 1, 16);
        byte[] fmt = Fmt(source);
        byte[] data = source.Skip(44).ToArray();
        switch (kind)
        {
            case "empty": return Array.Empty<byte>();
            case "short": return new byte[12];
            case "random": return new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 };
            case "mp3-renamed": return MusicTestData.Mp3(2);
            case "float-tag3": MusicTestData.WriteU16(fmt, 0, 3); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "adpcm-tag2": MusicTestData.WriteU16(fmt, 0, 2); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "compressed-tag85": MusicTestData.WriteU16(fmt, 0, 85); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "missing-data": return Riff(Chunk("fmt ", fmt));
            case "duplicate-data": return Riff(Chunk("fmt ", fmt), Chunk("data", data), Chunk("data", data));
            case "empty-data": return Riff(Chunk("fmt ", fmt), Chunk("data", Array.Empty<byte>()));
            case "partial-frame":
                MusicTestData.WriteU32(data, 4, 79);
                return Riff(Chunk("fmt ", fmt), Chunk("data", data.Take(79).ToArray()));
            case "missing-fmt": return Riff(Chunk("data", data));
            case "duplicate-fmt": return Riff(Chunk("fmt ", fmt), Chunk("fmt ", fmt), Chunk("data", data));
            case "short-fmt": return Riff(Chunk("fmt ", fmt.Take(14).ToArray()), Chunk("data", data));
            case "zero-channels": MusicTestData.WriteU16(fmt, 2, 0); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "zero-rate": MusicTestData.WriteU32(fmt, 4, 0); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "weird-bits": MusicTestData.WriteU16(fmt, 14, 12); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "bad-block-align": MusicTestData.WriteU16(fmt, 12, 4); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "bad-byte-rate": MusicTestData.WriteU32(fmt, 8, 1234); return Riff(Chunk("fmt ", fmt), Chunk("data", data));
            case "extensible-cb":
                {
                    byte[] extended = fmt.Concat(new byte[] { 22, 0 }).ToArray();
                    return Riff(Chunk("fmt ", extended), Chunk("data", data));
                }
            case "fmt17-truncated-extension":
                {
                    byte[] truncated = fmt.Concat(new byte[] { 0 }).ToArray();
                    return Riff(Chunk("fmt ", truncated), Chunk("data", data));
                }
            case "fmt18-trailing":
                {
                    byte[] mismatched = fmt.Concat(new byte[] { 0, 0, 99 }).ToArray();
                    return Riff(Chunk("fmt ", mismatched), Chunk("data", data));
                }
            case "riff-short":
                {
                    byte[] bytes = Riff(Chunk("fmt ", fmt), Chunk("data", data));
                    MusicTestData.WriteU32(bytes, 4, (uint)(bytes.Length - 10));
                    return bytes;
                }
            case "riff-long":
                {
                    byte[] bytes = Riff(Chunk("fmt ", fmt), Chunk("data", data));
                    MusicTestData.WriteU32(bytes, 4, (uint)(bytes.Length - 6));
                    return bytes;
                }
            case "chunk-overrun":
                {
                    byte[] bytes = Riff(Chunk("fmt ", fmt), Chunk("data", data));
                    MusicTestData.WriteU32(bytes, 40, (uint)(data.Length + 100));
                    return bytes;
                }
            case "odd-chunk-no-pad": return Riff(Chunk("fmt ", fmt), Chunk("data", data), Chunk("junk", new byte[] { 1, 2, 3 }, false));
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    [Theory]
    [InlineData(1, false, false, 1)]
    [InlineData(2, true, false, 5)]
    [InlineData(3, false, true, 5)]
    [InlineData(2, false, false, 2)]
    [InlineData(1, false, false, 7)]
    [InlineData(5, false, false, 14)]
    public void Mp3_AcceptsCompleteLayer3Frames_IncludingId3AndVbr(int frames, bool id3v1, bool mpeg2, int bitrateIndex)
    {
        byte[] bytes = MusicTestData.Mp3(frames, id3v1, bitrateIndex, 0, mpeg2);
        if (id3v1)
        {
            bytes = MusicTestData.WithId3v2(bytes, 15);
        }

        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Mp3, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(MusicFileFormat.Mp3, info.Format);
        Assert.Equal(mpeg2 ? 22050 : 44100, info.SampleRate);
        Assert.Equal(frames, info.FrameCount);
        Assert.Equal(2, info.Channels);
        double perFrame = (mpeg2 ? 576.0 : 1152.0) / info.SampleRate;
        Assert.Equal(frames * perFrame, info.DurationSeconds, 10);
        Assert.Null(error);
    }

    [Fact]
    public void Mp3_AcceptsMonoFrames()
    {
        byte[] bytes = MusicTestData.Mp3(3);
        for (int i = 0; i < 3; i++)
        {
            bytes[i * 417 + 3] = 0xC0;
        }

        Assert.True(MusicMediaValidator.TryValidate(MusicFileFormat.Mp3, bytes, out MusicMediaInfo info, out string? error), error);
        Assert.Equal(1, info.Channels);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("wav-renamed")]
    [InlineData("garbage")]
    [InlineData("truncated")]
    [InlineData("only-id3")]
    [InlineData("bad-id3-size")]
    [InlineData("bad-id3-version")]
    [InlineData("id3-synchsafe")]
    [InlineData("reserved-version")]
    [InlineData("layer2")]
    [InlineData("layer1")]
    [InlineData("free-bitrate")]
    [InlineData("bitrate-index15")]
    [InlineData("reserved-sample-rate")]
    [InlineData("reserved-emphasis")]
    [InlineData("mixed-sample-rates")]
    [InlineData("mixed-versions")]
    [InlineData("trailing-garbage")]
    [InlineData("truncated-id3v1")]
    public void Mp3_RejectsMalformedOrRenamed(string kind)
    {
        byte[] bytes = MakeBadMp3(kind);
        bool accepted = MusicMediaValidator.TryValidate(MusicFileFormat.Mp3, bytes, out MusicMediaInfo? info, out string? error);
        Assert.False(accepted, kind + " unexpectedly accepted");
        Assert.Null(info);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    private static byte[] MakeBadMp3(string kind)
    {
        byte[] bytes = MusicTestData.Mp3(3);
        int frameLength = bytes.Length / 3;
        switch (kind)
        {
            case "empty": return Array.Empty<byte>();
            case "wav-renamed": return MusicTestData.PcmWav(new short[16]);
            case "garbage": return new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
            case "truncated": return bytes.Take(bytes.Length - 1).ToArray();
            case "only-id3": return MusicTestData.WithId3v2(Array.Empty<byte>(), 4);
            case "bad-id3-size":
                {
                    byte[] tagged = MusicTestData.WithId3v2(MusicTestData.Mp3(1), 4);
                    tagged[9] = 60;
                    return tagged;
                }
            case "bad-id3-version":
                {
                    byte[] tagged = MusicTestData.WithId3v2(bytes, 4);
                    tagged[3] = 5;
                    return tagged;
                }
            case "id3-synchsafe":
                {
                    byte[] tagged = MusicTestData.WithId3v2(bytes, 4);
                    tagged[6] = 128;
                    return tagged;
                }
            case "reserved-version": bytes[1] = (byte)((bytes[1] & 0xE7) | (1 << 3)); return bytes;
            case "layer2": bytes[1] = 0xFD; return bytes;
            case "layer1": bytes[1] = 0xFF; return bytes;
            case "free-bitrate": bytes[2] = (byte)(bytes[2] & 0x0F); return bytes;
            case "bitrate-index15": bytes[2] = (byte)((bytes[2] & 0x0F) | 0xF0); return bytes;
            case "reserved-sample-rate": bytes[2] = (byte)((bytes[2] & 0xF3) | 0x0C); return bytes;
            case "reserved-emphasis": bytes[3] |= 2; return bytes;
            case "mixed-sample-rates": bytes[frameLength + 2] = (byte)((bytes[frameLength + 2] & 0xF3) | 0x04); return bytes;
            case "mixed-versions": bytes[frameLength + 1] = (byte)((bytes[frameLength + 1] & 0xE7) | (2 << 3)); return bytes;
            case "trailing-garbage": return bytes.Concat(new byte[] { 0, 1, 2 }).ToArray();
            case "truncated-id3v1":
                {
                    byte[] tagged = MusicTestData.Mp3(2, true);
                    return tagged.Take(tagged.Length - 1).ToArray();
                }
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }
}
