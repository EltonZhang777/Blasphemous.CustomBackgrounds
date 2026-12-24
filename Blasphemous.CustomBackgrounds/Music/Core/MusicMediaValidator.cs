using System;
using System.Text;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// Pure, conservative container validation. It does not decode audio and never touches the file system.
internal static class MusicMediaValidator
{
    public static bool TryValidate(MusicFileFormat format, byte[] data, out MusicMediaInfo info, out string error)
    {
        info = null;
        error = null;
        if (data == null || data.Length == 0)
        {
            error = "audio file is empty (zero bytes).";
            return false;
        }

        if (format == MusicFileFormat.Mp3)
        {
            return TryValidateMp3(data, out info, out error);
        }

        if (format == MusicFileFormat.Wav)
        {
            return TryValidateWav(data, out info, out error);
        }

        error = "unsupported audio format.";
        return false;
    }

    private static bool TryValidateMp3(byte[] data, out MusicMediaInfo info, out string error)
    {
        info = null;
        error = null;
        int length = data.Length;
        int offset = 0;

        while (length - offset >= 10 && data[offset] == (byte)'I' && data[offset + 1] == (byte)'D' && data[offset + 2] == (byte)'3')
        {
            int version = data[offset + 3];
            int flags = data[offset + 5];
            if (version < 2 || version > 4 || data[offset + 4] == 0xFF || (data[offset + 6] & 0x80) != 0 || (data[offset + 7] & 0x80) != 0 || (data[offset + 8] & 0x80) != 0 || (data[offset + 9] & 0x80) != 0)
            {
                error = "malformed ID3v2 tag header at byte " + offset + ".";
                return false;
            }

            long tagDataSize = ((long)data[offset + 6] << 21) | ((long)data[offset + 7] << 14) | ((long)data[offset + 8] << 7) | data[offset + 9];
            long totalSize = 10L + tagDataSize;
            if (version == 4 && (flags & 0x10) != 0)
            {
                totalSize += 10L;
            }

            if (totalSize > length - offset)
            {
                error = "truncated ID3v2 tag at byte " + offset + ".";
                return false;
            }

            offset += (int)totalSize;
        }

        int audioEnd = length;
        if (audioEnd - offset >= 128 && data[audioEnd - 128] == (byte)'T' && data[audioEnd - 127] == (byte)'A' && data[audioEnd - 126] == (byte)'G')
        {
            audioEnd -= 128;
        }

        int position = offset;
        int frames = 0;
        int expectedVersionBits = 0;
        int expectedSampleRate = 0;
        int channels = 2;
        double durationSeconds = 0.0;

        while (position < audioEnd)
        {
            if (audioEnd - position < 4)
            {
                error = "truncated MPEG audio frame header at byte " + position + ".";
                return false;
            }

            uint header = ReadBigEndian32(data, position);
            if ((header & 0xFFE00000u) != 0xFFE00000u)
            {
                error = "invalid MPEG Layer III frame sync at byte " + position + ".";
                return false;
            }

            int versionBits = (int)((header >> 19) & 3u);
            int layerBits = (int)((header >> 17) & 3u);
            int bitrateIndex = (int)((header >> 12) & 0xFu);
            int sampleRateIndex = (int)((header >> 10) & 3u);
            int padding = (int)((header >> 9) & 1u);
            int mode = (int)((header >> 6) & 3u);
            int emphasis = (int)(header & 3u);

            if (versionBits == 1)
            {
                error = "reserved MPEG version at byte " + position + ".";
                return false;
            }

            if (layerBits != 1)
            {
                error = "MPEG frame at byte " + position + " is not Layer III.";
                return false;
            }

            if (bitrateIndex == 0 || bitrateIndex == 15)
            {
                error = "unsupported free-format or invalid MPEG bitrate index at byte " + position + ".";
                return false;
            }

            if (sampleRateIndex == 3)
            {
                error = "reserved MPEG sample rate index at byte " + position + ".";
                return false;
            }

            if (emphasis == 2)
            {
                error = "reserved MPEG emphasis value at byte " + position + ".";
                return false;
            }

            bool mpeg1 = versionBits == 3;
            int[] bitrates = mpeg1
                ? new int[] { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 }
                : new int[] { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };
            int sampleRate;
            if (mpeg1)
            {
                int[] rates = new int[] { 44100, 48000, 32000 };
                sampleRate = rates[sampleRateIndex];
            }
            else if (versionBits == 2)
            {
                int[] rates = new int[] { 22050, 24000, 16000 };
                sampleRate = rates[sampleRateIndex];
            }
            else
            {
                int[] rates = new int[] { 11025, 12000, 8000 };
                sampleRate = rates[sampleRateIndex];
            }

            int bitrateKbps = bitrates[bitrateIndex];
            int frameLength = ((mpeg1 ? 144 : 72) * bitrateKbps * 1000 / sampleRate) + padding;
            if (frameLength < 4 || frameLength > audioEnd - position)
            {
                error = "truncated MPEG Layer III frame at byte " + position + ".";
                return false;
            }

            if (frames == 0)
            {
                expectedVersionBits = versionBits;
                expectedSampleRate = sampleRate;
                channels = mode == 3 ? 1 : 2;
            }
            else if (versionBits != expectedVersionBits || sampleRate != expectedSampleRate)
            {
                error = "MPEG stream changes version or sample rate at byte " + position + ".";
                return false;
            }

            durationSeconds += (mpeg1 ? 1152.0 : 576.0) / sampleRate;
            frames++;
            position += frameLength;
        }

        if (frames == 0)
        {
            error = "MP3 contains no complete MPEG Layer III frames.";
            return false;
        }

        if (durationSeconds <= 0.0 || double.IsNaN(durationSeconds) || double.IsInfinity(durationSeconds))
        {
            error = "MP3 duration is not positive.";
            return false;
        }

        info = new MusicMediaInfo
        {
            Format = MusicFileFormat.Mp3,
            DurationSeconds = durationSeconds,
            SampleRate = expectedSampleRate,
            Channels = channels,
            BitsPerSample = 0,
            FrameCount = frames,
        };
        return true;
    }

    private static bool TryValidateWav(byte[] data, out MusicMediaInfo info, out string error)
    {
        info = null;
        error = null;
        int length = data.Length;
        if (length < 12)
        {
            error = "truncated RIFF WAVE header.";
            return false;
        }

        if (!Matches(data, 0, "RIFF") || !Matches(data, 8, "WAVE"))
        {
            error = "not a RIFF WAVE file.";
            return false;
        }

        uint riffSize = ReadLittleEndian32(data, 4);
        long riffEnd = 8L + riffSize;
        if (riffEnd > length)
        {
            error = "RIFF size declares " + riffEnd + " bytes but the file has only " + length + ".";
            return false;
        }

        if (riffEnd != length)
        {
            error = "RIFF size declares " + riffEnd + " bytes but the file has " + length + ".";
            return false;
        }

        int position = 12;
        bool hasFormat = false;
        bool hasData = false;
        int formatTag = 0;
        int channels = 0;
        long sampleRate = 0;
        long averageBytesPerSecond = 0;
        int blockAlign = 0;
        int bitsPerSample = 0;
        long dataSize = 0;

        while (position < riffEnd)
        {
            if (riffEnd - position < 8)
            {
                error = "truncated RIFF chunk header at byte " + position + ".";
                return false;
            }

            long chunkDataStart = position + 8L;
            long chunkSize = ReadLittleEndian32(data, position + 4);
            long chunkDataEnd = chunkDataStart + chunkSize;
            if (chunkDataEnd > riffEnd)
            {
                error = "RIFF chunk at byte " + position + " extends beyond the declared RIFF size.";
                return false;
            }

            if (Matches(data, position, "fmt "))
            {
                if (hasFormat)
                {
                    error = "WAV contains more than one fmt chunk.";
                    return false;
                }

                if (chunkSize < 16)
                {
                    error = "WAV fmt chunk is shorter than 16 bytes.";
                    return false;
                }

                hasFormat = true;
                formatTag = ReadLittleEndian16(data, (int)chunkDataStart);
                channels = ReadLittleEndian16(data, (int)chunkDataStart + 2);
                sampleRate = ReadLittleEndian32(data, (int)chunkDataStart + 4);
                averageBytesPerSecond = ReadLittleEndian32(data, (int)chunkDataStart + 8);
                blockAlign = ReadLittleEndian16(data, (int)chunkDataStart + 12);
                bitsPerSample = ReadLittleEndian16(data, (int)chunkDataStart + 14);

                if (formatTag != 1)
                {
                    if (formatTag == 3)
                    {
                        error = "WAV format tag 3 (IEEE floating-point PCM) is not supported; only integer PCM tag 1 is accepted.";
                    }
                    else
                    {
                        error = "WAV format tag " + formatTag + " is not supported; only uncompressed integer PCM tag 1 is accepted.";
                    }

                    return false;
                }

                if (channels <= 0)
                {
                    error = "WAV fmt chunk declares zero channels.";
                    return false;
                }

                if (sampleRate <= 0 || sampleRate > int.MaxValue)
                {
                    error = "WAV fmt chunk declares an invalid sample rate.";
                    return false;
                }

                if (bitsPerSample < 8 || bitsPerSample > 32 || (bitsPerSample % 8) != 0)
                {
                    error = "WAV integer PCM bit depth " + bitsPerSample + " is not supported; expected 8, 16, 24, or 32 bits.";
                    return false;
                }

                long expectedBlockAlign = (long)channels * (bitsPerSample / 8);
                if (blockAlign != expectedBlockAlign)
                {
                    error = "WAV fmt block alignment " + blockAlign + " does not match channels and bit depth (expected " + expectedBlockAlign + ").";
                    return false;
                }

                long expectedBytesPerSecond = sampleRate * blockAlign;
                if (averageBytesPerSecond != expectedBytesPerSecond)
                {
                    error = "WAV fmt average byte rate " + averageBytesPerSecond + " does not match sample rate, channels and bit depth (expected " + expectedBytesPerSecond + ").";
                    return false;
                }

                if (chunkSize > 16)
                {
                    if (chunkSize < 18)
                    {
                        error = "WAV fmt extension is truncated.";
                        return false;
                    }

                    int extensionSize = ReadLittleEndian16(data, (int)chunkDataStart + 16);
                    if (extensionSize != 0)
                    {
                        error = "WAV fmt extension (cbSize=" + extensionSize + ") is not supported for this integer PCM validator.";
                        return false;
                    }

                    if (chunkSize != 18 + extensionSize)
                    {
                        error = "WAV fmt extension length " + extensionSize + " does not match the fmt chunk size " + chunkSize + ".";
                        return false;
                    }
                }
            }
            else if (Matches(data, position, "data"))
            {
                if (hasData)
                {
                    error = "WAV contains more than one data chunk.";
                    return false;
                }

                hasData = true;
                dataSize = chunkSize;
            }

            long next = chunkDataEnd;
            if ((chunkSize & 1L) != 0)
            {
                if (next >= riffEnd)
                {
                    error = "WAV chunk at byte " + position + " is missing its RIFF word-alignment pad byte.";
                    return false;
                }

                next++;
            }

            position = (int)next;
        }

        if (!hasFormat)
        {
            error = "WAV is missing a fmt chunk.";
            return false;
        }

        if (!hasData)
        {
            error = "WAV is missing a data chunk.";
            return false;
        }

        if (dataSize <= 0)
        {
            error = "WAV data chunk is empty (zero duration).";
            return false;
        }

        if (dataSize % blockAlign != 0)
        {
            error = "WAV data size " + dataSize + " is not a whole number of sample frames (block alignment " + blockAlign + ").";
            return false;
        }

        double duration = (double)dataSize / averageBytesPerSecond;
        if (duration <= 0.0 || double.IsNaN(duration) || double.IsInfinity(duration))
        {
            error = "WAV duration is not positive.";
            return false;
        }

        info = new MusicMediaInfo
        {
            Format = MusicFileFormat.Wav,
            DurationSeconds = duration,
            SampleRate = (int)sampleRate,
            Channels = channels,
            BitsPerSample = bitsPerSample,
            FrameCount = dataSize / blockAlign,
        };
        return true;
    }

    private static bool Matches(byte[] data, int offset, string ascii)
    {
        for (int i = 0; i < ascii.Length; i++)
        {
            if (data[offset + i] != (byte)ascii[i])
            {
                return false;
            }
        }

        return true;
    }

    private static int ReadLittleEndian16(byte[] data, int offset)
    {
        return data[offset] | (data[offset + 1] << 8);
    }

    private static uint ReadLittleEndian32(byte[] data, int offset)
    {
        return (uint)data[offset] | ((uint)data[offset + 1] << 8) | ((uint)data[offset + 2] << 16) | ((uint)data[offset + 3] << 24);
    }

    private static uint ReadBigEndian32(byte[] data, int offset)
    {
        return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) | ((uint)data[offset + 2] << 8) | data[offset + 3];
    }
}
