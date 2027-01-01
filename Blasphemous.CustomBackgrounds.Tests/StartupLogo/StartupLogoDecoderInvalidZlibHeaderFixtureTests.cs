using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoDecoderInvalidZlibHeaderFixtureTests
{
    [Fact]
    public void CompanionInvalidZlibHeaderFixture_OnlyHasInvalidZlibHeaderAndValidRawDeflate()
    {
        string json = File.ReadAllText(ProbeFixturePath("static-decoder-invalid-zlib-header.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal("probe-decoder-invalid-zlib-header", metadata.Name);
        Assert.Equal("decoder-invalid-zlib-header.png", metadata.FileName);
        Assert.Equal(StartupLogoSpriteType.Static, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.FitScreenRatio, metadata.FitType);

        string path = ProbeFixturePath(metadata.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal(303, bytes.Length);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "5F298387B3FB8970895717DCE58C4CAE66A4D12BB2039B34A2BFD3143BB5A84D",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(320, header.Width);
        Assert.Equal(180, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);

        byte[] idat = ReadOnlyImageData(bytes);
        Assert.Equal(246, idat.Length);
        Assert.Equal(0x78, idat[0]);
        Assert.Equal(0x9D, idat[1]);
        Assert.NotEqual(0, ((idat[0] << 8) | idat[1]) % 31);
        Assert.Equal(new byte[] { 0x84, 0xE1, 0x00, 0x01 }, new byte[] { idat[242], idat[243], idat[244], idat[245] });

        byte[] inflated = InflateRaw(idat);
        Assert.Equal(230580, inflated.Length);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "80DE6009F8F6F0AE532E92F6161B75CB1325842435485483F06BA1F9C99529DC",
                BitConverter.ToString(sha256.ComputeHash(inflated)).Replace("-", string.Empty));
        }

        StartupLogoMediaPreparation preparation = new(path, null);
        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.True(result.Succeeded);
        Assert.Null(result.FailureReason);
        Assert.Equal(bytes, result.Bytes);
        Assert.Equal(320, result.Header.Width);
        Assert.Equal(180, result.Header.Height);
        Assert.Null(result.AnimationPlan);

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, header.Width, header.Height);
        Assert.Equal(640f, layout.Width, 4);
        Assert.Equal(360f, layout.Height, 4);
        Assert.False(layout.PreserveAspect);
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
