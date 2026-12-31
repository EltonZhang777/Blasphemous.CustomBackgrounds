using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoDecoderFalseFixtureTests
{
    [Fact]
    public void CompanionDecoderFalseFixture_IsStructurallyValidButItsDeflatePayloadIsInvalid()
    {
        string json = File.ReadAllText(ProbeFixturePath("static-decoder-false.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal("probe-decoder-false", metadata.Name);
        Assert.Equal("decoder-false.png", metadata.FileName);
        Assert.Equal(StartupLogoSpriteType.Static, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.FitScreenRatio, metadata.FitType);

        string path = ProbeFixturePath(metadata.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.Equal(64, bytes.Length);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "06EFB257D93DF556A048755B69999FC9112064ECE4E408B679BABD355B84A89E",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(320, header.Width);
        Assert.Equal(180, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);

        byte[] idat = ReadOnlyImageData(bytes);
        Assert.Equal(new byte[] { 0x78, 0x9C, 0x07, 0x00, 0x00, 0x00, 0x01 }, idat);
        Assert.Throws<InvalidDataException>(() => InflateAll(idat));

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

    private static void InflateAll(byte[] zlib)
    {
        using MemoryStream input = new(zlib, 2, zlib.Length - 6, false);
        using DeflateStream inflater = new(input, CompressionMode.Decompress);
        byte[] buffer = new byte[256];
        while (inflater.Read(buffer, 0, buffer.Length) > 0)
        {
        }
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
