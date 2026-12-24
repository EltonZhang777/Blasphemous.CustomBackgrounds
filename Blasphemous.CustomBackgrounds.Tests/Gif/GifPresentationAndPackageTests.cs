using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Xml;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

public class GifPresentationAndPackageTests
{
    [Fact]
    public void UploadBuffer_FlipsOnlyAProviderOwnedCopyFromTopDownRgbaToBottomUpUnityRows()
    {
        // Visible rows top-to-bottom: red green blue / white red green.
        byte[] gif = Builder(3, 2).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1, 2, 3, 0, 1 }).Build();
        GifFrame frame = Decode(gif).Frames[0];
        byte[] original = frame.CopyRgbaPixels();
        byte[] expectedTopDown =
        {
            255, 0, 0, 255,   0, 255, 0, 255,   0, 0, 255, 255,
            255, 255, 255, 255,   255, 0, 0, 255,   0, 255, 0, 255
        };
        Assert.Equal(expectedTopDown, original);

        byte[] upload = GifTextureUploadPolicy.CreateUnityUploadBuffer(frame);

        var expectedBottomUp = new byte[24];
        Buffer.BlockCopy(expectedTopDown, 12, expectedBottomUp, 0, 12);
        Buffer.BlockCopy(expectedTopDown, 0, expectedBottomUp, 12, 12);
        Assert.Equal(expectedBottomUp, upload);
        Assert.NotSame(original, upload);

        // Mutating (or clearing) the caller upload cannot alter retained decoder pixels.
        upload[0] = 17;
        for (int i = 1; i < upload.Length; i++)
            upload[i] = 0;
        Assert.Equal(expectedTopDown, frame.CopyRgbaPixels());
        Assert.Equal(expectedTopDown, original);

        byte[] secondUpload = GifTextureUploadPolicy.CreateUnityUploadBuffer(frame);
        Assert.NotSame(upload, secondUpload);
        Assert.Equal(expectedBottomUp, secondUpload);
        Assert.Throws<ArgumentNullException>(() => GifTextureUploadPolicy.CreateUnityUploadBuffer(null));
    }

    [Fact]
    public void UploadBuffer_OneRowAndSinglePixel_DoNotRequireSwappingOrShareFrameStorage()
    {
        byte[] wide = Decode(Builder(4, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2, 3 }).Build()).Frames[0].CopyRgbaPixels();
        byte[] wideUpload = GifTextureUploadPolicy.CreateUnityUploadBuffer(
            Decode(Builder(4, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2, 3 }).Build()).Frames[0]);
        Assert.Equal(wide, wideUpload);

        GifFrame pixel = Decode(Builder(1, 1).GlobalPalette(new[] { new byte[] { 9, 8, 7 }, new byte[] { 6, 5, 4 } }).Frame(new byte[] { 0 }).Build()).Frames[0];
        byte[] pixelUpload = GifTextureUploadPolicy.CreateUnityUploadBuffer(pixel);
        Assert.Equal(new byte[] { 9, 8, 7, 255 }, pixelUpload);
        pixelUpload[0] = 100;
        Assert.Equal(new byte[] { 9, 8, 7, 255 }, pixel.CopyRgbaPixels());
    }

    [Fact]
    public void ConstructionLease_ReleasesAbandonedResourcesNewestFirstExactlyOnce()
    {
        var destroyed = new List<string>();
        var lease = new AnimationConstructionLease<string>(resource => destroyed.Add(resource));
        lease.Track("native texture");
        lease.Track("first sprite");
        lease.Track("second sprite");

        Assert.Equal(3, lease.ResourceCount);
        Assert.False(lease.IsCommitted);
        lease.ReleaseIfUncommitted();

        Assert.Equal(new[] { "second sprite", "first sprite", "native texture" }, destroyed);
        Assert.Equal(0, lease.ResourceCount);
        lease.ReleaseIfUncommitted();
        Assert.Equal(3, destroyed.Count);
    }

    [Fact]
    public void ConstructionLease_CommitTransfersOwnership_AndSealsTheLease()
    {
        var destroyed = new List<string>();
        var lease = new AnimationConstructionLease<string>(resource => destroyed.Add(resource));
        lease.Track("native texture");
        lease.Track("full-canvas sprite");
        lease.Commit();

        Assert.True(lease.IsCommitted);
        Assert.Equal(0, lease.ResourceCount);
        lease.ReleaseIfUncommitted();
        Assert.Empty(destroyed);
        Assert.Throws<InvalidOperationException>(() => lease.Track("late resource"));
        Assert.Empty(destroyed);
    }

    [Fact]
    public void ConstructionLease_CleanupFailureDoesNotMaskOriginalFailure_AndStillDestroysRemainingResources()
    {
        var attempted = new List<string>();
        var lease = new AnimationConstructionLease<string>(resource =>
        {
            attempted.Add(resource);
            if (resource == "sprite cleanup throws")
                throw new InvalidOperationException("simulated native destruction failure");
        });
        lease.Track("native texture");
        lease.Track("sprite cleanup throws");

        // Represents catch/finally rollback after mocked sprite or AnimationInfo construction
        // failed. The cleanup exception is suppressed; release continues to the texture.
        lease.ReleaseIfUncommitted();

        Assert.Equal(new[] { "sprite cleanup throws", "native texture" }, attempted);
        Assert.Equal(0, lease.ResourceCount);
        Assert.Throws<ArgumentNullException>(() => new AnimationConstructionLease<string>(null));
    }

    [Fact]
    public void DecoderAssembly_IsStandaloneManagedNet35_WithNoForbiddenDependencies()
    {
        Assembly decoder = typeof(GifDecoder).Assembly;

        Assert.Equal("Blasphemous.CustomBackgrounds.Gif", decoder.GetName().Name);
        // net35 compiles to the CLR 2 runtime and cannot reference mscorlib 4/System.Runtime.
        // Check the compiled artifact itself; TargetFrameworkAttribute is a .NET 4+ concept.
        Assert.Equal("v2.0.50727", decoder.ImageRuntimeVersion);
        // The compiled boundary is mscorlib 2.0 only: no Unity, drawing, compression, BepInEx,
        // Mod policy, logging, file-system or other package/reference is available to it.
        Assert.Equal(new[] { "mscorlib" }, decoder.GetReferencedAssemblies().Select(reference => reference.Name).ToArray());
        Assert.Equal(new Version(2, 0, 0, 0), decoder.GetReferencedAssemblies().Single().Version);
    }

    [Fact]
    public void ModAndTests_CompileAgainstDecoderContract_AndModAssemblyReferencesItsOutput()
    {
        const string decoderAssembly = "Blasphemous.CustomBackgrounds.Gif";
        Assert.Contains(typeof(AnimationImportAdapter).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == decoderAssembly);
        Assert.Contains(typeof(GifPresentationAndPackageTests).Assembly.GetReferencedAssemblies(),
            reference => reference.Name == decoderAssembly);
        // The real Release package, ordinary nupkg and TestMod verification archive below
        // assert their actual contents; source-file spelling is not the compatibility boundary.
    }

    [Fact]
    public void ThirdPartyNotice_RetainsCompleteMitTextAndAccurateSha_AndIsEmbeddedAndBesideDecoder()
    {
        string root = RepoRoot();
        string noticePath = Path.Combine(root, "Blasphemous.CustomBackgrounds.Gif", "THIRD-PARTY-NOTICES.txt");
        byte[] notice = File.ReadAllBytes(noticePath);
        string text = File.ReadAllText(noticePath);

        Assert.Contains("WestHillApps/UniGif", text);
        Assert.Contains("95a7610cd667fa9f36de204f8dc46c07f4de2e6c", text);
        Assert.DoesNotContain("f2c4", text);
        Assert.Contains("Modification statement:", text);
        // Compare the full upstream MIT text, including every wrapped line, not only a few keywords.
        string[] upstreamMit =
        {
            "MIT License",
            "",
            "Copyright (c) 2015 WestHillApps (Hironari Nishioka)",
            "",
            "Permission is hereby granted, free of charge, to any person obtaining a copy",
            "of this software and associated documentation files (the \"Software\"), to deal",
            "in the Software without restriction, including without limitation the rights",
            "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell",
            "copies of the Software, and to permit persons to whom the Software is",
            "furnished to do so, subject to the following conditions:",
            "",
            "The above copyright notice and this permission notice shall be included in",
            "all copies or substantial portions of the Software.",
            "",
            "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR",
            "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,",
            "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE",
            "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER",
            "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,",
            "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE",
            "SOFTWARE."
        };
        string normalized = text.Replace("\r\n", "\n").TrimEnd('\n');
        Assert.EndsWith(string.Join("\n", upstreamMit), normalized);

        Assembly decoder = typeof(GifDecoder).Assembly;
        const string resourceName = "Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt";
        Assert.Contains(resourceName, decoder.GetManifestResourceNames());
        using (Stream resource = decoder.GetManifestResourceStream(resourceName))
        using (var stream = new MemoryStream())
        {
            Assert.NotNull(resource);
            resource.CopyTo(stream);
            Assert.Equal(notice, stream.ToArray());
        }

        string configuration = ConfigurationName();
        byte[] outputNotice = File.ReadAllBytes(Path.Combine(root, "Blasphemous.CustomBackgrounds.Gif", "bin", configuration, "THIRD-PARTY-NOTICES.txt"));
        Assert.Equal(notice, outputNotice);
        string adaptedHeader = File.ReadAllText(Path.Combine(root, "Blasphemous.CustomBackgrounds.Gif", "GifDecoder.cs"));
        Assert.Contains("Adapted from WestHillApps/UniGif at revision", adaptedHeader);
        Assert.Contains("95a7610cd667fa9f36de204f8dc46c07f4de2e6c", adaptedHeader);
        Assert.Contains("Copyright (c) 2015 WestHillApps (Hironari Nishioka)", adaptedHeader);
        Assert.Contains("Permission is hereby granted, free of charge", adaptedHeader);
        Assert.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", adaptedHeader);
        Assert.Contains("Substantial modifications for Blasphemous.CustomBackgrounds.Gif", adaptedHeader);
    }

    [Fact]
    public void ReleasePackage_ExpandedAndZip_ContainOwnDecoderAndNoticeUnderData_AndNoTestOrDuplicatePluginPayload()
    {
        string root = RepoRoot();
        string configuration = ConfigurationName();
        string decoderOutput = Path.Combine(root, "Blasphemous.CustomBackgrounds.Gif", "bin", configuration);
        string expanded = Path.Combine(root, "publish", "CustomBackgrounds");
        string archivePath = Path.Combine(root, "publish", "CustomBackgrounds.zip");
        byte[] decoderDll = File.ReadAllBytes(Path.Combine(decoderOutput, "Blasphemous.CustomBackgrounds.Gif.dll"));
        byte[] decoderNotice = File.ReadAllBytes(Path.Combine(decoderOutput, "THIRD-PARTY-NOTICES.txt"));

        Assert.True(File.Exists(archivePath), "Release packaging must produce the distribution archive.");
        string[] expandedFiles = Directory.GetFiles(expanded, "*", SearchOption.AllDirectories)
            .Select(path => path.Substring(expanded.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();

        Assert.Equal(decoderDll, File.ReadAllBytes(Path.Combine(expanded, "data", "Blasphemous.CustomBackgrounds.Gif.dll")));
        Assert.Equal(decoderNotice, File.ReadAllBytes(Path.Combine(expanded, "data", "Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt")));
        Assert.Equal(new[]
        {
            "Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt",
            "Blasphemous.CustomBackgrounds.Gif.dll"
        }, Directory.GetFiles(Path.Combine(expanded, "data")).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.True(File.Exists(Path.Combine(expanded, "plugins", "CustomBackgrounds.dll")));
        Assert.False(File.Exists(Path.Combine(expanded, "plugins", "Blasphemous.CustomBackgrounds.Gif.dll")));
        Assert.False(File.Exists(Path.Combine(expanded, "plugins", "Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt")));
        Assert.NotEqual(File.ReadAllBytes(Path.Combine(expanded, "plugins", "CustomBackgrounds.dll")), decoderDll);

        Assert.DoesNotContain(expandedFiles, path =>
            path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            || path.Contains("xunit")
            || path.Contains("Blasphemous.CustomBackgrounds.Tests")
            || path.Contains("TestMod")
            || path.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase));

        using (var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            Assert.Equal(expandedFiles.Length, archive.Entries.Count);
            var names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToArray();
            Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(expandedFiles, names.OrderBy(path => path, StringComparer.Ordinal).ToArray());
            Assert.All(archive.Entries, entry =>
            {
                Assert.DoesNotContain("\\", entry.FullName);
                Assert.False(entry.FullName.StartsWith("/", StringComparison.Ordinal));
                Assert.DoesNotContain("../", entry.FullName);
                Assert.True(entry.Length >= 0, "Directory-only entries are not package payload files.");
            });

            Assert.Equal(decoderDll, ReadEntry(archive, "data/Blasphemous.CustomBackgrounds.Gif.dll"));
            Assert.Equal(decoderNotice, ReadEntry(archive, "data/Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt"));
            Assert.NotEqual(decoderDll, ReadEntry(archive, "plugins/CustomBackgrounds.dll"));
            Assert.Null(archive.GetEntry("plugins/Blasphemous.CustomBackgrounds.Gif.dll"));
            Assert.Null(archive.GetEntry("Blasphemous.CustomBackgrounds.Gif.dll"));
            Assert.Null(archive.GetEntry("Blasphemous.CustomBackgrounds.Gif.THIRD-PARTY-NOTICES.txt"));
        }
    }

    [Fact]
    public void OrdinaryNuGetPackage_IsSelfContained_WithOwnDecoderCompleteNoticeAndOnlyExistingDependencies()
    {
        string root = RepoRoot();
        string configuration = ConfigurationName();
        string modDirectory = Path.Combine(root, "Blasphemous.CustomBackgrounds");
        string[] builtPackages = Directory.GetFiles(
            Path.Combine(modDirectory, "bin", configuration), "*.nupkg", SearchOption.TopDirectoryOnly);
        if (builtPackages.Length == 0)
        {
            // The release workflow builds with GeneratePackageOnBuild=false and runs tests before
            // its separate no-build pack step, so that stage has no built package to inspect.
            // A normal Release build produces the package checked here against its own outputs.
            return;
        }
        string packagePath = Assert.Single(builtPackages);
        string generatedNuspec = Path.Combine(
            modDirectory, "obj", configuration, Path.GetFileNameWithoutExtension(packagePath) + ".nuspec");
        Assert.True(File.Exists(generatedNuspec), "The library package must have a generated nuspec: " + generatedNuspec);

        string[] expectedDependencies =
        {
            "Blasphemous.CheatConsole", "Blasphemous.GameLibs", "Blasphemous.ModdingAPI"
        };
        Assert.Equal(expectedDependencies, ReadNuspecDependencyIds(generatedNuspec).OrderBy(id => id, StringComparer.Ordinal).ToArray());

        byte[] modOutput = File.ReadAllBytes(Path.Combine(modDirectory, "bin", configuration, "CustomBackgrounds.dll"));
        string decoderOutput = Path.Combine(root, "Blasphemous.CustomBackgrounds.Gif", "bin", configuration);
        byte[] decoderOutputDll = File.ReadAllBytes(Path.Combine(decoderOutput, "Blasphemous.CustomBackgrounds.Gif.dll"));
        byte[] decoderOutputNotice = File.ReadAllBytes(Path.Combine(decoderOutput, "THIRD-PARTY-NOTICES.txt"));
        using (var stream = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            string[] names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToArray();
            Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain(names, name => name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
                || name.IndexOf("Tests", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("TestMod", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("xunit", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.Equal(
                new[]
                {
                    "lib/net35/Blasphemous.CustomBackgrounds.Gif.dll",
                    "lib/net35/CustomBackgrounds.dll",
                    "lib/net35/CustomBackgrounds.xml"
                },
                names.Where(name => name.StartsWith("lib/", StringComparison.Ordinal)).OrderBy(name => name, StringComparer.Ordinal).ToArray());
            Assert.Equal(modOutput, ReadEntry(archive, "lib/net35/CustomBackgrounds.dll"));
            Assert.Equal(decoderOutputDll, ReadEntry(archive, "lib/net35/Blasphemous.CustomBackgrounds.Gif.dll"));
            // The top-level package notice is the decoder's complete binary-distribution notice,
            // not a shortened pointer. The game ZIP separately places its copy under data/.
            Assert.Equal(decoderOutputNotice, ReadEntry(archive, "THIRD-PARTY-NOTICES.txt"));

            ZipArchiveEntry nuspec = Assert.Single(archive.Entries.Where(
                entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase)));
            var embedded = new XmlDocument();
            using (Stream nuspecStream = nuspec.Open())
                embedded.Load(nuspecStream);
            Assert.Equal(expectedDependencies, ReadDependencyIds(embedded).OrderBy(id => id, StringComparer.Ordinal).ToArray());
        }
    }

    [Fact]
    public void TestModVerificationArchive_StillHasExactlyItsTwoPlugins_AndNoTransitiveDecoderInOutput()
    {
        string root = RepoRoot();
        string configuration = ConfigurationName();
        string modDirectory = Path.Combine(root, "Blasphemous.CustomBackgrounds");
        string testModDirectory = Path.Combine(root, "Blasphemous.CustomBackgrounds.TestMod");
        string archivePath = Assert.Single(Directory.GetFiles(
            Path.Combine(testModDirectory, "publish"), "*.zip", SearchOption.TopDirectoryOnly));
        byte[] testModOutput = File.ReadAllBytes(Path.Combine(
            testModDirectory, "bin", configuration, "Blasphemous.CustomBackgrounds.TestMod.dll"));
        byte[] modOutput = File.ReadAllBytes(Path.Combine(modDirectory, "bin", configuration, "CustomBackgrounds.dll"));

        using (var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            Assert.Equal(
                new[] { "plugins/Blasphemous.CustomBackgrounds.TestMod.dll", "plugins/CustomBackgrounds.dll" },
                archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).OrderBy(name => name, StringComparer.Ordinal).ToArray());
            Assert.Equal(testModOutput, ReadEntry(archive, "plugins/Blasphemous.CustomBackgrounds.TestMod.dll"));
            Assert.Equal(modOutput, ReadEntry(archive, "plugins/CustomBackgrounds.dll"));
            Assert.Null(archive.GetEntry("plugins/Blasphemous.CustomBackgrounds.Gif.dll"));
        }

        string[] outputFiles = Directory.GetFiles(
            Path.Combine(testModDirectory, "bin", configuration), "*", SearchOption.AllDirectories);
        Assert.DoesNotContain(outputFiles, path => Path.GetFileName(path).StartsWith(
            "Blasphemous.CustomBackgrounds.Gif", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(outputFiles, path => string.Equals(
            Path.GetFileName(path), "THIRD-PARTY-NOTICES.txt", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] ReadNuspecDependencyIds(string path)
    {
        var document = new XmlDocument();
        document.Load(path);
        return ReadDependencyIds(document);
    }

    private static string[] ReadDependencyIds(XmlDocument document)
    {
        Assert.NotNull(document.DocumentElement);
        var namespaces = new XmlNamespaceManager(document.NameTable);
        namespaces.AddNamespace("n", document.DocumentElement.NamespaceURI);
        XmlNodeList? dependencies = document.SelectNodes("//n:dependency", namespaces);
        Assert.NotNull(dependencies);
        var ids = new List<string>();
        foreach (XmlNode dependency in dependencies)
            ids.Add(((XmlElement)dependency).GetAttribute("id"));
        return ids.ToArray();
    }

    private static byte[] ReadEntry(ZipArchive archive, string path)
    {
        ZipArchiveEntry entry = archive.GetEntry(path);
        Assert.NotNull(entry);
        using (Stream input = entry.Open())
        using (var output = new MemoryStream())
        {
            input.CopyTo(output);
            return output.ToArray();
        }
    }

    private static string ConfigurationName()
    {
        // Tests are invoked from bin/<Configuration>/net48 (or a framework subfolder).
        DirectoryInfo directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        while (directory != null)
        {
            if (string.Equals(directory.Name, "Release", StringComparison.OrdinalIgnoreCase)
                || string.Equals(directory.Name, "Debug", StringComparison.OrdinalIgnoreCase))
                return directory.Name;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Could not determine the test build configuration from " + AppContext.BaseDirectory);
    }

    private static string RepoRoot()
    {
        DirectoryInfo directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Blasphemous.CustomBackgrounds.sln")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException("Could not locate the repository root from " + AppContext.BaseDirectory);
    }
}
