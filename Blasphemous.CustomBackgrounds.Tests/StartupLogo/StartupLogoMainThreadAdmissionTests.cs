using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoMainThreadAdmissionTests
{
    private static StartupLogoCoordinator Select(
        StartupLogoPreparationAction expectedAction,
        out StartupLogoPreparationDecision preparation)
    {
        StartupLogoCoordinator coordinator = new();
        bool animated = expectedAction == StartupLogoPreparationAction.PrepareAnimated;
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(animated ? "Spinner" : "Hero"));
        StartupLogoDeclaration declaration = animated
            ? StartupLogoTestData.Animated()
            : StartupLogoTestData.Static();
        if (animated)
        {
            declaration.AnimationImportInfo!.SecondsPerFrame = 0.125d;
        }

        StartupLogoRegistrationResult registration = coordinator.Register(declaration, "author.mod");
        Assert.True(registration.Accepted);
        preparation = coordinator.BeginPreparation();
        Assert.Equal(expectedAction, preparation.Action);
        Assert.NotNull(preparation.Metadata);
        return coordinator;
    }

    private static StartupLogoAnimationPlan Plan()
    {
        StartupLogoAnimationImport import = new(32, 32, 0.125f);
        Assert.True(
            StartupLogoAnimationPlan.TryCreate(96, 32, import, out StartupLogoAnimationPlan plan, out string reason),
            reason);
        Assert.Equal(3, plan.FrameCount);
        return plan;
    }

    [Fact]
    public void CompletedStaticBeforeBoundary_AdmitsExactlyOneDecode_ThenReadyCanActivate()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareStatic, out StartupLogoPreparationDecision preparation);
        StartupLogoMainThreadAdmission admission = new();

        StartupLogoMainThreadWork work = admission.AdmitBeforeLandingStart(preparation.Action, true);

        Assert.Equal(StartupLogoMainThreadWork.DecodeStatic, work);
        Assert.True(admission.WasDecodeAdmitted);
        Assert.True(admission.IsBoundaryClosed);
        Assert.True(coordinator.IsPreparing);
        Assert.True(coordinator.ReportPreparationSucceeded());
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.6f));
        Assert.True(decision.ShouldActivate);
        Assert.False(decision.ShouldReleasePreparedMedia);
        Assert.Equal(0.6f, decision.Opacity, 5);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void CompletedAnimatedSheetBeforeBoundary_AdmitsOneWholeSheetDecode_ThenReadyCanActivate()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareAnimated, out StartupLogoPreparationDecision preparation);
        StartupLogoAnimationPlan plan = Plan();
        StartupLogoMainThreadAdmission admission = new();

        StartupLogoMainThreadWork work = admission.AdmitBeforeLandingStart(preparation.Action, true);

        Assert.Equal(StartupLogoMainThreadWork.DecodeAnimated, work);
        Assert.True(admission.WasDecodeAdmitted);
        Assert.True(coordinator.IsPreparing);
        Assert.False(coordinator.ReportPreparationSucceeded());
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.25f)).ShouldActivate);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void AdmittedDecodeNotFinishedBeforeEvaluation_IsNotReady_AndLateCompletionIsIgnored()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareStatic, out StartupLogoPreparationDecision preparation);
        StartupLogoMainThreadAdmission admission = new();
        Assert.Equal(StartupLogoMainThreadWork.DecodeStatic, admission.AdmitBeforeLandingStart(preparation.Action, true));

        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);
        Assert.False(coordinator.ReportPreparationSucceeded());
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void IncompleteAnimatedFrameSet_IsNotReady_AndFinishingFramesAfterBoundaryCannotActivate()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareAnimated, out StartupLogoPreparationDecision preparation);
        StartupLogoAnimationPlan plan = Plan();
        StartupLogoAnimationPreparation frames = new(plan);
        StartupLogoMainThreadAdmission admission = new();
        Assert.Equal(StartupLogoMainThreadWork.DecodeAnimated, admission.AdmitBeforeLandingStart(preparation.Action, true));
        for (int i = 0; i < plan.FrameCount - 1; i++)
        {
            Assert.True(frames.TryAcceptFrame(i, out string reason), reason);
        }

        Assert.False(frames.IsReady);
        Assert.Equal(plan.FrameCount - 1, frames.PreparedFrameCount);
        Assert.True(coordinator.IsPreparing);
        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);

        Assert.True(frames.TryAcceptFrame(plan.FrameCount - 1, out string lastReason), lastReason);
        Assert.True(frames.IsReady);
        Assert.False(coordinator.ReportPreparationSucceeded(plan));
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void NoCompletedWorkerResultAtBoundary_RefusesDecode_AndAnAlreadyClosedBoundaryNeverReopens()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareStatic, out StartupLogoPreparationDecision preparation);
        StartupLogoMainThreadAdmission admission = new();

        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, false));
        Assert.True(admission.IsBoundaryClosed);
        Assert.False(admission.WasDecodeAdmitted);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.False(admission.WasDecodeAdmitted);
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldReleasePreparedMedia);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);
        Assert.False(coordinator.ReportPreparationSucceeded());
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void DecodeFailureAfterAdmission_ReportsPreparationFailureOnce_WithNativeFallbackAndNoRetry()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareStatic, out StartupLogoPreparationDecision preparation);
        StartupLogoMainThreadAdmission admission = new();
        Assert.Equal(StartupLogoMainThreadWork.DecodeStatic, admission.AdmitBeforeLandingStart(preparation.Action, true));

        Assert.True(coordinator.ReportPreparationFailed("Unity could not decode the validated bytes"));
        Assert.False(coordinator.IsPreparing);
        Assert.False(coordinator.ReportPreparationSucceeded());
        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.False(decision.ShouldActivate);
        Assert.False(decision.ShouldReleasePreparedMedia);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.PreparationFailed, diagnostic.Code);
        Assert.Contains("Unity could not decode", diagnostic.Message);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Theory]
    [InlineData(StartupLogoPreparationAction.PrepareStatic)]
    [InlineData(StartupLogoPreparationAction.PrepareAnimated)]
    public void ClosedBeforeLandingStart_DueToCleanup_RefusesCompletedStaticOrAnimatedDecode(StartupLogoPreparationAction action)
    {
        StartupLogoCoordinator coordinator = Select(action, out StartupLogoPreparationDecision preparation);
        StartupLogoAnimationPlan plan = Plan();
        StartupLogoMainThreadAdmission admission = new();
        admission.CloseBeforeLandingStart();

        Assert.True(admission.IsBoundaryClosed);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.False(admission.WasDecodeAdmitted);
        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();
        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(coordinator.ReportPreparationSucceeded(action == StartupLogoPreparationAction.PrepareAnimated ? plan : null));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void ReadyResourcesWithUnsafeNativeAtBoundary_AreNeverActivated_AndAreReleasedAsFallback()
    {
        StartupLogoCoordinator coordinator = Select(StartupLogoPreparationAction.PrepareStatic, out StartupLogoPreparationDecision preparation);
        StartupLogoMainThreadAdmission admission = new();
        Assert.Equal(StartupLogoMainThreadWork.DecodeStatic, admission.AdmitBeforeLandingStart(preparation.Action, true));
        Assert.True(coordinator.ReportPreparationSucceeded());
        StartupLogoNativeObservation unusable = new()
        {
            IsUsable = false,
            UnsafeReason = "MainMenu was not available after the native body",
            PressAKeyAlpha = 1f,
        };

        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(unusable);

        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.UnstableNativeStructure, diagnostic.Code);
        Assert.Contains("MainMenu was not available", diagnostic.Message);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(preparation.Action, true));
    }

    [Theory]
    [InlineData(StartupLogoPreparationAction.None)]
    [InlineData(StartupLogoPreparationAction.PrepareStatic)]
    [InlineData(StartupLogoPreparationAction.PrepareAnimated)]
    public void NoValidatedCompletedRead_OrNoPreparedAction_NeverAdmitsUnityDecode(StartupLogoPreparationAction action)
    {
        StartupLogoMainThreadAdmission admission = new();
        // A validated result cannot authorize anything without a prepared action; a prepared action
        // cannot authorize anything when the worker has not published a validated result.
        bool readAvailable = action == StartupLogoPreparationAction.None;

        StartupLogoMainThreadWork work = admission.AdmitBeforeLandingStart(action, readAvailable);

        Assert.Equal(StartupLogoMainThreadWork.None, work);
        Assert.True(admission.IsBoundaryClosed);
        Assert.False(admission.WasDecodeAdmitted);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitBeforeLandingStart(action, true));
    }
}
