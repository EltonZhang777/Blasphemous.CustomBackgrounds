using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoSelectionTests
{
    [Fact]
    public void FirstAcceptedDeclarationOwnsTrimmedIdentifier_AndSelectionIsTrimmed()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(" \tHero\r\n"));
        StartupLogoDeclaration first = StartupLogoTestData.Static("  Hero  ", "first.png");
        StartupLogoDeclaration later = StartupLogoTestData.Static(" Hero ", "other.png");

        StartupLogoRegistrationResult firstResult = coordinator.Register(first, "mod.first");
        StartupLogoRegistrationResult laterResult = coordinator.Register(later, "mod.later");

        Assert.True(firstResult.Accepted);
        Assert.Equal("Hero", firstResult.Metadata!.Name);
        Assert.Equal("mod.first", firstResult.DeclaringModId);
        Assert.False(laterResult.Accepted);
        Assert.Null(laterResult.Metadata);
        StartupLogoDiagnostic duplicate = Assert.Single(laterResult.Diagnostics);
        Assert.Equal(StartupLogoDiagnosticCode.DuplicateRegistration, duplicate.Code);
        Assert.Equal(StartupLogoDiagnosticSeverity.Error, duplicate.Severity);
        Assert.Contains("mod.first", duplicate.Message);
        Assert.Contains("mod.later", duplicate.Message);
        Assert.Equal("Hero", duplicate.CandidateId);
        Assert.Single(coordinator.DrainDiagnostics());
        StartupLogoPreparationDecision decision = coordinator.BeginPreparation();
        Assert.Equal(StartupLogoPreparationAction.PrepareStatic, decision.Action);
        Assert.Equal("first.png", decision.Metadata!.FileName);
    }

    [Fact]
    public void IdentityIsOrdinalCaseSensitive_NotFilenameOrWhitespaceNormalized()
    {
        StartupLogoCoordinator coordinator = new();
        StartupLogoRegistrationResult upper =
            coordinator.Register(StartupLogoTestData.Static("Hero", "same.png"), "mod.first");
        StartupLogoRegistrationResult lower =
            coordinator.Register(StartupLogoTestData.Static("hero", "same.png"), "mod.second");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("hERO"));

        Assert.True(upper.Accepted);
        Assert.True(lower.Accepted);
        Assert.Equal(StartupLogoPreparationAction.None, coordinator.BeginPreparation().Action);
        StartupLogoDiagnostic unresolved = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.SelectionUnresolved, unresolved.Code);
        Assert.Equal("hERO", unresolved.CandidateId);
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
    }

    [Fact]
    public void InvalidDeclarationDoesNotClaimIdentifier_AndLaterValidOwnerIsAccepted()
    {
        StartupLogoCoordinator coordinator = new();
        StartupLogoDeclaration invalid = StartupLogoTestData.Static("  Hero  ", "broken.png");
        invalid.FitType = "Unsupported";

        StartupLogoRegistrationResult rejected = coordinator.Register(invalid, "mod.invalid");
        StartupLogoRegistrationResult accepted = coordinator.Register(
            StartupLogoTestData.Static(" Hero ", "valid.png"), "mod.valid");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        Assert.False(rejected.Accepted);
        Assert.Contains(rejected.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedFitType);
        Assert.True(accepted.Accepted);
        Assert.DoesNotContain(accepted.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.DuplicateRegistration);
        Assert.Equal("valid.png", coordinator.BeginPreparation().Metadata!.FileName);
    }

    [Fact]
    public void DuplicateWithInvalidMetadata_IsRejectedForOwnErrorsWithoutDisplacingOwner()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static("Hero", "original.png"), "mod.first");
        StartupLogoDeclaration invalidDuplicate = StartupLogoTestData.Static("Hero", "new.png");
        invalidDuplicate.SpriteImportInfo!.PixelsPerUnit = 0;

        StartupLogoRegistrationResult duplicate = coordinator.Register(invalidDuplicate, "mod.second");

        Assert.False(duplicate.Accepted);
        Assert.Contains(duplicate.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidSpriteImportInfo);
        Assert.DoesNotContain(duplicate.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.DuplicateRegistration);
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        Assert.Equal("original.png", coordinator.BeginPreparation().Metadata!.FileName);
    }

    [Fact]
    public void DuplicateStillCarriesAuthorWarningsInReturnedDiagnostics()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static("Hero"), "mod.first");
        StartupLogoDeclaration duplicate = StartupLogoTestData.Static(" Hero ");
        duplicate.DeclaredPropertyNames = new[] { "textColor" };

        StartupLogoRegistrationResult result = coordinator.Register(duplicate, "mod.second");

        Assert.False(result.Accepted);
        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.LegacyMenuFieldIgnored);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.DuplicateRegistration);
    }

    [Fact]
    public void LegacyFieldWarnings_DoNotPreventAcceptedUsableCandidate()
    {
        StartupLogoCoordinator coordinator = new();
        StartupLogoDeclaration declaration = StartupLogoTestData.Static();
        declaration.DeclaredPropertyNames = new[] { "acquisitionFlag", "textColor", "mystery" };
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoRegistrationResult result = coordinator.Register(declaration, "author.mod");
        StartupLogoPreparationDecision preparation = coordinator.BeginPreparation();
        coordinator.ReportPreparationSucceeded();
        StartupLogoPresentationDecision presented = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.25f));

        Assert.True(result.Accepted);
        Assert.Equal(2, result.Diagnostics.Count);
        Assert.Equal(StartupLogoPreparationAction.PrepareStatic, preparation.Action);
        Assert.True(presented.ShouldActivate);
    }

    [Fact]
    public void RegistrationAdapterFailure_NeverClaimsIdentifierOrEscapes()
    {
        StartupLogoCoordinator coordinator = new();

        StartupLogoRegistrationResult failed =
            coordinator.ReportRegistrationFailure("bad.json", "unexpected token", "author.mod");
        StartupLogoRegistrationResult valid = coordinator.Register(StartupLogoTestData.Static(), "author.mod");

        Assert.False(failed.Accepted);
        StartupLogoDiagnostic diagnostic = Assert.Single(failed.Diagnostics);
        Assert.Equal(StartupLogoDiagnosticCode.InvalidRegistration, diagnostic.Code);
        Assert.Contains("bad.json", diagnostic.Message);
        Assert.True(valid.Accepted);
        StartupLogoDiagnostic[] published = coordinator.DrainDiagnostics().ToArray();
        Assert.Single(published);
        Assert.Equal(StartupLogoDiagnosticCode.InvalidRegistration, published[0].Code);
    }

    [Fact]
    public void AbsentOrWhitespaceConfiguration_IsSilentlyNativeAndDoesNoMediaWork()
    {
        foreach (string? configured in new[] { null, "", " \t\r\n " })
        {
            StartupLogoCoordinator coordinator = new();
            coordinator.Register(StartupLogoTestData.Static(), "author.mod");
            coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(configured!));

            StartupLogoPreparationDecision preparation = coordinator.BeginPreparation();
            StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
            StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

            Assert.Equal(StartupLogoPreparationAction.None, preparation.Action);
            Assert.False(presentation.ShouldActivate);
            Assert.False(presentation.ShouldReleasePreparedMedia);
            Assert.False(cleanup.ShouldReleaseCustomObjects);
            Assert.False(cleanup.ShouldRestoreNativeImages);
            Assert.Empty(coordinator.DrainDiagnostics());
        }
    }

    [Fact]
    public void MalformedConfiguration_IsDiagnosedOnce_KeepsNativeAndNeverReadsReplacement()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.Unavailable("malformed JSON"));
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.MalformedConfiguration, diagnostic.Code);
        Assert.Equal(StartupLogoDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("malformed JSON", diagnostic.Message);
        Assert.Equal(StartupLogoPreparationAction.None, coordinator.BeginPreparation().Action);
        StartupLogoPresentationDecision fallback = coordinator.EvaluateFirstLanding(null!);
        Assert.False(fallback.ShouldActivate);
        Assert.False(fallback.ShouldReleasePreparedMedia);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void Selection_IsLoadedOnlyOnce_AndUnpreparedNonBlankNeverActivates()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(""));
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.False(presentation.ShouldActivate);
        Assert.False(presentation.ShouldReleasePreparedMedia);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void SelectedCandidateOnly_IsReturnedForPreparation()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static("Other", "missing.png"), "author.mod");
        coordinator.Register(StartupLogoTestData.Static("Hero", "hero.png"), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoPreparationDecision decision = coordinator.BeginPreparation();

        Assert.Equal(StartupLogoPreparationAction.PrepareStatic, decision.Action);
        Assert.Equal("Hero", decision.Metadata!.Name);
        Assert.Equal("hero.png", decision.Metadata.FileName);
        Assert.Equal(StartupLogoPreparationAction.None, coordinator.BeginPreparation().Action);
        Assert.Empty(coordinator.DrainDiagnostics());
    }

    [Fact]
    public void SelectedCandidateRegistrationQuery_StartsOnlyForExactAcceptedSelection()
    {
        StartupLogoCoordinator coordinator = new();
        Assert.False(coordinator.IsSelectedCandidateRegistered);
        coordinator.Register(StartupLogoTestData.Static("Hero", "hero.png"), "author.mod");
        Assert.False(coordinator.IsSelectedCandidateRegistered);
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("  Hero\t"));
        Assert.True(coordinator.IsSelectedCandidateRegistered);

        StartupLogoCoordinator wrongCase = new();
        wrongCase.Register(StartupLogoTestData.Static("Hero", "hero.png"), "author.mod");
        wrongCase.LoadSelection(StartupLogoSelection.FromConfiguration("hero"));
        Assert.False(wrongCase.IsSelectedCandidateRegistered);

        StartupLogoCoordinator blank = new();
        blank.Register(StartupLogoTestData.Static("Hero", "hero.png"), "author.mod");
        blank.LoadSelection(StartupLogoSelection.FromConfiguration("   "));
        Assert.False(blank.IsSelectedCandidateRegistered);

        StartupLogoCoordinator unavailable = new();
        unavailable.Register(StartupLogoTestData.Static("Hero", "hero.png"), "author.mod");
        unavailable.LoadSelection(StartupLogoSelection.Unavailable("malformed"));
        Assert.False(unavailable.IsSelectedCandidateRegistered);
    }

    [Fact]
    public void SelectedCandidateRegistrationQuery_IgnoresRejectedDeclarationsAndBecomesTrueAtOwner()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        StartupLogoDeclaration invalid = StartupLogoTestData.Static("Hero", "invalid.png");
        invalid.FitType = "Unsupported";
        Assert.False(coordinator.Register(invalid, "mod.invalid").Accepted);
        Assert.False(coordinator.IsSelectedCandidateRegistered);

        coordinator.Register(StartupLogoTestData.Static("Other", "other.png"), "mod.other");
        Assert.False(coordinator.IsSelectedCandidateRegistered);

        Assert.True(coordinator.Register(StartupLogoTestData.Static(" Hero ", "owner.png"), "mod.owner").Accepted);
        Assert.True(coordinator.IsSelectedCandidateRegistered);
        Assert.False(coordinator.Register(StartupLogoTestData.Static("Hero", "duplicate.png"), "mod.late").Accepted);
        StartupLogoPreparationDecision decision = coordinator.BeginPreparation();
        Assert.Equal("owner.png", decision.Metadata!.FileName);
        StartupLogoDiagnostic duplicate = Assert.Single(
            coordinator.DrainDiagnostics(),
            diagnostic => diagnostic.Code == StartupLogoDiagnosticCode.DuplicateRegistration);
        Assert.Equal("mod.late", duplicate.DeclaringModId);
    }

    [Fact]
    public void StaticPreparation_IsReadyOnlyAfterSuccessLatch_AndMustCompleteBeforeFirstLanding()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoPreparationDecision begin = coordinator.BeginPreparation();
        bool preparingBeforeBoundary = coordinator.IsPreparing;
        StartupLogoPresentationDecision tooEarly = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        bool preparingAfterBoundary = coordinator.IsPreparing;
        bool lateSuccess = coordinator.ReportPreparationSucceeded();
        StartupLogoPresentationDecision secondLanding = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());

        Assert.Equal(StartupLogoPreparationAction.PrepareStatic, begin.Action);
        Assert.True(preparingBeforeBoundary);
        Assert.False(preparingAfterBoundary);
        Assert.False(tooEarly.ShouldActivate);
        Assert.True(tooEarly.ShouldReleasePreparedMedia);
        Assert.False(lateSuccess);
        Assert.False(secondLanding.ShouldActivate);
        Assert.False(secondLanding.ShouldReleasePreparedMedia);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, diagnostic.Code);
        Assert.Equal("Hero", diagnostic.CandidateId);
        Assert.Equal("author.mod", diagnostic.DeclaringModId);
    }

    [Fact]
    public void LatePreparationFailureAfterNotReadyFallback_IsIgnoredWithoutAnotherDiagnosticOrSwap()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        coordinator.BeginPreparation();

        StartupLogoPresentationDecision fallback = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        bool lateFailure = coordinator.ReportPreparationFailed("late CRC result");
        bool lateSuccess = coordinator.ReportPreparationSucceeded();
        StartupLogoPresentationDecision laterLanding = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

        Assert.True(fallback.ShouldReleasePreparedMedia);
        Assert.False(fallback.ShouldActivate);
        Assert.False(lateFailure);
        Assert.False(lateSuccess);
        Assert.False(coordinator.IsPreparing);
        Assert.False(laterLanding.ShouldActivate);
        Assert.False(laterLanding.ShouldReleasePreparedMedia);
        Assert.False(cleanup.ShouldReleaseCustomObjects);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);
    }

    [Fact]
    public void EvaluateWithoutBeginningPreparation_NeverStartsLateMediaWork()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        StartupLogoPresentationDecision decision = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        bool lateSuccess = coordinator.ReportPreparationSucceeded();

        Assert.False(decision.ShouldActivate);
        Assert.True(decision.ShouldReleasePreparedMedia);
        Assert.False(lateSuccess);
        Assert.Equal(StartupLogoPreparationAction.None, coordinator.BeginPreparation().Action);
        Assert.Equal(StartupLogoDiagnosticCode.NotReadyAtFirstLanding, Assert.Single(coordinator.DrainDiagnostics()).Code);
    }

    [Fact]
    public void PreparationFailure_IsDiagnosedOnce_NoRetryNoPlaceholderAndNativeForever()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        coordinator.BeginPreparation();

        Assert.True(coordinator.IsPreparing);
        bool firstFailure = coordinator.ReportPreparationFailed("PNG CRC mismatch");
        Assert.False(coordinator.IsPreparing);
        bool secondFailure = coordinator.ReportPreparationFailed("second detail ignored");
        bool lateSuccess = coordinator.ReportPreparationSucceeded();
        StartupLogoPresentationDecision presentation = coordinator.EvaluateFirstLanding(StartupLogoTestData.Native());
        StartupLogoCleanupDecision cleanup = coordinator.NotifyNativeLandingUnloading();

        Assert.True(firstFailure);
        Assert.False(secondFailure);
        Assert.False(lateSuccess);
        Assert.False(presentation.ShouldActivate);
        Assert.False(presentation.ShouldReleasePreparedMedia);
        Assert.False(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.PreparationFailed, diagnostic.Code);
        Assert.Contains("PNG CRC mismatch", diagnostic.Message);
        Assert.Equal("Hero", diagnostic.CandidateId);
        Assert.Equal("author.mod", diagnostic.DeclaringModId);
    }

    [Fact]
    public void AwaitingFirstLanding_TracksPreparingThenReadyUntilOnceOnlyEvaluation()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.Register(StartupLogoTestData.Static(), "author.mod");
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));

        Assert.False(coordinator.IsAwaitingFirstLanding);
        coordinator.BeginPreparation();
        Assert.True(coordinator.IsAwaitingFirstLanding);
        Assert.True(coordinator.ReportPreparationSucceeded());
        Assert.True(coordinator.IsAwaitingFirstLanding);

        StartupLogoPresentationDecision decision =
            coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.25f));

        Assert.True(decision.ShouldActivate);
        Assert.False(coordinator.IsAwaitingFirstLanding);
        Assert.False(coordinator.EvaluateFirstLanding(StartupLogoTestData.Native(0.25f)).ShouldActivate);
        Assert.False(coordinator.IsAwaitingFirstLanding);
    }

    [Fact]
    public void AwaitingFirstLanding_IsFalseAfterPreparationFailureOrNativeCleanup()
    {
        StartupLogoCoordinator failed = new();
        failed.Register(StartupLogoTestData.Static(), "author.mod");
        failed.LoadSelection(StartupLogoSelection.FromConfiguration("Hero"));
        failed.BeginPreparation();
        Assert.True(failed.IsAwaitingFirstLanding);

        Assert.True(failed.ReportPreparationFailed("PNG CRC mismatch"));
        Assert.False(failed.IsAwaitingFirstLanding);
        Assert.False(failed.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
        Assert.False(failed.IsAwaitingFirstLanding);

        StartupLogoCoordinator ready =
            StartupLogoTestData.ReadyCoordinator("Hero", out StartupLogoRegistrationResult registration);
        Assert.True(registration.Accepted);
        Assert.True(ready.IsAwaitingFirstLanding);

        StartupLogoCleanupDecision cleanup = ready.NotifyNativeLandingUnloading();

        Assert.True(cleanup.ShouldReleaseCustomObjects);
        Assert.False(cleanup.ShouldRestoreNativeImages);
        Assert.False(ready.IsAwaitingFirstLanding);
        Assert.False(ready.EvaluateFirstLanding(StartupLogoTestData.Native()).ShouldActivate);
        Assert.False(ready.IsAwaitingFirstLanding);
    }
}
