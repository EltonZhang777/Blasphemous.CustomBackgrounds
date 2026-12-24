using Blasphemous.CustomBackgrounds.Music.Core;
using System;
using System.IO;
using System.Threading;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class MusicWorkerTests
{
    [Fact]
    public void ThreadedLoader_ValidWav_ReadsOnWorkerDeliversOwnedBytesAndDisposesIdempotently()
    {
        string root = Path.Combine(Path.GetTempPath(), "custom-backgrounds-music-worker-" + Guid.NewGuid().ToString("N"));
        string dataDirectory = Path.Combine(root, "mod-data");
        string directory = Path.Combine(dataDirectory, "tones");
        string path = Path.Combine(directory, "tone.wav");
        Directory.CreateDirectory(directory);
        try
        {
            byte[] expected = MusicTestData.PcmWav(new short[64], 8000, 1, 16);
            File.WriteAllBytes(path, expected);
            MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(
                "mod/tone",
                "mod",
                dataDirectory,
                MusicDeclarationParseResult.Declared("tones/tone.wav", MusicPlayback.Loop, false));
            Assert.Equal(MusicDeclarationState.Valid, registration.State);
            Assert.Equal(path, registration.FullPath);

            ManualResetEventSlim delivered = new ManualResetEventSlim(false);
            MusicLoadAttemptToken? token = null;
            MusicAssetResult? result = null;
            int callbackThread = -1;
            ThreadedMusicAssetLoader loader = new ThreadedMusicAssetLoader();
            IMusicAssetPreparation preparation = loader.BeginLoad(
                new MusicLoadRequest("mod/tone", 7, registration),
                (attempt, assetResult) =>
                {
                    callbackThread = Thread.CurrentThread.ManagedThreadId;
                    token = attempt;
                    result = assetResult;
                    delivered.Set();
                });

            Assert.True(delivered.Wait(TimeSpan.FromSeconds(10)), "the production worker did not deliver a result.");
            Assert.NotNull(token);
            Assert.Equal("mod/tone", token!.BackgroundId);
            Assert.Equal(7L, token.Generation);
            Assert.NotEqual(Thread.CurrentThread.ManagedThreadId, callbackThread);
            Assert.NotNull(result);
            Assert.True(result!.IsSuccess, result.Error);
            Assert.Null(result.Error);
            Assert.True(result.WorkerMilliseconds >= 0.0);
            Assert.Equal(64, result.Asset.MediaInfo.FrameCount);
            Assert.Equal(0.008, result.Asset.MediaInfo.DurationSeconds, 10);
            Assert.Equal(expected, result.Asset.Data);

            // The worker copied the source into its own managed owner before delivery.
            File.Delete(path);
            Assert.Equal(expected, result.Asset.Data);
            preparation.Cancel();
            Assert.False(result.Asset.IsDisposed, "a late cancel does not bypass the coordinator's ownership of a delivered result.");
            PreparedMusicAsset asset = result.Asset;
            result.Dispose();
            Assert.True(asset.IsDisposed);
            Assert.Throws<ObjectDisposedException>(() => asset.Data);
            result.Dispose();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void ThreadedLoader_RenamedNonMp3_FailsValidationOnWorkerWithoutAsset()
    {
        string root = Path.Combine(Path.GetTempPath(), "custom-backgrounds-music-worker-" + Guid.NewGuid().ToString("N"));
        string dataDirectory = Path.Combine(root, "mod-data");
        Directory.CreateDirectory(dataDirectory);
        try
        {
            File.WriteAllBytes(Path.Combine(dataDirectory, "renamed.mp3"), new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 1, 2, 3, 4, 5, 6, 7 });
            MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(
                "mod/renamed",
                "mod",
                dataDirectory,
                MusicDeclarationParseResult.Declared("renamed.mp3", MusicPlayback.Once, false));
            Assert.Equal(MusicDeclarationState.Valid, registration.State);

            ManualResetEventSlim delivered = new ManualResetEventSlim(false);
            MusicAssetResult? result = null;
            int callbackThread = -1;
            new ThreadedMusicAssetLoader().BeginLoad(
                new MusicLoadRequest("mod/renamed", 1, registration),
                (attempt, assetResult) =>
                {
                    callbackThread = Thread.CurrentThread.ManagedThreadId;
                    result = assetResult;
                    delivered.Set();
                });

            Assert.True(delivered.Wait(TimeSpan.FromSeconds(10)), "the production worker did not deliver a validation failure.");
            Assert.NotNull(result);
            Assert.False(result!.IsSuccess);
            Assert.Null(result.Asset);
            Assert.Contains("invalid MP3", result.Error);
            Assert.Contains("renamed.mp3", result.Error);
            Assert.True(result.WorkerMilliseconds >= 0.0);
            Assert.NotEqual(Thread.CurrentThread.ManagedThreadId, callbackThread);
            result.Dispose();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void ThreadedLoader_MissingFile_FailsSoftlyOnWorker()
    {
        string dataDirectory = Path.Combine(Path.GetTempPath(), "custom-backgrounds-music-worker-" + Guid.NewGuid().ToString("N"), "mod-data");
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve(
            "mod/missing",
            "mod",
            dataDirectory,
            MusicDeclarationParseResult.Declared("missing.wav", MusicPlayback.Once, false));
        Assert.Equal(MusicDeclarationState.Valid, registration.State);
        ManualResetEventSlim delivered = new ManualResetEventSlim(false);
        MusicAssetResult? result = null;
        new ThreadedMusicAssetLoader().BeginLoad(
            new MusicLoadRequest("mod/missing", 1, registration),
            (attempt, assetResult) =>
            {
                result = assetResult;
                delivered.Set();
            });
        Assert.True(delivered.Wait(TimeSpan.FromSeconds(10)));
        Assert.NotNull(result);
        Assert.False(result!.IsSuccess);
        Assert.Null(result.Asset);
        Assert.Contains("missing.wav", result.Error);
        Assert.Contains("unable to read", result.Error);
    }
}
