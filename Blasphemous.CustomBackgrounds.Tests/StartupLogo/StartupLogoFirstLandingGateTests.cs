using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoFirstLandingGateTests
{
    private static StartupLogoCoordinator Select(
        StartupLogoPreparationAction action,
        out StartupLogoPreparationDecision preparation)
    {
        StartupLogoCoordinator coordinator = new();
        bool animated = action == StartupLogoPreparationAction.PrepareAnimated;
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
        Assert.Equal(action, preparation.Action);
        return coordinator;
    }

    private static StartupLogoAnimationPlan Plan()
    {
        StartupLogoAnimationImport import = new(32, 32, 0.125f);
        Assert.True(
            StartupLogoAnimationPlan.TryCreate(96, 32, import, out StartupLogoAnimationPlan plan, out string reason),
            reason);
        return plan;
    }

    [Theory]
    [InlineData(StartupLogoPreparationAction.PrepareStatic)]
    [InlineData(StartupLogoPreparationAction.PrepareAnimated)]
    public void PrefixBeforeInitialization_DefersWithoutClosingAdmission_ThenPostfixOfSameStartAdmitsOnce(
        StartupLogoPreparationAction action)
    {
        StartupLogoCoordinator coordinator = Select(action, out StartupLogoPreparationDecision preparation);
        StartupLogoAnimationPlan plan = action == StartupLogoPreparationAction.PrepareAnimated ? Plan() : null!;
        StartupLogoFirstLandingGate gate = new();
        StartupLogoMainThreadAdmission admission = new();

        // ModdingAPI 3.0.1 calls OnInitialize and OnRegisterServices from Core.PreInit inside
        // Landing.Start's original body. At our prefix neither initialization nor admission has happened.
        Assert.Equal(StartupLogoFirstLandingAction.WaitForInitialization, gate.BeginFirstStart());
        Assert.True(coordinator.IsPreparing);
        Assert.False(admission.IsBoundaryClosed);
        Assert.False(admission.WasDecodeAdmitted);

        // The original body initializes and registers mods synchronously; our inline read already finished.
        gate.ObserveRuntimeInitialized();
        Assert.True(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.True(admitAfterNativeBody);

        StartupLogoMainThreadWork work = admission.AdmitForFirstLanding(preparation.Action, true);
        Assert.Equal(
            action == StartupLogoPreparationAction.PrepareAnimated
                ? StartupLogoMainThreadWork.DecodeAnimated
                : StartupLogoMainThreadWork.DecodeStatic,
            work);
        Assert.True(admission.WasDecodeAdmitted);
        Assert.True(coordinator.ReportPreparationSucceeded(plan));
        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.6f));
        Assert.True(decision.ShouldActivate);
        Assert.False(decision.ShouldReleasePreparedMedia);
        Assert.Equal(0.6f, decision.Opacity, 5);
        Assert.Empty(coordinator.DrainDiagnostics());

        // The same Start has no further callback opportunity, and no later Start or update reopens admission.
        Assert.Equal(StartupLogoFirstLandingAction.NotFirstStart, gate.BeginFirstStart());
        Assert.False(gate.TryFinishFirstStart(out bool laterAdmit));
        Assert.False(laterAdmit);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitForFirstLanding(preparation.Action, true));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void AlreadyInitializedRuntime_AdmitsAtPrefix_ThenPostfixOnlyEvaluatesThatSameStart()
    {
        StartupLogoCoordinator coordinator = Select(
            StartupLogoPreparationAction.PrepareStatic,
            out StartupLogoPreparationDecision preparation);
        StartupLogoFirstLandingGate gate = new();
        StartupLogoMainThreadAdmission admission = new();
        gate.ObserveRuntimeInitialized();

        Assert.Equal(StartupLogoFirstLandingAction.AdmitNow, gate.BeginFirstStart());
        Assert.Equal(StartupLogoMainThreadWork.DecodeStatic, admission.AdmitForFirstLanding(preparation.Action, true));
        Assert.True(coordinator.ReportPreparationSucceeded());
        Assert.True(admission.IsBoundaryClosed);
        Assert.True(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.False(admitAfterNativeBody);
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);

        Assert.False(gate.TryFinishFirstStart(out bool repeatedAdmit));
        Assert.False(repeatedAdmit);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitForFirstLanding(preparation.Action, true));
        Assert.Equal(StartupLogoFirstLandingAction.NotFirstStart, gate.BeginFirstStart());
    }

    [Fact]
    public void FirstStartPostfixStillUninitialized_SpendsTheOnlyWindow_SoLaterInitializationCannotAdmit()
    {
        StartupLogoFirstLandingGate gate = new();

        Assert.Equal(StartupLogoFirstLandingAction.WaitForInitialization, gate.BeginFirstStart());
        Assert.True(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.True(admitAfterNativeBody);

        gate.ObserveRuntimeInitialized();
        Assert.Equal(StartupLogoFirstLandingAction.NotFirstStart, gate.BeginFirstStart());
        Assert.False(gate.TryFinishFirstStart(out bool laterAdmit));
        Assert.False(laterAdmit);
    }

    [Fact]
    public void AbandonedFirstStart_NeverAdmitsEvenIfInitializationArrivesBeforeAnotherStart()
    {
        StartupLogoFirstLandingGate gate = new();

        Assert.Equal(StartupLogoFirstLandingAction.WaitForInitialization, gate.BeginFirstStart());
        gate.AbandonFirstStart();
        gate.ObserveRuntimeInitialized();

        Assert.False(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.False(admitAfterNativeBody);
        Assert.Equal(StartupLogoFirstLandingAction.NotFirstStart, gate.BeginFirstStart());
        Assert.False(gate.TryFinishFirstStart(out bool laterAdmit));
        Assert.False(laterAdmit);
    }

    [Fact]
    public void LaterStartBeforeAMissingPostfix_ClosesTheOldWindow_AndCannotAdmitFromItsOwnPostfix()
    {
        StartupLogoFirstLandingGate gate = new();

        Assert.Equal(StartupLogoFirstLandingAction.WaitForInitialization, gate.BeginFirstStart());
        // Suppose the first original body never reached its postfix. The next prefix must retire that window.
        Assert.Equal(StartupLogoFirstLandingAction.NotFirstStart, gate.BeginFirstStart());
        gate.ObserveRuntimeInitialized();

        Assert.False(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.False(admitAfterNativeBody);
    }

    [Fact]
    public void DeferredAdmissionWithoutCompletedResult_StillFallsBack_AndNeverBecomesLateReady()
    {
        StartupLogoCoordinator coordinator = Select(
            StartupLogoPreparationAction.PrepareStatic,
            out StartupLogoPreparationDecision preparation);
        StartupLogoFirstLandingGate gate = new();
        StartupLogoMainThreadAdmission admission = new();

        Assert.Equal(StartupLogoFirstLandingAction.WaitForInitialization, gate.BeginFirstStart());
        gate.ObserveRuntimeInitialized();
        Assert.True(gate.TryFinishFirstStart(out bool admitAfterNativeBody));
        Assert.True(admitAfterNativeBody);
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitForFirstLanding(preparation.Action, false));

        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        Assert.False(decision.ShouldActivate);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);
        Assert.False(coordinator.ReportPreparationSucceeded());
        Assert.Equal(StartupLogoMainThreadWork.None, admission.AdmitForFirstLanding(preparation.Action, true));
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }
}
