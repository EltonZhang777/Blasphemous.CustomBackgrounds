using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifManagedPresentationHarness;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Deterministic managed tests of the exact assembler that the production Unity shell calls.
/// A fake resource factory stands in only for native Texture2D/Sprite operations; native
/// Unity behavior (pixels uploaded, pivot/PPU sampling, destruction) remains a real-engine gate.
/// </summary>
public class GifPresentationAssemblyTests
{
    private static byte[] VariableThreeFrameGif(int loopCount = 0)
    {
        return Builder(2, 1).GlobalPalette(RgbPalette).Loop(loopCount)
            .GraphicControl(3).Frame(new byte[] { 0, 1 })
            .GraphicControl(7).Frame(new byte[] { 1, 2 })
            .GraphicControl(100).Frame(new byte[] { 2, 3 })
            .Build();
    }

    [Fact]
    public void Build_MultiFrameInfinite_CreatesFullLogicalCanvasTextureAndSpriteForEveryFrameBeforeCommit()
    {
        byte[] gif = VariableThreeFrameGif();
        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan plan);
        Sprite[] expectedSprites = CreateSprites(3);
        var factory = new FakeGifResourceFactory(expectedSprites);
        Sprite[] spritesAtCommit = null!;
        FrameSchedule scheduleAtCommit = null!;
        FrameRepetition repetitionAtCommit = null!;
        int eventsAtCommit = -1;

        AnimationInfo animation = GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
            decoded,
            plan,
            factory,
            (sprites, schedule, repetition) =>
            {
                spritesAtCommit = sprites;
                scheduleAtCommit = schedule;
                repetitionAtCommit = repetition;
                eventsAtCommit = factory.Events.Count;
                return new AnimationInfo(sprites, schedule, repetition);
            });

        List<string> expectedEvents = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            expectedEvents.Add("CreateTexture:" + i + ":2x1");
            expectedEvents.Add("SetPoint:" + i);
            expectedEvents.Add("Load:" + i);
            expectedEvents.Add("Apply:" + i);
            expectedEvents.Add("CreateSprite:" + i + ":2x1:texture" + i);
        }
        Assert.Equal(expectedEvents, factory.Events);
        Assert.Equal(expectedEvents.Count, eventsAtCommit);
        Assert.Equal(0, decoded.Frames[0].Index);
        Assert.Equal(1, decoded.Frames[1].Index);
        Assert.Equal(2, decoded.Frames[2].Index);
        Assert.Equal(3, factory.Textures.Count);
        Assert.Equal(3, factory.LoadCalls);
        Assert.Equal(3, factory.SpriteCalls);
        for (int i = 0; i < 3; i++)
        {
            FakeGifTexture texture = factory.Textures[i];
            Assert.Equal(2, texture.Width);
            Assert.Equal(1, texture.Height);
            Assert.True(texture.PointFilter);
            Assert.True(texture.Applied);
            Assert.False(texture.Destroyed);
            Assert.Same(expectedSprites[i], texture.Sprite);
            byte[] expectedUpload = GifTextureUploadPolicy.CreateUnityUploadBuffer(decoded.Frames[i]);
            Assert.Equal(expectedUpload, factory.UploadCopies[i]);
            Assert.Equal(expectedUpload, texture.LoadedBytes);
            Assert.NotNull(factory.UploadReferences[i]);
            Assert.All(factory.UploadReferences[i], value => Assert.Equal((byte)0, value));
        }
        Assert.NotSame(factory.UploadReferences[0], factory.UploadReferences[1]);
        Assert.NotSame(factory.UploadReferences[1], factory.UploadReferences[2]);

        Assert.Same(spritesAtCommit, animation.Sprites);
        Assert.Same(scheduleAtCommit, animation.Schedule);
        Assert.Same(repetitionAtCommit, animation.Repetition);
        Assert.Same(FrameRepetition.Infinite, animation.Repetition);
        Assert.True(animation.Repetition.IsInfinite);
        Assert.Equal(new[] { 0.03d, 0.07d, 1.0d }, new[]
        {
            animation.Schedule.GetDelaySeconds(0),
            animation.Schedule.GetDelaySeconds(1),
            animation.Schedule.GetDelaySeconds(2)
        });
        Assert.Throws<InvalidOperationException>(() => animation.SecondsPerFrame);
        for (int i = 0; i < 3; i++)
            Assert.Same(expectedSprites[i], animation.Sprites[i]);
        Assert.DoesNotContain(factory.Events, item => item.StartsWith("Destroy", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_SpriteCreationFailureOnThirdFrame_DestroysEveryCreatedResourceInReverseOrder_NoResult()
    {
        byte[] gif = VariableThreeFrameGif();
        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan plan);
        var factory = new FakeGifResourceFactory(CreateSprites(3)) { ThrowOnSpriteIndex = 2 };
        bool commitCalled = false;

        FakePresentationFailure failure = Assert.Throws<FakePresentationFailure>(() =>
            GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
                decoded, plan, factory,
                (sprites, schedule, repetition) =>
                {
                    commitCalled = true;
                    return new AnimationInfo(sprites, schedule, repetition);
                }));

        Assert.Equal("injected sprite creation failure 2", failure.Message);
        Assert.False(commitCalled);
        Assert.Equal(new[]
        {
            "CreateTexture:0:2x1", "SetPoint:0", "Load:0", "Apply:0", "CreateSprite:0:2x1:texture0",
            "CreateTexture:1:2x1", "SetPoint:1", "Load:1", "Apply:1", "CreateSprite:1:2x1:texture1",
            "CreateTexture:2:2x1", "SetPoint:2", "Load:2", "Apply:2", "CreateSprite:2:2x1:texture2",
            "DestroyTexture:2", "DestroySprite:1", "DestroyTexture:1", "DestroySprite:0", "DestroyTexture:0"
        }, factory.Events);
        Assert.Equal(3, factory.Textures.Count);
        Assert.All(factory.Textures, texture => Assert.True(texture.Destroyed));
        Assert.Equal(2, factory.ReturnedSprites.Count);
        Assert.Equal(3, factory.UploadReferences.Count);
        Assert.All(factory.UploadReferences, buffer => Assert.All(buffer, value => Assert.Equal((byte)0, value)));
    }

    [Fact]
    public void Build_UploadFailureOnSecondFrame_DestroysPriorAndTentativeResources_AndClearsLiveUploadBuffer()
    {
        byte[] gif = VariableThreeFrameGif();
        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan plan);
        var factory = new FakeGifResourceFactory(CreateSprites(3)) { ThrowOnLoadIndex = 1 };
        bool commitCalled = false;

        FakePresentationFailure failure = Assert.Throws<FakePresentationFailure>(() =>
            GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
                decoded, plan, factory,
                (sprites, schedule, repetition) =>
                {
                    commitCalled = true;
                    return new AnimationInfo(sprites, schedule, repetition);
                }));

        Assert.Equal("injected upload failure 1", failure.Message);
        Assert.False(commitCalled);
        Assert.Equal(new[]
        {
            "CreateTexture:0:2x1", "SetPoint:0", "Load:0", "Apply:0", "CreateSprite:0:2x1:texture0",
            "CreateTexture:1:2x1", "SetPoint:1", "Load:1",
            "DestroyTexture:1", "DestroySprite:0", "DestroyTexture:0"
        }, factory.Events);
        Assert.Equal(2, factory.Textures.Count);
        Assert.All(factory.Textures, texture => Assert.True(texture.Destroyed));
        Assert.Single(factory.ReturnedSprites);
        Assert.Equal(2, factory.UploadReferences.Count);
        // The first upload was cleared immediately after its successful native copy; the live
        // second-frame buffer is cleared by the rollback catch without retaining any reference.
        Assert.All(factory.UploadReferences, buffer => Assert.All(buffer, value => Assert.Equal((byte)0, value)));
        Assert.Equal(GifTextureUploadPolicy.CreateUnityUploadBuffer(decoded.Frames[0]), factory.UploadCopies[0]);
        Assert.Equal(GifTextureUploadPolicy.CreateUnityUploadBuffer(decoded.Frames[1]), factory.UploadCopies[1]);
    }

    [Fact]
    public void Build_AnimationConstructionFailureAfterAllFrames_DestroysSpritesBeforeTheirTextures_AndClearsUploads()
    {
        byte[] gif = VariableThreeFrameGif();
        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan plan);
        var factory = new FakeGifResourceFactory(CreateSprites(3));
        int callbacks = 0;

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
                decoded, plan, factory,
                (sprites, schedule, repetition) =>
                {
                    callbacks++;
                    Assert.Equal(3, factory.Events.FindAll(item => item.StartsWith("CreateSprite", StringComparison.Ordinal)).Count);
                    throw new InvalidOperationException("injected final animation construction failure");
                }));

        Assert.Equal("injected final animation construction failure", failure.Message);
        Assert.Equal(1, callbacks);
        Assert.Equal(new[]
        {
            "DestroySprite:2", "DestroyTexture:2", "DestroySprite:1", "DestroyTexture:1", "DestroySprite:0", "DestroyTexture:0"
        }, factory.Events.GetRange(factory.Events.Count - 6, 6));
        Assert.Equal(3, factory.ReturnedSprites.Count);
        Assert.Equal(3, factory.Textures.Count);
        Assert.All(factory.Textures, texture => Assert.True(texture.Destroyed));
        Assert.All(factory.UploadReferences, buffer => Assert.All(buffer, value => Assert.Equal((byte)0, value)));
        Assert.DoesNotContain(factory.Events, item => item.StartsWith("DestroySprite:-1", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_RejectsPlanThatDoesNotCoverEveryFrameBeforeAcquiringAnyResource()
    {
        byte[] gif = VariableThreeFrameGif();
        GifDecodeResult decoded = DecodeThroughImport(gif, out AnimationImportPlan validPlan);
        var incompletePlan = new AnimationImportPlan(
            AnimationContentKind.Gif89a, 2, 1, 2, 1, null, null, 2, 0.1f, new AnimationCell[0]);
        var factory = new FakeGifResourceFactory(CreateSprites(3));
        bool commitCalled = false;

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            GifAnimationAssembler.Build<FakeGifTexture, Sprite, AnimationInfo>(
                decoded, incompletePlan, factory,
                (sprites, schedule, repetition) =>
                {
                    commitCalled = true;
                    return new AnimationInfo(sprites, schedule, repetition);
                }));

        Assert.Contains("does not describe every composed frame", failure.Message);
        Assert.False(commitCalled);
        Assert.Empty(factory.Events);
        Assert.Empty(factory.Textures);
        Assert.Empty(factory.UploadReferences);
        Assert.Empty(factory.ReturnedSprites);
    }

    [Fact]
    public void ManagedImport_WithExplicitControlledLimits_ChecksCumulativeDecodedMemoryAtThirdInfiniteFrame()
    {
        byte[] gif = VariableThreeFrameGif();
        AnimationImportPlan signaturePlan = SignaturePlan(gif);
        // Each 2x1 composed RGBA canvas is 8 bytes, each index image is 2 bytes, and LZW scratch
        // is 16384 bytes. Before frame 2: retained two frames 16 + new output 8 + indices 2 + scratch.
        const long exactPeak = 16 + 8 + 2 + 16384;
        var exact = new GifDecodeLimits(2, 1, 3, gif.Length, exactPeak);

        GifDecodeResult decoded = AnimationImportAdapter.DecodeGifForImport(
            gif, signaturePlan, BackgroundName, FileName, exact, out AnimationImportPlan plan);
        Assert.True(decoded.IsSuccess, decoded.Error?.ToString());
        Assert.Equal(3, decoded.Frames.Count);
        Assert.Equal(3, plan.FrameCount);
        Assert.Equal(new GifLoopCount(0), decoded.Repetition);
        Assert.Null(plan.SecondsPerFrame);

        var oneByteLess = new GifDecodeLimits(2, 1, 3, gif.Length, exactPeak - 1);
        AnimationImportPlan failedPlan = null!;
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportAdapter.DecodeGifForImport(gif, signaturePlan, BackgroundName, FileName, oneByteLess, out failedPlan));
        Assert.Null(failedPlan);
        Assert.Equal(AnimationImportFailureKind.GifBudgetExceeded, error.FailureKind);
        Assert.Equal(GifDecodeFailureKind.BudgetExceeded, error.GifError.Kind);
        Assert.Equal("DecodedMemoryBytesExceeded", error.GifError.Cause);
        Assert.Equal(GifDecodeLimit.DecodedMemoryBytes, error.GifError.Limit);
        Assert.Equal("MaxDecodedMemoryBytes", error.GifError.LimitName);
        Assert.Equal(exactPeak, error.GifError.ObservedValue);
        Assert.Equal(exactPeak - 1, error.GifError.AllowedValue);
        Assert.Equal(2, error.GifError.FrameIndex);
        Assert.Contains("frame index 2", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void ManagedImport_ExplicitFrameBudgetRejectsThirdInfiniteFrameWithoutReturningPartialPlan()
    {
        byte[] gif = VariableThreeFrameGif();
        var twoFramesOnly = new GifDecodeLimits(2, 1, 2, gif.Length, long.MaxValue);

        AnimationImportPlan plan = null!;
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportAdapter.DecodeGifForImport(
                gif, SignaturePlan(gif), BackgroundName, FileName, twoFramesOnly, out plan));

        Assert.Null(plan);
        Assert.Equal(AnimationImportFailureKind.GifBudgetExceeded, error.FailureKind);
        Assert.Equal("FrameCountExceeded", error.GifError.Cause);
        Assert.Equal(3L, error.GifError.ObservedValue);
        Assert.Equal(2L, error.GifError.AllowedValue);
        Assert.Equal(2, error.GifError.FrameIndex);
        Assert.Contains("BudgetExceeded [FrameCountExceeded]", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void ManagedImport_DefaultPathHasExplicitFiniteUnapprovedDevFrameCeiling_NotTheOldTracerOne()
    {
        GifDecodeLimits development = GifImportCeilings.CreateDevelopmentLimits();
        Assert.Equal(256, development.MaxFrameCount);
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette);
        for (int i = 0; i < development.MaxFrameCount + 1; i++)
            builder.Frame(new byte[] { 0 });
        byte[] gif = builder.Build();

        AnimationImportPlan plan = null!;
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out plan));

        Assert.Null(plan);
        Assert.Equal(AnimationImportFailureKind.GifBudgetExceeded, error.FailureKind);
        Assert.Equal("FrameCountExceeded", error.GifError.Cause);
        Assert.Equal((long)development.MaxFrameCount + 1, error.GifError.ObservedValue);
        Assert.Equal((long)development.MaxFrameCount, error.GifError.AllowedValue);
        Assert.Equal(development.MaxFrameCount, error.GifError.FrameIndex);
    }
}
