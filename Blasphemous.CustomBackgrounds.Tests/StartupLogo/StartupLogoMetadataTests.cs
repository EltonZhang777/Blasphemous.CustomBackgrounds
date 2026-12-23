using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoMetadataTests
{
    [Fact]
    public void ValidStatic_DefaultImport_UsesExistingConventionsAndTrimsOnlyIdentity()
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Static("  Hero Logo  ", " art/Hero.png ");

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
        Assert.Equal("Hero Logo", result.Metadata!.Name);
        Assert.Equal(" art/Hero.png ", result.Metadata.FileName);
        Assert.Equal(StartupLogoSpriteType.Static, result.Metadata.SpriteType);
        Assert.Equal(StartupLogoFitType.KeepRatioFitScreen, result.Metadata.FitType);
        Assert.Equal(32, result.Metadata.SpriteImportInfo!.PixelsPerUnit);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotX);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotY);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotZ);
        Assert.Null(result.Metadata.AnimationImportInfo);
    }

    [Fact]
    public void ValidStatic_ExplicitImport_AndEveryFitToken_AreAccepted()
    {
        foreach (StartupLogoFitType fit in new[]
        {
            StartupLogoFitType.FitScreenRatio,
            StartupLogoFitType.KeepRatioFitScreen,
            StartupLogoFitType.KeepRatioFillScreen,
            StartupLogoFitType.KeepOriginalResolution,
        })
        {
            StartupLogoDeclaration declaration = StartupLogoTestData.Static();
            declaration.FitType = fit.ToString();
            declaration.SpriteImportInfo = new StartupLogoSpriteImportDeclaration
            {
                IsPresent = true,
                PixelsPerUnit = 64,
                PivotX = 0,
                PivotY = 1,
                PivotZ = -0.25,
            };

            StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

            Assert.True(result.IsValid);
            Assert.Equal(fit, result.Metadata!.FitType);
            Assert.Equal(64, result.Metadata.SpriteImportInfo!.PixelsPerUnit);
            Assert.Equal(0f, result.Metadata.SpriteImportInfo.PivotX);
            Assert.Equal(1f, result.Metadata.SpriteImportInfo.PivotY);
            Assert.Equal(-0.25f, result.Metadata.SpriteImportInfo.PivotZ);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t")]
    public void Static_RequiresStableNonBlankName(string? name)
    {
        StartupLogoMetadataValidationResult result =
            StartupLogoMetadataValidator.Validate(StartupLogoTestData.Static(name!), "author.mod");

        Assert.False(result.IsValid);
        Assert.Null(result.Metadata);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidName);
        Assert.All(result.Diagnostics, d => Assert.Equal(StartupLogoDiagnosticSeverity.Error, d.Severity));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\t")]
    public void Static_RequiresNonBlankFileName(string? fileName)
    {
        StartupLogoMetadataValidationResult result =
            StartupLogoMetadataValidator.Validate(StartupLogoTestData.Static("Hero", fileName!), "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidFileName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("static")]
    [InlineData("Video")]
    [InlineData(" Static ")]
    public void Registration_RequiresExactSupportedSpriteType(string? spriteType)
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Static();
        declaration.SpriteType = spriteType!;

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedSpriteType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Contain")]
    [InlineData("KeepRatioFitScreen ")]
    [InlineData("4")]
    public void Registration_RequiresExactSupportedFitType(string? fitType)
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Static();
        declaration.FitType = fitType!;

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedFitType);
    }

    [Fact]
    public void AllMissingRequiredFields_ProduceStructuredErrorsWithoutOwningAnything()
    {
        StartupLogoCoordinator coordinator = new();

        StartupLogoRegistrationResult result = coordinator.Register(new StartupLogoDeclaration(), "author.mod");

        Assert.False(result.Accepted);
        Assert.Null(result.Metadata);
        Assert.True(result.Diagnostics.Count >= 4);
        Assert.All(result.Diagnostics, d => Assert.Equal(StartupLogoDiagnosticSeverity.Error, d.Severity));
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidName);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidFileName);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedSpriteType);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedFitType);
    }

    [Fact]
    public void NullDeclaration_IsRejectedAsInvalidRegistration()
    {
        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(null!, "author.mod");

        Assert.False(result.IsValid);
        Assert.Single(result.Diagnostics);
        Assert.Equal(StartupLogoDiagnosticCode.InvalidRegistration, result.Diagnostics[0].Code);
        Assert.Equal("author.mod", result.Diagnostics[0].DeclaringModId);
    }

    [Theory]
    [InlineData(0, 0.5, 0.5, 0.5)]
    [InlineData(-32, 0.5, 0.5, 0.5)]
    [InlineData(32.5, 0.5, 0.5, 0.5)]
    [InlineData(32, -0.01, 0.5, 0.5)]
    [InlineData(32, 0.5, 1.01, 0.5)]
    [InlineData(32, 0.5, 0.5, double.NaN)]
    [InlineData(32, double.PositiveInfinity, 0.5, 0.5)]
    [InlineData(32, 0.5, double.NegativeInfinity, 0.5)]
    [InlineData(32, 1e100, 0.5, 0.5)]
    public void Static_InvalidSpriteImportValues_AreRejected(
        double pixelsPerUnit,
        double pivotX,
        double pivotY,
        double pivotZ)
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Static();
        declaration.SpriteImportInfo = new StartupLogoSpriteImportDeclaration
        {
            IsPresent = true,
            PixelsPerUnit = pixelsPerUnit,
            PivotX = pivotX,
            PivotY = pivotY,
            PivotZ = pivotZ,
        };

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidSpriteImportInfo);
    }

    [Fact]
    public void Static_MissingOrMalformedSpriteImport_AndNonFiniteValues_AreRejected()
    {
        StartupLogoDeclaration missing = StartupLogoTestData.Static();
        missing.SpriteImportInfo = null!;
        StartupLogoDeclaration malformed = StartupLogoTestData.Static();
        malformed.SpriteImportInfo!.PivotX = double.NaN;
        malformed.SpriteImportInfo.HasInvalidValues = true;

        Assert.Contains(
            StartupLogoMetadataValidator.Validate(missing, "author.mod").Diagnostics,
            d => d.Code == StartupLogoDiagnosticCode.InvalidSpriteImportInfo);
        Assert.Contains(
            StartupLogoMetadataValidator.Validate(malformed, "author.mod").Diagnostics,
            d => d.Code == StartupLogoDiagnosticCode.InvalidSpriteImportInfo);
    }

    [Fact]
    public void ValidAnimatedContract_IsAcceptedButDelegateReportsUnsupportedWithoutMedia()
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(" Spinner "));

        StartupLogoRegistrationResult registration = coordinator.Register(StartupLogoTestData.Animated(), "author.mod");
        StartupLogoPreparationDecision decision = coordinator.BeginPreparation();

        Assert.True(registration.Accepted);
        Assert.Equal(StartupLogoSpriteType.Animated, registration.Metadata!.SpriteType);
        Assert.Equal(32, registration.Metadata.AnimationImportInfo!.Width);
        Assert.Equal(32, registration.Metadata.AnimationImportInfo.Height);
        Assert.Equal(0.1f, registration.Metadata.AnimationImportInfo.SecondsPerFrame);
        Assert.Null(registration.Metadata.SpriteImportInfo);
        Assert.Equal(StartupLogoPreparationAction.None, decision.Action);
        Assert.Null(decision.Metadata);
        StartupLogoDiagnostic diagnostic = Assert.Single(coordinator.DrainDiagnostics());
        Assert.Equal(StartupLogoDiagnosticCode.AnimatedNotSupported, diagnostic.Code);
        Assert.Equal("Spinner", diagnostic.CandidateId);
        Assert.Equal("author.mod", diagnostic.DeclaringModId);
    }

    [Theory]
    [InlineData(0, 32, 0.1)]
    [InlineData(-1, 32, 0.1)]
    [InlineData(32.5, 32, 0.1)]
    [InlineData(32, 0, 0.1)]
    [InlineData(32, -32, 0.1)]
    [InlineData(32, 32.5, 0.1)]
    [InlineData(32, 32, 0)]
    [InlineData(32, 32, -0.1)]
    [InlineData(32, 32, double.NaN)]
    [InlineData(32, 32, double.PositiveInfinity)]
    [InlineData(32, 32, double.MaxValue)]
    public void Animated_InvalidImportValues_AreRejectedBeforeOwningIdentifier(double width, double height, double seconds)
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Animated("  Spinner ");
        declaration.AnimationImportInfo!.Width = width;
        declaration.AnimationImportInfo.Height = height;
        declaration.AnimationImportInfo.SecondsPerFrame = seconds;
        StartupLogoCoordinator coordinator = new();

        StartupLogoRegistrationResult result = coordinator.Register(declaration, "author.mod");

        Assert.False(result.Accepted);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidAnimationImportInfo);
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration("Spinner"));
        Assert.Equal(StartupLogoPreparationAction.None, coordinator.BeginPreparation().Action);
        Assert.DoesNotContain(coordinator.DrainDiagnostics(), d => d.Code == StartupLogoDiagnosticCode.AnimatedNotSupported);
    }

    [Fact]
    public void Animated_MissingOrMalformedImport_AndNonFiniteSeconds_AreRejected()
    {
        StartupLogoDeclaration missing = StartupLogoTestData.Animated();
        missing.AnimationImportInfo = null!;
        StartupLogoDeclaration flagged = StartupLogoTestData.Animated();
        flagged.AnimationImportInfo!.HasInvalidValues = true;
        StartupLogoDeclaration overflow = StartupLogoTestData.Animated();
        overflow.AnimationImportInfo!.SecondsPerFrame = 1e100;

        foreach (StartupLogoDeclaration declaration in new[] { missing, flagged, overflow })
        {
            StartupLogoMetadataValidationResult result =
                StartupLogoMetadataValidator.Validate(declaration, "author.mod");
            Assert.False(result.IsValid);
            Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidAnimationImportInfo);
        }
    }

    [Fact]
    public void KnownLegacyMenuFields_WarnAndRemainInert_WhileUnknownFieldsAreSilent()
    {
        string[] legacy =
        {
            "textColor", "localization", "blocksVanillaCounterpart", "disablesVanillaCounterpart",
            "acquisitionType", "acquisitionFlag", "activeFlag",
        };
        StartupLogoDeclaration declaration = StartupLogoTestData.Static();
        declaration.DeclaredPropertyNames = legacy.Concat(new[] { "futureField", "anotherUnknown" }).ToArray();

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.True(result.IsValid);
        IList<StartupLogoDiagnostic> diagnostics = result.Diagnostics;
        Assert.Equal(legacy.Length, diagnostics.Count);
        Assert.All(diagnostics, d =>
        {
            Assert.Equal(StartupLogoDiagnosticCode.LegacyMenuFieldIgnored, d.Code);
            Assert.Equal(StartupLogoDiagnosticSeverity.Warning, d.Severity);
            Assert.Equal("Hero", d.CandidateId);
            Assert.Equal("author.mod", d.DeclaringModId);
        });
        foreach (string field in legacy)
        {
            Assert.Contains(diagnostics, d => d.Message.Contains(field));
        }
        Assert.Equal(StartupLogoSpriteType.Static, result.Metadata!.SpriteType);
        Assert.Equal(StartupLogoFitType.KeepRatioFitScreen, result.Metadata.FitType);
    }

    [Fact]
    public void InvalidCandidateWithLegacyFields_FailsForItsInvalidFieldsAsWellAsWarnings()
    {
        StartupLogoDeclaration declaration = StartupLogoTestData.Static("");
        declaration.DeclaredPropertyNames = new[] { "textColor", "acquisitionType" };

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration, "author.mod");

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Diagnostics.Count(d => d.Severity == StartupLogoDiagnosticSeverity.Warning));
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidName);
    }
}
