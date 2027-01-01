using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoStaticPartialAlphaTests
{
    private const int Width = 320;
    private const int Height = 180;

    [Fact]
    public void CompanionStaticPartialAlphaFixture_PinsRgbaCompositingRegionsAndStretchContract()
    {
        string json = File.ReadAllText(ProbeFixturePath("static-partial-alpha.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal("probe-static-partial-alpha", metadata.Name);
        Assert.Equal("static-partial-alpha.png", metadata.FileName);
        Assert.Equal(StartupLogoSpriteType.Static, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.FitScreenRatio, metadata.FitType);

        string path = ProbeFixturePath(metadata.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(Width, header.Width);
        Assert.Equal(Height, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "A5516525BC7A7365E275876094A8E56EBA788463B0FAA2939116C3D11151295C",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        Assert.Equal(BuildExpectedRgba(), DecodeRgba(bytes));

        StartupLogoMediaPreparation preparation = new(path, null);
        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.True(result.Succeeded);
        Assert.Null(result.FailureReason);
        Assert.Equal(bytes, result.Bytes);
        Assert.Equal(Width, result.Header.Width);
        Assert.Equal(Height, result.Header.Height);
        Assert.Null(result.AnimationPlan);

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, Width, Height);
        Assert.Equal(640f, layout.Width, 4);
        Assert.Equal(360f, layout.Height, 4);
        Assert.False(layout.PreserveAspect);
    }

    private static byte[] BuildExpectedRgba()
    {
        int[,] colors =
        {
            { 232, 48, 64 },
            { 32, 208, 96 },
            { 48, 128, 240 },
        };
        int[] alphas = { 0, 64, 128, 192, 255 };
        byte[] expected = new byte[Width * Height * 4];
        for (int colorIndex = 0; colorIndex < colors.GetLength(0); colorIndex++)
        {
            for (int band = 0; band < alphas.Length; band++)
            {
                int left = 10 + colorIndex * 105 + band * 18;
                for (int y = 60; y < 120; y++)
                {
                    for (int x = left; x < left + 18; x++)
                    {
                        int offset = (y * Width + x) * 4;
                        expected[offset] = (byte)colors[colorIndex, 0];
                        expected[offset + 1] = (byte)colors[colorIndex, 1];
                        expected[offset + 2] = (byte)colors[colorIndex, 2];
                        expected[offset + 3] = (byte)alphas[band];
                    }
                }
            }
        }

        return expected;
    }

    private static byte[] DecodeRgba(byte[] png)
    {
        using MemoryStream compressed = new();
        int offset = 8;
        while (offset < png.Length)
        {
            int length = ReadBigEndianInt32(png, offset);
            Assert.True(length >= 0 && length <= png.Length - offset - 12);
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            if (type == "IDAT")
            {
                compressed.Write(png, offset + 8, length);
            }

            offset += length + 12;
        }

        byte[] zlib = compressed.ToArray();
        Assert.True(zlib.Length > 6);
        byte[] inflated;
        using (MemoryStream input = new(zlib, 2, zlib.Length - 6, false))
        using (DeflateStream inflater = new(input, CompressionMode.Decompress))
        using (MemoryStream output = new())
        {
            inflater.CopyTo(output);
            inflated = output.ToArray();
        }

        int stride = 1 + Width * 4;
        Assert.Equal(Height * stride, inflated.Length);
        byte[] rgba = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++)
        {
            int row = y * stride;
            Assert.Equal(0, inflated[row]);
            Buffer.BlockCopy(inflated, row + 1, rgba, y * Width * 4, Width * 4);
        }

        return rgba;
    }

    private static int ReadBigEndianInt32(byte[] data, int offset)
    {
        return (data[offset] << 24)
            | (data[offset + 1] << 16)
            | (data[offset + 2] << 8)
            | data[offset + 3];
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
