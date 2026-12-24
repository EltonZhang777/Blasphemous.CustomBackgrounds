using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;
using static Blasphemous.CustomBackgrounds.Tests.Gif.GifTestData;

namespace Blasphemous.CustomBackgrounds.Tests.Gif;

/// <summary>
/// Deterministic net48 checks for the production GIF adapter's managed planning and
/// diagnostics. No Unity object is created or destroyed here: actual Texture2D/Sprite
/// materialization is isolated in CreateGifAnimation and is a real-engine gate.
/// </summary>
public class GifAnimationAdapterTests
{
    private const string BackgroundName = "Crimson Vue";
    private const string FileName = "crimson.png";

    private static AnimationImportPlan SignaturePlan(byte[] bytes, string fileName = FileName)
    {
        return AnimationImportPolicy.Evaluate(
            new AnimationImportRequest(BackgroundName, fileName, bytes, null, null, null));
    }

    [Theory]
    [InlineData("GIF87a")]
    [InlineData("GIF89a")]
    public void ActualManagedImport_DecodesByBytesRegardlessOfExtension_AndUsesLogicalCanvasForEveryDimension(string signature)
    {
        AnimationContentKind expectedKind = signature == "GIF87a" ? AnimationContentKind.Gif87a : AnimationContentKind.Gif89a;
        // The frame rectangle is only 2x2 inside a 5x4 logical canvas, and the filename is .png.
        byte[] gif = Builder(5, 4, gif89: signature == "GIF89a").GlobalPalette(RgbPalette)
            .GraphicControl(7).Loop(3)
            .Frame(new byte[] { 0, 1, 2, 3 }, left: 1, top: 2, frameWidth: 2, frameHeight: 2)
            .Build();
        Assert.Equal(expectedKind, AnimationImportPolicy.Classify(gif, FileName));

        AnimationImportPlan signaturePlan = SignaturePlan(gif);
        Assert.Null(signaturePlan.FrameCount);
        GifDecodeResult decoded = AnimationImportAdapter.DecodeGifForImport(
            gif, signaturePlan, BackgroundName, FileName, out AnimationImportPlan plan);

        Assert.True(decoded.IsSuccess);
        Assert.Equal(expectedKind, plan.ContentKind);
        Assert.True(plan.IsGif);
        Assert.Equal(5, plan.DecodedWidth);
        Assert.Equal(4, plan.DecodedHeight);
        Assert.Equal(5, plan.FrameWidth);
        Assert.Equal(4, plan.FrameHeight);
        Assert.Equal(1, plan.FrameCount);
        Assert.Null(plan.Columns);
        Assert.Null(plan.Rows);
        Assert.Empty(plan.Cells);
        Assert.Equal(0.07f, plan.SecondsPerFrame);
        Assert.Equal(5, decoded.CanvasWidth);
        Assert.Equal(4, decoded.CanvasHeight);
        Assert.Single(decoded.Frames);
        Assert.Equal(5, decoded.Frames[0].CanvasWidth);
        Assert.Equal(4, decoded.Frames[0].CanvasHeight);
        Assert.Equal(new GifFrameDelay(7), decoded.Frames[0].Delay);
        Assert.Equal(new GifLoopCount(3), decoded.Repetition);
        Assert.Equal(5 * 4 * 4, decoded.Frames[0].CopyRgbaPixels().Length);
    }

    public static IEnumerable<object[]> RawLoopCases()
    {
        yield return new object[] { false, 0 };
        yield return new object[] { true, 0 };
        yield return new object[] { true, 1 };
        yield return new object[] { true, 2 };
        yield return new object[] { true, 65535 };
    }

    [Theory]
    [MemberData(nameof(RawLoopCases))]
    public void SingleFrameTracer_IsEndlessSteadyHold_WhileRawRepetitionRemainsDistinct(bool present, int count)
    {
        GifBuilder builder = Builder(2, 1).GlobalPalette(RgbPalette);
        if (present)
            builder.Loop(count);
        byte[] gif = builder.Frame(new byte[] { 0, 1 }).Build();
        GifDecodeResult raw = Decode(gif);

        GifDecodeResult decoded = AnimationImportAdapter.DecodeGifForImport(
            gif, SignaturePlan(gif), BackgroundName, FileName, out AnimationImportPlan plan);
        FrameRepetition presentation = GifAnimationImportPolicy.GetSingleFrameRepetition(raw.Repetition);
        FrameSchedule schedule = GifAnimationImportPolicy.CreateSingleFrameSchedule(raw.Frames[0]);

        Assert.Equal(present, raw.Repetition.IsPresent);
        Assert.Equal(present, decoded.Repetition.IsPresent);
        if (present)
            Assert.Equal(count, decoded.Repetition.Count);
        else
            Assert.Equal(GifLoopCount.Absent, decoded.Repetition);
        // #48 holds the one-shot tracer indefinitely at the shared animated pivot. It neither
        // rewrites raw repetition nor claims to play authored finite passes (#49/#50).
        Assert.Equal(FrameRepetition.Infinite, presentation);
        Assert.True(presentation.IsInfinite);
        Assert.Equal(1, schedule.FrameCount);
        Assert.Equal(0.1d, schedule.GetDelaySeconds(0));
        Assert.Equal(1, plan.FrameCount);
        Assert.Equal(0.1f, plan.SecondsPerFrame);
    }

    public static IEnumerable<object[]> DelayCases()
    {
        yield return new object[] { null!, 0.1d };
        yield return new object[] { 0, 0.1d };
        yield return new object[] { 1, 0.1d };
        yield return new object[] { 2, 0.02d };
        yield return new object[] { 7, 0.07d };
        yield return new object[] { 100, 1d };
        yield return new object[] { 65535, 655.35d };
    }

    [Theory]
    [MemberData(nameof(DelayCases))]
    public void SingleFrameTracer_AppliesCompatibilityDelayWithoutRewritingRawMetadata(int? rawDelayCentiseconds, double expectedSeconds)
    {
        GifBuilder builder = Builder(1, 1).GlobalPalette(RgbPalette);
        if (rawDelayCentiseconds.HasValue)
            builder.GraphicControl(rawDelayCentiseconds.Value);
        byte[] gif = builder.Frame(new byte[] { 0 }).Build();

        GifDecodeResult decoded = AnimationImportAdapter.DecodeGifForImport(
            gif, SignaturePlan(gif), BackgroundName, FileName, out AnimationImportPlan plan);

        Assert.True(decoded.Frames[0].Delay.IsPresent == rawDelayCentiseconds.HasValue);
        if (rawDelayCentiseconds.HasValue)
            Assert.Equal(rawDelayCentiseconds.Value, decoded.Frames[0].Delay.Centiseconds);
        Assert.Equal(expectedSeconds, GifAnimationImportPolicy.GetSingleFrameHoldSeconds(decoded.Frames[0].Delay));
        Assert.Equal(expectedSeconds, GifAnimationImportPolicy.CreateSingleFrameSchedule(decoded.Frames[0]).GetDelaySeconds(0));
        Assert.Equal((float)expectedSeconds, plan.SecondsPerFrame);
        Assert.Equal(FrameRepetition.Infinite, GifAnimationImportPolicy.GetSingleFrameRepetition(decoded.Repetition));
    }

    [Fact]
    public void PresentationPolicy_RejectsNullAndWrongKindsInsteadOfInventingAPlan()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        AnimationImportPlan signaturePlan = SignaturePlan(gif);
        GifDecodeResult decoded = Decode(gif);

        Assert.Throws<ArgumentNullException>(() => GifAnimationImportPolicy.CreateSingleFramePlan(null, decoded));
        Assert.Throws<ArgumentNullException>(() => GifAnimationImportPolicy.CreateSingleFramePlan(signaturePlan, null));
        Assert.Throws<ArgumentException>(() => GifAnimationImportPolicy.CreateSingleFramePlan(signaturePlan, Decode(new byte[] { 1, 2 })));
        Assert.Throws<ArgumentException>(() => GifAnimationImportPolicy.CreateSingleFramePlan(
            new AnimationImportPlan(AnimationContentKind.NonGifRaster, null, null, null, null, null, null, null, null, new AnimationCell[0]), decoded));
        Assert.Throws<ArgumentNullException>(() => GifAnimationImportPolicy.CreateSingleFrameSchedule(null));
    }

    [Fact]
    public void ActualDevelopmentCeilings_AreExplicitUnapprovedValuesOnOneReplaceableSeam()
    {
        GifDecodeLimits limits = GifImportCeilings.CreateDevelopmentLimits();

        Assert.Equal(4096, limits.MaxCanvasWidth);
        Assert.Equal(4096, limits.MaxCanvasHeight);
        Assert.Equal(1, limits.MaxFrameCount);
        Assert.Equal(16L * 1024L * 1024L, limits.MaxEncodedInputBytes);
        Assert.Equal(128L * 1024L * 1024L, limits.MaxDecodedMemoryBytes);
        // The actual managed imports exercise these values at the boundary: see the 4097-pixel
        // canvas and two-frame cases below. No runtime switch changes the decoder or its limits.
    }

    [Fact]
    public void PublishedFailureKindValues_RemainStable_WhenGifCategoriesAreAppended()
    {
        Assert.Equal(0, (int)AnimationImportFailureKind.MissingAsset);
        Assert.Equal(1, (int)AnimationImportFailureKind.InvalidOrUnsupportedGif);
        Assert.Equal(2, (int)AnimationImportFailureKind.ImageDecodeFailed);
        Assert.Equal(3, (int)AnimationImportFailureKind.MissingAnimationImportInfo);
        Assert.Equal(4, (int)AnimationImportFailureKind.InvalidAnimationImportInfo);
        Assert.Equal(5, (int)AnimationImportFailureKind.MisplacedAnimationImportInfo);
        Assert.Equal(6, (int)AnimationImportFailureKind.InvalidGridDimensions);
        Assert.Equal(7, (int)AnimationImportFailureKind.GifDecodingUnavailable);
        Assert.Equal(8, (int)AnimationImportFailureKind.InvalidBackgroundConfiguration);
        Assert.Equal(9, (int)AnimationImportFailureKind.InvalidGifStructure);
        Assert.Equal(10, (int)AnimationImportFailureKind.GifBudgetExceeded);
        Assert.Equal(11, (int)AnimationImportFailureKind.UnsupportedGifFeature);
    }

    [Fact]
    public void ExistingExceptionConstructors_RemainPublic_WhileGifDiagnosticWiringIsInternal()
    {
        Type exceptionType = typeof(AnimationImportException);
        Type[][] legacyShapes =
        {
            new[] { typeof(AnimationImportFailureKind), typeof(string), typeof(string), typeof(string), typeof(string) },
            new[] { typeof(AnimationImportFailureKind), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Exception) }
        };
        foreach (Type[] shape in legacyShapes)
        {
            ConstructorInfo legacy = exceptionType.GetConstructor(shape);
            Assert.NotNull(legacy);
            Assert.True(legacy.IsPublic);
        }

        Type[] diagnosticShape =
        {
            typeof(AnimationImportFailureKind), typeof(string), typeof(string), typeof(string), typeof(string), typeof(Exception), typeof(GifDecodeError)
        };
        Assert.Null(exceptionType.GetConstructor(diagnosticShape));
        ConstructorInfo diagnostic = exceptionType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null, diagnosticShape, null);
        Assert.NotNull(diagnostic);
        Assert.True(diagnostic.IsAssembly);

        PropertyInfo gifError = exceptionType.GetProperty("GifError", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(gifError);
        Assert.False(gifError.GetMethod.IsPublic);
        Assert.True(gifError.GetMethod.IsAssembly);
    }

    [Fact]
    public void ActualManagedImport_DevelopmentCanvasCeilingFailure_IsContextualStructuredBudgetWithNoPlan()
    {
        byte[] gif = Builder(4097, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Build();
        AnimationImportPlan signaturePlan = SignaturePlan(gif);

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, signaturePlan, BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.GifBudgetExceeded, error.FailureKind);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Null(error.SettingName);
        Assert.Null(error.InnerException);
        Assert.NotNull(error.GifError);
        Assert.Equal(GifDecodeFailureKind.BudgetExceeded, error.GifError.Kind);
        Assert.Equal("CanvasWidthExceeded", error.GifError.Cause);
        Assert.Equal(GifDecodeLimit.CanvasWidth, error.GifError.Limit);
        Assert.Equal("MaxCanvasWidth", error.GifError.LimitName);
        Assert.Equal(4097L, error.GifError.ObservedValue);
        Assert.Equal(4096L, error.GifError.AllowedValue);
        Assert.Equal(6, error.GifError.EncodedByteOffset);
        Assert.Contains("Animated background `Crimson Vue`, file `crimson.png`", error.Message);
        Assert.Contains("GIF budget error", error.Message);
        Assert.Contains("BudgetExceeded", error.Message);
        Assert.Contains("[CanvasWidthExceeded]", error.Message);
        Assert.Contains("at encoded byte offset 6", error.Message);
        Assert.Contains("budget MaxCanvasWidth, observed 4097, allowed 4096", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
        Assert.Contains("no raster fallback", error.Message);
        Assert.Contains("placeholder", error.Message);
    }

    [Fact]
    public void ActualManagedImport_SecondFrameAtDevelopmentCountCeiling_IsBudgetNotSilentSingleFrameSuccess()
    {
        byte[] gif = Builder(1, 1).GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0 }).Frame(new byte[] { 1 }).Build();

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.GifBudgetExceeded, error.FailureKind);
        Assert.Equal(GifDecodeFailureKind.BudgetExceeded, error.GifError.Kind);
        Assert.Equal("FrameCountExceeded", error.GifError.Cause);
        Assert.Equal(GifDecodeLimit.FrameCount, error.GifError.Limit);
        Assert.Equal(2L, error.GifError.ObservedValue);
        Assert.Equal(1L, error.GifError.AllowedValue);
        Assert.Equal(1, error.GifError.FrameIndex);
        Assert.Contains("frame index 1", error.Message);
        Assert.Contains("budget MaxFrameCount, observed 2, allowed 1", error.Message);
        Assert.Contains(BackgroundName, error.Message);
        Assert.Contains(FileName, error.Message);
    }

    [Fact]
    public void ActualManagedImport_TruncatedImage_IsContextualMalformedFailureWithNoAnimation()
    {
        byte[] gif = Builder(2, 2).GlobalPalette(RgbPalette).Build(includeTrailer: false);
        Assert.Equal(AnimationContentKind.Gif89a, AnimationImportPolicy.Classify(gif, FileName));

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.InvalidGifStructure, error.FailureKind);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Equal(GifDecodeFailureKind.MalformedStructureOrImage, error.GifError.Kind);
        Assert.Equal("MissingTrailer", error.GifError.Cause);
        Assert.NotNull(error.GifError.EncodedByteOffset);
        Assert.Contains("Animated background `Crimson Vue`, file `crimson.png`", error.Message);
        Assert.Contains("GIF structure error", error.Message);
        Assert.Contains("[MissingTrailer]", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void ActualManagedImport_InvalidLzwCode_IsImageDecodeFailureWithCodecDiagnostic()
    {
        // Clear=4, first literal=0, then code 7 while the next free dictionary code is 6.
        // The container structure is valid; expanding its LZW stream fails as a decode error.
        var codes = new GifBitWriter();
        codes.Write(4, 3);
        codes.Write(0, 3);
        codes.Write(7, 3);
        byte[] gif = Builder(2, 1)
            .GlobalPalette(RgbPalette)
            .Frame(null, rawLzw: codes.Finish())
            .Build();

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
        Assert.NotEqual(AnimationImportFailureKind.InvalidGifStructure, error.FailureKind);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Equal(GifDecodeFailureKind.DecodeOrCompositionFailed, error.GifError.Kind);
        Assert.Equal("LzwCodeOutOfRange", error.GifError.Cause);
        Assert.Equal(7L, error.GifError.ObservedValue);
        Assert.Contains("Animated background `Crimson Vue`, file `crimson.png`", error.Message);
        Assert.Contains("GIF decode/composition error", error.Message);
        Assert.Contains("DecodeOrCompositionFailed [LzwCodeOutOfRange]", error.Message);
        Assert.Contains("undefined LZW code 7", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void ActualManagedImport_ExcessImageDataAfterEoi_IsContextualStructureFailureNotSuccessOrCodecFailure()
    {
        const string pillowGif = "47494638376101000100810000B917160000000000000000002C000000000100010000080400010404003B";
        byte[] nonzeroPadding = HexBytes(pillowGif);
        nonzeroPadding[40] = 0x0C;
        byte[] extraCompleteBytes = HexBytes(
            "47494638376101000100810000B917160000000000000000002C000000000100010000080600010404FFFF003B");

        foreach (byte[] bytes in new[] { nonzeroPadding, extraCompleteBytes })
        {
            AnimationImportPlan signaturePlan = SignaturePlan(bytes);
            Assert.Equal(AnimationContentKind.Gif87a, signaturePlan.ContentKind);

            AnimationImportException error = Assert.Throws<AnimationImportException>(
                () => AnimationImportAdapter.DecodeGifForImport(bytes, signaturePlan, BackgroundName, FileName, out _));

            Assert.Equal(AnimationImportFailureKind.InvalidGifStructure, error.FailureKind);
            Assert.NotEqual(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
            Assert.Equal(GifDecodeFailureKind.MalformedStructureOrImage, error.GifError.Kind);
            Assert.Equal(BackgroundName, error.BackgroundName);
            Assert.Equal(FileName, error.FileName);
            Assert.Contains("Animated background `Crimson Vue`, file `crimson.png`", error.Message);
            Assert.Contains("GIF structure error", error.Message);
            Assert.Contains("MalformedStructureOrImage [" + error.GifError.Cause + "]", error.Message);
            Assert.Contains("Nothing was registered", error.Message);
        }
    }

    [Fact]
    public void ActualManagedImport_TruncatedLzwData_IsImageDecodeFailureNotStructureOrBudget()
    {
        // A valid header, descriptor and sub-block, but the code stream stops after
        // Clear=4, literal=0 without enough data to expand the pixel or read EOI.
        var codes = new GifBitWriter();
        codes.Write(4, 3);
        codes.Write(0, 3);
        byte[] gif = Builder(1, 1)
            .GlobalPalette(RgbPalette)
            .Frame(null, minimumCodeSize: 2, rawLzw: codes.Finish())
            .Build();

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
        Assert.Equal(GifDecodeFailureKind.DecodeOrCompositionFailed, error.GifError.Kind);
        Assert.Equal("LzwTruncatedData", error.GifError.Cause);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Contains("GIF decode/composition error", error.Message);
        Assert.Contains("DecodeOrCompositionFailed [LzwTruncatedData]", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void ActualManagedImport_WellFramedLzwStreamWithTooFewPixels_IsImageDecodeFailureNotStructureOrBudget()
    {
        // The sub-block and its LZW EOI/padding are well framed; EOI arrives after 3 of 4 pixels.
        byte[] gif = Builder(2, 2)
            .GlobalPalette(RgbPalette)
            .Frame(new byte[] { 0, 1, 2 })
            .Build();

        AnimationImportException error = Assert.Throws<AnimationImportException>(
            () => AnimationImportAdapter.DecodeGifForImport(gif, SignaturePlan(gif), BackgroundName, FileName, out _));

        Assert.Equal(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
        Assert.Equal(GifDecodeFailureKind.DecodeOrCompositionFailed, error.GifError.Kind);
        Assert.Equal("LzwDecodedPixelCountMismatch", error.GifError.Cause);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Contains("GIF decode/composition error", error.Message);
        Assert.Contains("DecodeOrCompositionFailed [LzwDecodedPixelCountMismatch]", error.Message);
        Assert.Contains("Nothing was registered", error.Message);
    }

    [Fact]
    public void PolicyRejectsMisplacedSettingsBeforeDecoder_AndAdapterDoesNotTranslateThemIntoGifPlayback()
    {
        byte[] gif = Builder(4, 2).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }).Build();
        var misplacedRequest = new AnimationImportRequest(
            BackgroundName, "crimson.gif", gif, new AnimationImportSettings(2, 1, 0.5f), null, null);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() => AnimationImportPolicy.Evaluate(misplacedRequest));

        Assert.Equal(AnimationImportFailureKind.MisplacedAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Null(error.GifError);
        Assert.Contains("Animated background `Crimson Vue`, file `crimson.gif`", error.Message);
        // The actual adapter accepts only the already-validated no-settings plan emitted by policy.
        Assert.Throws<ArgumentNullException>(() => AnimationImportAdapter.DecodeGifForImport(gif, null, BackgroundName, "crimson.gif", out _));
    }

    [Theory]
    [InlineData("signature", GifDecodeFailureKind.InvalidOrUnsupportedSignature, AnimationImportFailureKind.InvalidOrUnsupportedGif, "GIF signature error")]
    [InlineData("malformed", GifDecodeFailureKind.MalformedStructureOrImage, AnimationImportFailureKind.InvalidGifStructure, "GIF structure error")]
    [InlineData("decode", GifDecodeFailureKind.DecodeOrCompositionFailed, AnimationImportFailureKind.ImageDecodeFailed, "GIF decode/composition error")]
    [InlineData("budget", GifDecodeFailureKind.BudgetExceeded, AnimationImportFailureKind.GifBudgetExceeded, "GIF budget error")]
    [InlineData("unsupported", GifDecodeFailureKind.UnsupportedFeature, AnimationImportFailureKind.UnsupportedGifFeature, "GIF feature error")]
    public void Diagnostics_PreserveEveryCategoryCauseAndContext(
        string caseName,
        GifDecodeFailureKind expectedKind,
        AnimationImportFailureKind expectedFailure,
        string expectedCategory)
    {
        GifDecodeError decoderError;
        if (caseName == "signature")
            decoderError = GifDecoder.Decode(new byte[] { 0x4E, 0x4F, 0x50, 0x45 }, GenerousLimits()).Error;
        else if (caseName == "malformed")
            decoderError = GifDecoder.Decode(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 1, 2 }, GenerousLimits()).Error;
        else if (caseName == "decode")
            decoderError = GifDecoder.Decode(Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 7 }).Build(), GenerousLimits()).Error;
        else if (caseName == "budget")
            decoderError = GifDecoder.Decode(
                Builder(3, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0, 1, 2 }).Build(),
                new GifDecodeLimits(2, 1, 1, 1024, 1024 * 1024)).Error;
        else
            decoderError = GifDecoder.Decode(
                Builder(1, 1).GlobalPalette(RgbPalette).Frame(new byte[] { 0 }).Frame(new byte[] { 1 }).Build(),
                GenerousLimits()).Error;

        AnimationImportException error = GifImportDiagnostics.ToImportException(decoderError, BackgroundName, FileName);

        Assert.Equal(expectedKind, decoderError.Kind);
        Assert.Equal(expectedFailure, error.FailureKind);
        Assert.Same(decoderError, error.GifError);
        Assert.Equal(BackgroundName, error.BackgroundName);
        Assert.Equal(FileName, error.FileName);
        Assert.Null(error.SettingName);
        Assert.Null(error.InnerException);
        Assert.Contains("Animated background `Crimson Vue`, file `crimson.png`", error.Message);
        Assert.Contains(expectedCategory, error.Message);
        Assert.Contains(expectedKind.ToString(), error.Message);
        Assert.Contains("[" + decoderError.Cause + "]", error.Message);
        Assert.Contains(decoderError.Message, error.Message);
        Assert.Contains("Nothing was registered", error.Message);
        Assert.False(string.IsNullOrEmpty(AnimationImportPolicy.DescribeContext(null, null)));
    }

    [Fact]
    public void Diagnostics_RejectsNullError_AndMakesMissingContextExplicit()
    {
        Assert.Throws<ArgumentNullException>(() => GifImportDiagnostics.ToImportException(null, BackgroundName, FileName));

        GifDecodeError error = GifDecoder.Decode(new byte[] { 1, 2 }, GenerousLimits()).Error;
        AnimationImportException unnamed = GifImportDiagnostics.ToImportException(error, null, null);
        Assert.Equal(AnimationImportFailureKind.InvalidOrUnsupportedGif, unnamed.FailureKind);
        Assert.StartsWith("Animated background, file name not specified: GIF signature error:", unnamed.Message);
        Assert.Contains("[IncompleteSignature]", unnamed.Message);
        Assert.Contains(error.Message, unnamed.Message);
        Assert.Contains("Nothing was registered", unnamed.Message);
    }
}
