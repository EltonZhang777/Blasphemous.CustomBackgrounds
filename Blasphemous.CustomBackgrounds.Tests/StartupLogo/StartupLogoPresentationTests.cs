using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoPresentationTests
{
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void ReadyCandidateWithUnstableNativeAlpha_FallsBackAndReleasesOwnedMedia(float alpha)
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.DrainDiagnostics();

        StartupLogoPresentationDecision decision =
            coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(alpha));

        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        Assert.Equal(StartupLogoDiagnosticCode.UnstableNativeStructure, Assert.Single(coordinator.DrainDiagnostics()).Code);
        Assert.False(coordinator.UpdateOpacity(0.5f).ShouldApply);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadyCandidateWithMissingOrUnusableNativeHierarchy_FallsBackBeforeAnyActivation(bool usable)
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.DrainDiagnostics();
        StartupLogoNativeObservation observation = usable
            ? StartupLogoTestData.Native()
            : new StartupLogoNativeObservation { IsUsable = false, UnsafeReason = "MainMenu missing", PressAKeyAlpha = 1f };

        StartupLogoPresentationDecision decision =
            coordinator.EvaluateFirstLanding(usable ? null! : observation);

        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.UnstableNativeStructure, diagnostic.Code);
        if (!usable)
        {
            Assert.Contains("MainMenu missing", diagnostic.Message);
        }
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.2f, 0.2f)]
    [InlineData(0.73f, 0.73f)]
    [InlineData(1f, 1f)]
    [InlineData(-0.5f, 0f)]
    [InlineData(1.5f, 1f)]
    public void ReadyCandidateAtUsableFirstLanding_ActivatesWithObservedNativeOpacity(float nativeAlpha, float expected)
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        coordinator.DrainDiagnostics();

        StartupLogoPresentationDecision decision =
            coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(nativeAlpha));

        Assert.True(registration.Accepted);
        Assert.True(decision.ShouldActivate);
        Assert.Same(registration.Metadata, decision.Metadata);
        Assert.Equal("Hero", decision.Metadata!.Name);
        Assert.Equal(expected, decision.Opacity, 5);
        Assert.False(decision.ShouldReleasePreparedMedia);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void Opacity_FollowsActualNativeAlphaSamples_IntroFullAndFadeOut_WithoutOwnState()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0f));

        float[] samples = { 0f, 0.01f, 0.37f, 0.37f, 1f, 1f, 0.88f, 0.04f, 0f };
        foreach (float sample in samples)
        {
            StartupLogoOpacityDecision observed = coordinator.UpdateOpacity(sample);
            Assert.True(observed.ShouldApply);
            Assert.Equal(sample, observed.Opacity, 5);
        }

        Assert.Equal(0f, coordinator.UpdateOpacity(-1f).Opacity);
        Assert.Equal(1f, coordinator.UpdateOpacity(2f).Opacity);
        Assert.Equal(0f, coordinator.UpdateOpacity(float.NaN).Opacity);
    }

    [Fact]
    public void FirstAcceptedActivation_IsOncePerProcess_EvenForLaterLandingObservations()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        StartupLogoPresentationDecision first = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.3f));
        StartupLogoPresentationDecision second = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(1f));

        Assert.True(first.ShouldActivate);
        Assert.False(second.ShouldActivate);
        Assert.False(second.ShouldReleasePreparedMedia);
        Assert.Null(second.Metadata);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void ActivationFailure_DiagnosedOnce_DisablesFadeAndNeverRetries()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.5f));

        bool first = coordinator.ReportActivationFailed("RectTransform creation failed");
        bool second = coordinator.ReportActivationFailed("ignored second failure");
        StartupLogoOpacityDecision opacity = coordinator.UpdateOpacity(0.8f);
        StartupLogoPresentationDecision retry = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

        Assert.True(first);
        Assert.False(second);
        Assert.False(opacity.ShouldApply);
        Assert.False(retry.ShouldActivate);
        Assert.False(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.ActivationFailed, diagnostic.Code);
        Assert.Contains("RectTransform creation failed", diagnostic.Message);
        Assert.Equal("Hero", diagnostic.CandidateId);
        Assert.Equal("author.mod", diagnostic.DeclaringModId);
    }

    [Fact]
    public void ActivationFailureBeforeActive_IsIgnored()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.DrainDiagnostics();

        Assert.False(coordinator.ReportActivationFailed("not active yet"));
        Assert.Empty(coordinator.DrainDiagnostics());
        Assert.True(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void CleanupAfterActivation_ReleasesOnce_RestoresNativeOnce_AndEndsOpacityUpdates()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.6f));

        StartupLogoCleanupDecision first = coordinator.NotifyNativeLandingUnloading();
        StartupLogoCleanupDecision second = coordinator.NotifyNativeLandingUnloading();

        Assert.True(first.ShouldReleaseCustomObjects);
        Assert.True(first.ShouldRestoreNativeImages);
        Assert.False(second.ShouldReleaseCustomObjects);
        Assert.False(second.ShouldRestoreNativeImages);
        Assert.False(coordinator.UpdateOpacity(1f).ShouldApply);
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void CleanupOfUnusedPreparedMedia_ReleasesItWithoutRestoreOrLaterActivation()
    {
        StartupLogoCoordinator coordinator =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        coordinator.DrainDiagnostics();

        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();
        StartupLogoPresentationDecision later = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(later.ShouldActivate);
        Assert.False(later.ShouldReleasePreparedMedia);
        Assert.Empty(coordinator.DrainDiagnostics());
        Assert.False(coordinator.NotifyNativeLandingUnloading().ShouldReleaseCustomObjects);
    }

    [Fact]
    public void CleanupWhilePreparing_CancelsAttemptWithoutLateReadinessOrSwap()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        coordinator.BeginPreparation();
        Assert.True(coordinator.IsPreparing);

        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();
        bool lateSuccess = coordinator.ReportPreparationSucceeded();
        bool lateFailure = coordinator.ReportPreparationFailed("late worker failure");
        StartupLogoPresentationDecision later = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(lateSuccess);
        Assert.False(lateFailure);
        Assert.False(coordinator.IsPreparing);
        Assert.False(later.ShouldActivate);
        Assert.False(later.ShouldReleasePreparedMedia);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void CleanupFailureDiagnostic_IsStructuredAndReportedAtMostOnce()
    {
        StartupLogoCoordinator coordinator = new();

        coordinator.ReportCleanupFailure("first");
        coordinator.ReportCleanupFailure("second");

        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.CleanupFailure, diagnostic.Code);
        Assert.Equal(StartupLogoDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("first", diagnostic.Message);
    }

    [Fact]
    public void DrainDiagnostics_ReturnsPendingInEmissionOrderAndClearsOutbox()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static("A", "a.png"), "mod.a");
        coordinator.Register(StartupLogoTestData.Static("A", "dup.png"), "mod.b");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Missing"));

        StartupLogoDiagnostic[] first = coordinator.DrainDiagnostics().ToArray();
        coordinator.BeginPreparation();
        StartupLogoDiagnostic[] second = coordinator.DrainDiagnostics().ToArray();

        Assert.Single(first);
        Assert.Equal("A", first[0].CandidateId);
        Assert.Equal(StartupLogoDiagnosticCode.DuplicateRegistration, first[0].Code);
        Assert.Single(second);
        Assert.Equal(StartupLogoDiagnosticCode.SelectionUnresolved, second[0].Code);
        Assert.Equal("Missing", second[0].CandidateId);
        Assert.Empty(coordinator.DrainDiagnostics());
    }
}
