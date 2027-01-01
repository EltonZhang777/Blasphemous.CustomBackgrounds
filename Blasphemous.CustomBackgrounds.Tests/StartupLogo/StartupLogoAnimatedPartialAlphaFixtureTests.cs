using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoAnimatedPartialAlphaFixtureTests
{
    private const int SheetWidth = 1280;
    private const int SheetHeight = 180;
    private const int FrameWidth = 320;
    private const int FrameHeight = 180;

    [Fact]
    public void CompanionAnimatedPartialAlphaFixture_PinsFourFramePlanAndPerFramePattern()
    {
        string json = File.ReadAllText(ProbeFixturePath("animated-partial-alpha.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal("probe-animated-partial-alpha", metadata.Name);
        Assert.Equal("animated-partial-alpha.png", metadata.FileName);
        Assert.Equal(StartupLogoSpriteType.Animated, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.FitScreenRatio, metadata.FitType);
        Assert.NotNull(metadata.AnimationImportInfo);
        Assert.Equal(FrameWidth, metadata.AnimationImportInfo!.Width);
        Assert.Equal(FrameHeight, metadata.AnimationImportInfo.Height);
        Assert.Equal(0.25d, metadata.AnimationImportInfo.SecondsPerFrame);

        string path = ProbeFixturePath(metadata.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal(2431, bytes.Length);
        Assert.Equal(
            "56EF07753A1E871449D49E6EB2786836BEC325DC5BA39340AD0791971E325309",
            Sha256(bytes));

        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(SheetWidth, header.Width);
        Assert.Equal(SheetHeight, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);

        byte[] idat = ReadOnlyImageData(bytes);
        Assert.Equal(2374, idat.Length);
        byte[] scanlines = InflateRaw(idat);
        Assert.Equal(921780, scanlines.Length);
        Assert.Equal(
            "8DDECED8A2B9807CB37EBD690859CE46ED591F6545C0E3121B6B5B7B29AC3683",
            Sha256(scanlines));

        int stride = 1 + SheetWidth * 4;
        for (int y = 0; y < SheetHeight; y++)
        {
            Assert.Equal(0, scanlines[y * stride]);
        }

        StartupLogoMediaPreparation preparation = new(path, metadata.AnimationImportInfo);
        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.True(result.Succeeded);
        Assert.Null(result.FailureReason);
        Assert.Equal(bytes, result.Bytes);
        Assert.NotNull(result.AnimationPlan);
        Assert.Equal(4, result.AnimationPlan.FrameCount);
        AssertFrame(result.AnimationPlan.GetFrameRect(0), 0, 0, FrameWidth, FrameHeight);
        AssertFrame(result.AnimationPlan.GetFrameRect(1), FrameWidth, 0, FrameWidth, FrameHeight);
        AssertFrame(result.AnimationPlan.GetFrameRect(2), FrameWidth * 2, 0, FrameWidth, FrameHeight);
        AssertFrame(result.AnimationPlan.GetFrameRect(3), FrameWidth * 3, 0, FrameWidth, FrameHeight);

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, FrameWidth, FrameHeight);
        Assert.Equal(640f, layout.Width, 4);
        Assert.Equal(360f, layout.Height, 4);
        Assert.False(layout.PreserveAspect);

        string[] frameHashes =
        {
            "9D4C336F9CAC573ED3234FB0202632E9DD166D605020F200195D2B6560A5BB29",
            "F531FD81E6218CB2C4F90C336FCEA96B927BBA206B9D283290D5002908301F58",
            "2389DA086C96C25E4A0843B1A1D2C40EDDC687EC49163A39F4F18219F8BE3E55",
            "FC97A344FC675F139D3554E953387CD175F8424DF38C68F4A9F36439AF8D5889",
        };
        int[,] colors =
        {
            { 232, 48, 64 },
            { 32, 208, 96 },
            { 48, 128, 240 },
            { 240, 192, 48 },
        };
        int[] alphas = { 64, 128, 192, 255 };

        for (int frameIndex = 0; frameIndex < 4; frameIndex++)
        {
            byte[] frame = ExtractFrame(scanlines, frameIndex);
            Assert.Equal(frameHashes[frameIndex], Sha256(frame));
            Assert.Equal(50688, CountColor(frame, 0, 0, 0, 0));
            for (int barIndex = 0; barIndex < 4; barIndex++)
            {
                Assert.Equal(
                    1728,
                    CountColor(
                        frame,
                        colors[barIndex, 0],
                        colors[barIndex, 1],
                        colors[barIndex, 2],
                        alphas[(barIndex + frameIndex) % 4]));
            }

            FindNonTransparentBounds(frame, out int minX, out int minY, out int maxX, out int maxY);
            Assert.Equal(40 + (6 * frameIndex), minX);
            Assert.Equal(60 + (4 * frameIndex), minY);
            Assert.Equal(279 + (6 * frameIndex), maxX);
            Assert.Equal(107 + (4 * frameIndex), maxY);
        }
    }

    private static byte[] ExtractFrame(byte[] scanlines, int frameIndex)
    {
        int stride = 1 + SheetWidth * 4;
        byte[] frame = new byte[FrameWidth * FrameHeight * 4];
        for (int y = 0; y < FrameHeight; y++)
        {
            int sourceOffset = (y * stride) + 1 + (frameIndex * FrameWidth * 4);
            Buffer.BlockCopy(scanlines, sourceOffset, frame, y * FrameWidth * 4, FrameWidth * 4);
        }

        return frame;
    }

    private static int CountColor(byte[] rgba, int red, int green, int blue, int alpha)
    {
        int count = 0;
        for (int offset = 0; offset < rgba.Length; offset += 4)
        {
            if (rgba[offset] == red
                && rgba[offset + 1] == green
                && rgba[offset + 2] == blue
                && rgba[offset + 3] == alpha)
            {
                count++;
            }
        }

        return count;
    }

    private static void FindNonTransparentBounds(byte[] rgba, out int minX, out int minY, out int maxX, out int maxY)
    {
        minX = FrameWidth;
        minY = FrameHeight;
        maxX = -1;
        maxY = -1;
        for (int y = 0; y < FrameHeight; y++)
        {
            for (int x = 0; x < FrameWidth; x++)
            {
                if (rgba[((y * FrameWidth) + x) * 4 + 3] == 0)
                {
                    continue;
                }

                if (x < minX)
                {
                    minX = x;
                }

                if (x > maxX)
                {
                    maxX = x;
                }

                if (y < minY)
                {
                    minY = y;
                }

                if (y > maxY)
                {
                    maxY = y;
                }
            }
        }
    }

    private static string Sha256(byte[] data)
    {
        using SHA256 sha256 = SHA256.Create();
        return BitConverter.ToString(sha256.ComputeHash(data)).Replace("-", string.Empty);
    }

    private static byte[] ReadOnlyImageData(byte[] png)
    {
        byte[]? idat = null;
        int offset = 8;
        while (offset < png.Length)
        {
            int length = ReadBigEndianInt32(png, offset);
            Assert.True(length >= 0 && length <= png.Length - offset - 12);
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "IDAT")
            {
                Assert.Null(idat);
                idat = new byte[length];
                Buffer.BlockCopy(png, offset + 8, idat, 0, length);
            }

            offset += length + 12;
        }

        Assert.Equal(png.Length, offset);
        Assert.NotNull(idat);
        return idat!;
    }

    private static byte[] InflateRaw(byte[] zlib)
    {
        using MemoryStream input = new(zlib, 2, zlib.Length - 6, false);
        using DeflateStream inflater = new(input, CompressionMode.Decompress);
        using MemoryStream output = new();
        inflater.CopyTo(output);
        return output.ToArray();
    }

    private static int ReadBigEndianInt32(byte[] data, int offset)
    {
        return (data[offset] << 24)
            | (data[offset + 1] << 16)
            | (data[offset + 2] << 8)
            | data[offset + 3];
    }

    private static void AssertFrame(StartupLogoAnimationFrameRect frame, int x, int y, int width, int height)
    {
        Assert.Equal(x, frame.X);
        Assert.Equal(y, frame.Y);
        Assert.Equal(width, frame.Width);
        Assert.Equal(height, frame.Height);
    }

    private static string ProbeFixturePath(string name)
    {
        string directory = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "..",
            "..",
            "Blasphemous.CustomBackgrounds.TestMod",
            "StartupLogoProbeData"));
        return Path.Combine(directory, name);
    }
}
