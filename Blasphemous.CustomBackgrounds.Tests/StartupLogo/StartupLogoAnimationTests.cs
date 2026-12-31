using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.Security.Cryptography;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoAnimationTests
{
    private static StartupLogoAnimationImport Import(int width = 32, int height = 32, float seconds = 0.125f)
    {
        return new StartupLogoAnimationImport(width, height, seconds);
    }

    [Fact]
    public void Plan_MapsCompleteFramesRowMajorFromTopLeft_ToBottomLeftSpriteCoordinates()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(64, 48, Import(32, 24), out StartupLogoAnimationPlan plan, out string? reason));

        Assert.Null(reason);
        Assert.Equal(64, plan!.SheetWidth);
        Assert.Equal(48, plan.SheetHeight);
        Assert.Equal(32, plan.FrameWidth);
        Assert.Equal(24, plan.FrameHeight);
        Assert.Equal(2, plan.Columns);
        Assert.Equal(2, plan.Rows);
        Assert.Equal(4, plan.FrameCount);
        Assert.Equal(0.125f, plan.SecondsPerFrame);
        AssertFrame(plan.GetFrameRect(0), 0, 24, 32, 24);
        AssertFrame(plan.GetFrameRect(1), 32, 24, 32, 24);
        AssertFrame(plan.GetFrameRect(2), 0, 0, 32, 24);
        AssertFrame(plan.GetFrameRect(3), 32, 0, 32, 24);
    }

    [Fact]
    public void Plan_AcceptsOneFrameAndTheDocumentedMaximumFrameCount()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(32, 32, Import(32, 32), out StartupLogoAnimationPlan single, out _));
        Assert.Equal(1, single.FrameCount);
        AssertFrame(single.GetFrameRect(0), 0, 0, 32, 32);

        Assert.True(StartupLogoAnimationPlan.TryCreate(
            StartupLogoAnimationPlan.MaximumFrameCount,
            1,
            Import(1, 1),
            out StartupLogoAnimationPlan maximum,
            out string? reason));
        Assert.Null(reason);
        Assert.Equal(StartupLogoAnimationPlan.MaximumFrameCount, maximum.FrameCount);
        AssertFrame(maximum.GetFrameRect(maximum.FrameCount - 1), maximum.FrameCount - 1, 0, 1, 1);
    }

    [Theory]
    [InlineData(0, 32, 32, 32, "positive")]
    [InlineData(32, 0, 32, 32, "positive")]
    [InlineData(32, 32, 0, 32, "positive")]
    [InlineData(32, 32, 32, 0, "positive")]
    [InlineData(31, 32, 32, 32, "complete frames")]
    [InlineData(96, 31, 32, 32, "complete frames")]
    [InlineData(95, 32, 32, 32, "complete frames")]
    [InlineData(32, 32, 64, 64, "complete frames")]
    [InlineData(1025, 1, 1, 1, "maximum")]
    [InlineData(32, 32, 32, 32, "positive and finite")]
    public void Plan_RejectsInvalidShapeOrDuration(int sheetWidth, int sheetHeight, int frameWidth, int frameHeight, string expectedReason)
    {
        StartupLogoAnimationImport import = frameWidth == 32 && frameHeight == 32 && expectedReason == "positive and finite"
            ? Import(32, 32, float.NaN)
            : Import(frameWidth, frameHeight);

        bool created = StartupLogoAnimationPlan.TryCreate(sheetWidth, sheetHeight, import, out StartupLogoAnimationPlan plan, out string? reason);

        Assert.False(created);
        Assert.Null(plan);
        Assert.Contains(expectedReason, reason);
    }

    [Fact]
    public void Plan_RejectsMissingImportAndOutOfRangeFrameRequests()
    {
        Assert.False(StartupLogoAnimationPlan.TryCreate(32, 32, null!, out StartupLogoAnimationPlan plan, out string? reason));
        Assert.Null(plan);
        Assert.Contains("import", reason);

        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out plan, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.GetFrameRect(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.GetFrameRect(3));
    }

    [Fact]
    public void Preparation_IsReadyOnlyAfterEveryFrameIsAccepted_AndRejectsInvalidDuplicateOrLateFrames()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        StartupLogoAnimationPreparation preparation = new(plan);

        Assert.Same(plan, preparation.Plan);
        Assert.False(preparation.IsReady);
        Assert.Equal(0, preparation.PreparedFrameCount);
        Assert.False(preparation.TryAcceptFrame(-1, out string? reason));
        Assert.Contains("outside", reason);
        Assert.False(preparation.TryAcceptFrame(3, out _));
        Assert.True(preparation.TryAcceptFrame(0, out reason));
        Assert.Null(reason);
        Assert.Equal(1, preparation.PreparedFrameCount);
        Assert.False(preparation.IsReady);
        Assert.False(preparation.TryAcceptFrame(0, out reason));
        Assert.Contains("already", reason);
        Assert.True(preparation.TryAcceptFrame(2, out _));
        Assert.Equal(2, preparation.PreparedFrameCount);
        Assert.False(preparation.IsReady);

        StartupLogoAnimationPreparation missingMiddle = new(plan);
        Assert.True(missingMiddle.TryAcceptFrame(0, out _));
        Assert.True(missingMiddle.TryAcceptFrame(2, out _));
        Assert.False(missingMiddle.IsReady);
        Assert.False(missingMiddle.TryAcceptFrame(3, out _));
        Assert.True(missingMiddle.TryAcceptFrame(1, out _));
        Assert.Equal(3, missingMiddle.PreparedFrameCount);
        Assert.True(missingMiddle.IsReady);
        Assert.False(missingMiddle.TryAcceptFrame(2, out reason));
        Assert.Contains("already", reason);
        Assert.Equal(3, missingMiddle.PreparedFrameCount);
    }

    [Fact]
    public void Playback_StartsOnFrameZero_AndLoopsLastToFirstAtConfiguredDuration()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        StartupLogoAnimationPlayback playback = new(plan);

        Assert.True(playback.IsRunning);
        Assert.Equal(0, playback.CurrentFrameIndex);
        Assert.Equal(0, playback.Advance(0f));
        Assert.Equal(0, playback.Advance(0.0625f));
        Assert.Equal(1, playback.Advance(0.0625f));
        Assert.Equal(2, playback.Advance(0.125f));
        Assert.Equal(0, playback.Advance(0.125f));
        Assert.Equal(0, playback.Advance(0.0625f));
        Assert.Equal(1, playback.Advance(0.0625f));
        Assert.True(playback.IsRunning);
    }

    [Fact]
    public void Playback_ConsumesLargeDeltasAndRetainsRemainder_WithoutDriftingOrOverflowing()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        StartupLogoAnimationPlayback playback = new(plan);

        Assert.Equal(2, playback.Advance(0.3125f));
        Assert.Equal(0, playback.Advance(0.0625f));

        int afterHugeDelta = playback.Advance(float.MaxValue);
        Assert.InRange(afterHugeDelta, 0, plan.FrameCount - 1);
        Assert.Equal(afterHugeDelta, playback.CurrentFrameIndex);
        Assert.True(playback.IsRunning);
        int afterAnotherHugeDelta = playback.Advance(float.MaxValue);
        Assert.InRange(afterAnotherHugeDelta, 0, plan.FrameCount - 1);
        Assert.True(playback.IsRunning);
    }

    [Fact]
    public void Playback_IgnoresNonFiniteOrNegativeElapsedSeconds_AndStopIsIdempotent()
    {
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        StartupLogoAnimationPlayback playback = new(plan);
        Assert.Equal(0, playback.Advance(0.0625f));

        Assert.Equal(0, playback.Advance(float.NaN));
        Assert.Equal(0, playback.Advance(float.PositiveInfinity));
        Assert.Equal(0, playback.Advance(float.NegativeInfinity));
        Assert.Equal(0, playback.Advance(-0.125f));
        Assert.Equal(1, playback.Advance(0.0625f));

        playback.Stop();
        playback.Stop();
        Assert.False(playback.IsRunning);
        Assert.Equal(-1, playback.CurrentFrameIndex);
        Assert.Equal(-1, playback.Advance(0.125f));
        Assert.Equal(-1, playback.CurrentFrameIndex);
    }

    [Fact]
    public void Playback_UsesExactBinaryTime_ForSubnanosecondDurationAndRemainder()
    {
        AssertPlaybackFrames(
            1e-18f,
            7,
            new[] { 1f / 60f, 1e-18f, 1e-18f, 1f / 60f, 1.1e-18f, 1e-18f },
            new[] { 4, 5, 6, 3, 4, 5 });
    }

    [Fact]
    public void Playback_NormalizesRemainder_ForVerySmallDurationAndTrillionScaleDelta()
    {
        const float duration = 1.000000003e-30f;
        const float delta = 999999995904f;

        AssertPlaybackFrames(duration, 5, new[] { delta, duration, duration, duration, delta }, new[] { 1, 2, 3, 4, 0 });
    }

    [Fact]
    public void Playback_HandlesMinimumAndMaximumFloatExponents_WithExactFrameModulo()
    {
        AssertPlaybackFrames(
            float.Epsilon,
            7,
            new[] { 1f, 2f * float.Epsilon, 1.25f, float.Epsilon },
            new[] { 4, 6, 4, 5 });
        AssertPlaybackFrames(
            float.MaxValue,
            3,
            new[] { float.Epsilon, float.Epsilon, float.Epsilon, float.Epsilon, float.MaxValue, float.MaxValue },
            new[] { 0, 0, 0, 0, 1, 2 });
        AssertPlaybackFrames(
            float.Epsilon,
            997,
            new[] { float.MaxValue, 1f, 123456.789f, float.MaxValue },
            new[] { 290, 543, 121, 411 });
    }

    [Fact]
    public void Playback_ConsumesConfiguredNonBinaryDuration_WithoutAccumulatedDrift()
    {
        AssertPlaybackFrames(
            0.1f,
            7,
            new[] { 0.016f, 0.016f, 0.016f, 0.016f, 0.016f, 0.016f, 0.016f, 0.029f, 0.1f, 0.033f, 0.067f },
            new[] { 0, 0, 0, 0, 0, 0, 1, 1, 2, 2, 3 });
    }

    [Fact]
    public void AnimatedSelection_RequestsOnlyAnimatedPreparation_AndRefusesReadinessWithoutAResolvedPlan()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out StartupLogoRegistrationResult registration);
        StartupLogoPreparationDecision decision = coordinator.BeginPreparation();

        Assert.True(registration.Accepted);
        Assert.Equal(StartupLogoSpriteType.Animated, registration.Metadata!.SpriteType);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, decision.Action);
        Assert.Same(registration.Metadata, decision.Metadata);
        Assert.True(coordinator.IsPreparing);
        Assert.True(coordinator.IsAwaitingFirstLanding);
        Assert.Empty(coordinator.DrainDiagnostics());
        Assert.False(coordinator.UpdateAnimation(0f).ShouldApply);

        Assert.False(coordinator.ReportPreparationSucceeded());
        Assert.True(coordinator.IsPreparing);
        Assert.True(coordinator.IsAwaitingFirstLanding);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        Assert.False(coordinator.ReportPreparationSucceeded(plan));
        Assert.False(coordinator.IsPreparing);
        Assert.False(coordinator.UpdateAnimation(0f).ShouldApply);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void AnimatedReadyAtFirstLanding_StartsOnFrameZero_AndAdvancesByElapsedSecondsOnly()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out StartupLogoRegistrationResult registration);
        StartupLogoPreparationDecision preparation = coordinator.BeginPreparation();
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        coordinator.DrainDiagnostics();

        StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.3f));

        Assert.True(presentation.ShouldActivate);
        Assert.Same(preparation.Metadata, presentation.Metadata);
        Assert.Equal(0.3f, presentation.Opacity, 5);
        Assert.False(presentation.ShouldReleasePreparedMedia);
        StartupLogoAnimationFrameDecision immediate = coordinator.UpdateAnimation(0f);
        Assert.True(immediate.ShouldApply);
        Assert.Equal(0, immediate.FrameIndex);
        Assert.Equal(1, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.Equal(2, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.Equal(0, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.Equal(1, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.True(registration.Metadata!.AnimationImportInfo!.SecondsPerFrame > 0f);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void AnimatedPlayback_ContinuesThroughFadeInFullAndFadeOut_NeitherAlphaNorExhaustedFadeDismissesOrStopsIt()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out _);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, coordinator.BeginPreparation().Action);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0f)).ShouldActivate);
        Assert.Equal(0, coordinator.UpdateAnimation(0f).FrameIndex);

        float[] nativeAlphaThroughFades = { 0f, 0.2f, 0.7f, 1f, 1f, 0.75f, 0.4f, 0.1f, 0f };
        for (int i = 0; i < nativeAlphaThroughFades.Length; i++)
        {
            float nativeAlpha = nativeAlphaThroughFades[i];
            StartupLogoOpacityDecision opacity = coordinator.UpdateOpacity(nativeAlpha);
            StartupLogoAnimationFrameDecision frame = coordinator.UpdateAnimation(0.125f);

            Assert.True(opacity.ShouldApply);
            Assert.Equal(nativeAlpha, opacity.Opacity, 5);
            Assert.True(frame.ShouldApply);
            Assert.Equal((i + 1) % 3, frame.FrameIndex);
        }

        // The native prompt is fully transparent at this point. Nothing in the animation clock ends the page.
        Assert.True(coordinator.UpdateOpacity(0f).ShouldApply);
        Assert.Equal(1, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.Equal(2, coordinator.UpdateAnimation(0.125f).FrameIndex);
        Assert.Empty(coordinator.DrainDiagnostics());

        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();
        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.True(cleanup.ShouldRestoreNativeImages);
        Assert.False(coordinator.UpdateOpacity(0f).ShouldApply);
        Assert.False(coordinator.UpdateAnimation(0.125f).ShouldApply);
        Assert.Equal(-1, coordinator.UpdateAnimation(float.MaxValue).FrameIndex);
        Assert.False(coordinator.NotifyNativeLandingUnloading().ShouldReleaseCustomObjects);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void AnimatedIncompleteFrames_FailOnceWithCandidateAndReason_AndLateCompletionCannotBecomeReadyOrActive()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out _);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, coordinator.BeginPreparation().Action);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        StartupLogoAnimationPreparation preparation = new(plan);
        Assert.True(preparation.TryAcceptFrame(0, out _));
        Assert.False(preparation.IsReady);
        Assert.Equal(1, preparation.PreparedFrameCount);
        Assert.False(coordinator.UpdateAnimation(0.125f).ShouldApply);

        Assert.True(coordinator.ReportPreparationFailed("only 1 of 3 frames could be created as Unity sprites"));
        Assert.False(coordinator.ReportPreparationFailed("second failure is ignored"));
        Assert.False(coordinator.ReportPreparationSucceeded(plan));
        StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());

        Assert.False(presentation.ShouldActivate);
        Assert.False(presentation.ShouldReleasePreparedMedia);
        Assert.Equal(StartupLogoDiagnosticCode.PreparationFailed, diagnostic.Code);
        Assert.Equal("Spinner", diagnostic.CandidateId);
        Assert.Equal("author.mod", diagnostic.DeclaringModId);
        Assert.Contains("only 1 of 3 frames could be created as Unity sprites", diagnostic.Message);
        Assert.False(coordinator.UpdateAnimation(1f).ShouldApply);
    }

    [Fact]
    public void AnimatedReadyCandidateWithUnsafeFirstLanding_FallsBackReleasesPlan_AndNeverStartsPlayback()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out _);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, coordinator.BeginPreparation().Action);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        coordinator.DrainDiagnostics();

        StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(
            new StartupLogoNativeObservation { IsUsable = false, UnsafeReason = "native prompt was unavailable" });

        Assert.False(presentation.ShouldActivate);
        Assert.True(presentation.ShouldReleasePreparedMedia);
        Assert.False(coordinator.UpdateAnimation(0f).ShouldApply);
        Assert.Equal(StartupLogoDiagnosticCode.UnstableNativeStructure, Assert.Single(coordinator.DrainDiagnostics()).Code);
    }

    [Fact]
    public void AnimatedActivationFailure_ClearsPlayback_AndCleanupNeverRestoresIt()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out _);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, coordinator.BeginPreparation().Action);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.6f)).ShouldActivate);
        Assert.True(coordinator.UpdateAnimation(0.125f).ShouldApply);
        coordinator.DrainDiagnostics();

        Assert.True(coordinator.ReportActivationFailed("custom RectTransform could not be attached"));
        Assert.False(coordinator.UpdateAnimation(0.125f).ShouldApply);
        Assert.Equal(-1, coordinator.UpdateAnimation(0f).FrameIndex);
        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

        Assert.False(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(coordinator.UpdateAnimation(0.125f).ShouldApply);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.ActivationFailed, diagnostic.Code);
        Assert.Equal("Spinner", diagnostic.CandidateId);
        Assert.Contains("RectTransform", diagnostic.Message);
    }

    [Fact]
    public void AnimatedPreparationCancelledByCleanup_IgnoresLateFailureAndCompletion()
    {
        StartupLogoCoordinator coordinator = SelectAnimated(out _);
        Assert.Equal(StartupLogoPreparationAction.PrepareAnimated, coordinator.BeginPreparation().Action);
        Assert.True(StartupLogoAnimationPlan.TryCreate(96, 32, Import(), out StartupLogoAnimationPlan plan, out _));

        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(coordinator.ReportPreparationSucceeded(plan));
        Assert.False(coordinator.ReportPreparationFailed("late worker failure"));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
        Assert.False(coordinator.UpdateAnimation(0.125f).ShouldApply);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Theory]
    [InlineData("animated-cycle.json", true)]
    [InlineData("animated-corrupt.json", true)]
    [InlineData("animated-incomplete.json", true)]
    [InlineData("animated-zero-frames.json", true)]
    [InlineData("animated-invalid-duration.json", false)]
    public void CompanionAnimatedDeclarations_UseProductionReaderAndMetadataRegistration(string fixtureName, bool accepted)
    {
        string json = File.ReadAllText(ProbeFixturePath(fixtureName));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.Equal(accepted, registration.Accepted);
        if (accepted)
        {
            Assert.Equal(StartupLogoSpriteType.Animated, registration.Metadata!.SpriteType);
            Assert.Equal(StartupLogoFitType.KeepRatioFitScreen, registration.Metadata.FitType);
            Assert.Empty(coordinator.DrainDiagnostics());
        }
        else
        {
            Assert.Null(registration.Metadata);
            Assert.Equal(StartupLogoDiagnosticCode.InvalidAnimationImportInfo, Assert.Single(coordinator.DrainDiagnostics()).Code);
        }
    }

    [Fact]
    public void CompanionAnimatedPngs_ExerciseCompletePlanIncompleteTilingZeroFramesAndCorruption()
    {
        byte[] cycleBytes = File.ReadAllBytes(ProbeFixturePath("animated-cycle.png"));
        Assert.True(PngStructureValidator.Validate(cycleBytes, out PngHeader cycleHeader, out string? reason), reason);
        Assert.Equal(480, cycleHeader.Width);
        Assert.Equal(160, cycleHeader.Height);
        Assert.True(StartupLogoAnimationPlan.TryCreate(cycleHeader.Width, cycleHeader.Height, Import(160, 160, 0.25f), out StartupLogoAnimationPlan plan, out reason), reason);
        Assert.Equal(3, plan.FrameCount);
        AssertFrame(plan.GetFrameRect(0), 0, 0, 160, 160);
        AssertFrame(plan.GetFrameRect(1), 160, 0, 160, 160);
        AssertFrame(plan.GetFrameRect(2), 320, 0, 160, 160);

        byte[] incompleteBytes = File.ReadAllBytes(ProbeFixturePath("animated-incomplete.png"));
        Assert.True(PngStructureValidator.Validate(incompleteBytes, out PngHeader incompleteHeader, out reason), reason);
        Assert.Equal(400, incompleteHeader.Width);
        Assert.Equal(160, incompleteHeader.Height);
        Assert.False(StartupLogoAnimationPlan.TryCreate(incompleteHeader.Width, incompleteHeader.Height, Import(160, 160, 0.25f), out _, out string? incompleteReason));
        Assert.Contains("complete frames", incompleteReason);

        byte[] zeroFrameBytes = File.ReadAllBytes(ProbeFixturePath("animated-zero-frames.png"));
        Assert.True(PngStructureValidator.Validate(zeroFrameBytes, out PngHeader zeroHeader, out reason), reason);
        Assert.Equal(96, zeroHeader.Width);
        Assert.Equal(96, zeroHeader.Height);
        Assert.False(StartupLogoAnimationPlan.TryCreate(zeroHeader.Width, zeroHeader.Height, Import(160, 160, 0.25f), out _, out string? zeroReason));
        Assert.Contains("complete frames", zeroReason);

        Assert.False(PngStructureValidator.Validate(File.ReadAllBytes(ProbeFixturePath("corrupt.png")), out PngHeader _, out string? corruptReason));
        Assert.False(string.IsNullOrEmpty(corruptReason));
    }

    [Fact]
    public void CompanionOriginalResolutionAnimatedFixture_PinsPatternSheetAndLayoutContract()
    {
        string json = File.ReadAllText(ProbeFixturePath("animated-original-resolution.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal(StartupLogoSpriteType.Animated, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.KeepOriginalResolution, metadata.FitType);
        Assert.Equal("animated-layout-cycle.png", metadata.FileName);
        Assert.Equal(160, metadata.AnimationImportInfo!.Width);
        Assert.Equal(160, metadata.AnimationImportInfo.Height);
        Assert.Equal(0.25d, metadata.AnimationImportInfo.SecondsPerFrame);

        string path = ProbeFixturePath(metadata.FileName);
        byte[] bytes = File.ReadAllBytes(path);
        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(480, header.Width);
        Assert.Equal(160, header.Height);
        Assert.Equal(8, header.BitDepth);
        Assert.Equal(6, header.ColorType);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "D8566E4537E5555F0F2776EDDBC5495934F9FD7404A779502E1B9464A1E97A04",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        StartupLogoMediaPreparation preparation = new(
            path,
            new StartupLogoAnimationImport(160, 160, 0.25f));
        Assert.True(preparation.TryTake(out StartupLogoMediaLoadResult result));
        Assert.True(result.Succeeded);
        Assert.Equal(bytes, result.Bytes);
        Assert.NotNull(result.AnimationPlan);
        Assert.Equal(3, result.AnimationPlan.FrameCount);
        AssertFrame(result.AnimationPlan.GetFrameRect(0), 0, 0, 160, 160);
        AssertFrame(result.AnimationPlan.GetFrameRect(1), 160, 0, 160, 160);
        AssertFrame(result.AnimationPlan.GetFrameRect(2), 320, 0, 160, 160);

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, 160f, 160f);
        Assert.Equal(160f, layout.Width, 4);
        Assert.Equal(160f, layout.Height, 4);
        Assert.True(layout.PreserveAspect);
    }

    [Fact]
    public void CompanionKeepRatioFillAnimatedFixture_ReusesPatternSheetAndFillLayoutContract()
    {
        string json = File.ReadAllText(ProbeFixturePath("animated-keep-ratio-fill.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal(StartupLogoSpriteType.Animated, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.KeepRatioFillScreen, metadata.FitType);
        Assert.Equal("animated-layout-cycle.png", metadata.FileName);
        Assert.Equal(160, metadata.AnimationImportInfo!.Width);
        Assert.Equal(160, metadata.AnimationImportInfo.Height);
        Assert.Equal(0.25d, metadata.AnimationImportInfo.SecondsPerFrame);

        byte[] bytes = File.ReadAllBytes(ProbeFixturePath(metadata.FileName));
        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(480, header.Width);
        Assert.Equal(160, header.Height);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "D8566E4537E5555F0F2776EDDBC5495934F9FD7404A779502E1B9464A1E97A04",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, 160f, 160f);
        Assert.Equal(640f, layout.Width, 4);
        Assert.Equal(640f, layout.Height, 4);
        Assert.True(layout.PreserveAspect);
    }

    [Fact]
    public void CompanionFitScreenRatioAnimatedFixture_ReusesPatternSheetAndStretchLayoutContract()
    {
        string json = File.ReadAllText(ProbeFixturePath("animated-fit-screen-ratio.json"));

        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration declaration, out string? readFailure), readFailure);
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "companion.mod");

        Assert.True(registration.Accepted);
        Assert.Empty(coordinator.DrainDiagnostics());
        StartupLogoMetadata metadata = registration.Metadata!;
        Assert.Equal(StartupLogoSpriteType.Animated, metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.FitScreenRatio, metadata.FitType);
        Assert.Equal("animated-layout-cycle.png", metadata.FileName);
        Assert.Equal(160, metadata.AnimationImportInfo!.Width);
        Assert.Equal(160, metadata.AnimationImportInfo.Height);
        Assert.Equal(0.25d, metadata.AnimationImportInfo.SecondsPerFrame);

        byte[] bytes = File.ReadAllBytes(ProbeFixturePath(metadata.FileName));
        Assert.True(PngStructureValidator.Validate(bytes, out PngHeader header, out string? reason), reason);
        Assert.Equal(480, header.Width);
        Assert.Equal(160, header.Height);
        using (SHA256 sha256 = SHA256.Create())
        {
            Assert.Equal(
                "D8566E4537E5555F0F2776EDDBC5495934F9FD7404A779502E1B9464A1E97A04",
                BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty));
        }

        StartupLogoLayoutResult layout = StartupLogoLayout.Calculate(metadata.FitType, 160f, 160f);
        Assert.Equal(640f, layout.Width, 4);
        Assert.Equal(360f, layout.Height, 4);
        Assert.False(layout.PreserveAspect);
    }

    private static StartupLogoCoordinator SelectAnimated(out StartupLogoRegistrationResult registration)
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(" Spinner "));
        StartupLogoDeclaration declaration = StartupLogoTestData.Animated();
        declaration.AnimationImportInfo!.SecondsPerFrame = 0.125d;
        registration = coordinator.Register(declaration, "author.mod");
        return coordinator;
    }

    private static void AssertFrame(StartupLogoAnimationFrameRect frame, int x, int y, int width, int height)
    {
        Assert.Equal(x, frame.X);
        Assert.Equal(y, frame.Y);
        Assert.Equal(width, frame.Width);
        Assert.Equal(height, frame.Height);
    }

    private static void AssertPlaybackFrames(float duration, int frameCount, float[] deltas, int[] expectedFrames)
    {
        Assert.True(
            StartupLogoAnimationPlan.TryCreate(frameCount, 1, Import(1, 1, duration), out StartupLogoAnimationPlan plan, out string? reason),
            reason);
        Assert.Equal(frameCount, plan.FrameCount);
        StartupLogoAnimationPlayback playback = new(plan);

        for (int i = 0; i < deltas.Length; i++)
        {
            Assert.Equal(expectedFrames[i], playback.Advance(deltas[i]));
            Assert.Equal(expectedFrames[i], playback.CurrentFrameIndex);
        }

        Assert.True(playback.IsRunning);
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
