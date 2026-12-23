using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoDeclarationReaderTests
{
    [Fact]
    public void StaticJson_AppliesExistingImportDefaultsAndFeedsPureValidator()
    {
        string json = "{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{\"PixelsPerUnit\":12}}";

        bool parsed = StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out string? error);
        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.True(parsed, error);
        Assert.Null(error);
        Assert.True(result.IsValid);
        Assert.Equal(12f, result.Metadata!.SpriteImportInfo!.PixelsPerUnit);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotX);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotY);
        Assert.Equal(0.5f, result.Metadata.SpriteImportInfo.PivotZ);
    }

    [Fact]
    public void ExplicitSpriteImport_AndAnimatedImport_AreReadFromTheirExactFields()
    {
        string staticJson = "{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"KeepRatioFillScreen\",\"spriteImportInfo\":{\"PixelsPerUnit\":64,\"Pivot\":{\"X\":0,\"Y\":1,\"Z\":-0.25}}}";
        string animatedJson = "{\"name\":\"Spin\",\"fileName\":\"spin.png\",\"spriteType\":\"Animated\",\"fitType\":\"KeepOriginalResolution\",\"animationImportInfo\":{\"Width\":128,\"Height\":64,\"SecondsPerFrame\":0.05}}";

        Assert.True(StartupLogoDeclarationReader.TryRead(staticJson, out StartupLogoDeclaration? staticDeclaration, out _));
        Assert.True(StartupLogoDeclarationReader.TryRead(animatedJson, out StartupLogoDeclaration? animatedDeclaration, out _));
        StartupLogoMetadataValidationResult staticResult =
            StartupLogoMetadataValidator.Validate(staticDeclaration!, "author.mod");
        StartupLogoMetadataValidationResult animatedResult =
            StartupLogoMetadataValidator.Validate(animatedDeclaration!, "author.mod");

        Assert.True(staticResult.IsValid);
        Assert.Equal(64f, staticResult.Metadata!.SpriteImportInfo!.PixelsPerUnit);
        Assert.Equal(0f, staticResult.Metadata.SpriteImportInfo.PivotX);
        Assert.Equal(1f, staticResult.Metadata.SpriteImportInfo.PivotY);
        Assert.Equal(-0.25f, staticResult.Metadata.SpriteImportInfo.PivotZ);
        Assert.Equal(StartupLogoFitType.KeepRatioFillScreen, staticResult.Metadata.FitType);
        Assert.True(animatedResult.IsValid);
        Assert.Equal(128f, animatedResult.Metadata!.AnimationImportInfo!.Width);
        Assert.Equal(64f, animatedResult.Metadata.AnimationImportInfo.Height);
        Assert.Equal(0.05f, animatedResult.Metadata.AnimationImportInfo.SecondsPerFrame);
    }

    [Fact]
    public void ExactLegacyProperties_Warn_AndUnknownLowercaseProperty_IsSilent()
    {
        string json = "{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{},\"textColor\":\"#fff\",\"localization\":{\"en\":\"ignored\"},\"textcolor\":\"lowercase is unknown\",\"arbitrary\":[1,2,3]}";
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.True(result.IsValid);
        Assert.Collection(
            result.Diagnostics,
            warning =>
            {
                Assert.Equal(StartupLogoDiagnosticCode.LegacyMenuFieldIgnored, warning.Code);
                Assert.Contains("legacy menu field 'textColor'", warning.Message);
            },
            warning =>
            {
                Assert.Equal(StartupLogoDiagnosticCode.LegacyMenuFieldIgnored, warning.Code);
                Assert.Contains("legacy menu field 'localization'", warning.Message);
            });
    }

    [Fact]
    public void LowercaseAndUppercaseVariantsOfLegacyFields_AreUnknownAndSilent()
    {
        string[] variants =
        {
            "\"textcolor\":\"ignored\"",
            "\"TEXTCOLOR\":\"ignored\"",
            "\"Localization\":\"mixed case is ignored\"",
            "\"LOCALIZATION\":\"ignored\"",
            "\"blocksvanillacounterpart\":true",
            "\"BLOCKSVANILLACOUNTERPART\":true",
            "\"disablesvanillacounterpart\":true",
            "\"DISABLESVANILLACOUNTERPART\":true",
            "\"acquisitiontype\":\"ignored\"",
            "\"ACQUISITIONTYPE\":\"ignored\"",
            "\"acquisitionflag\":\"ignored\"",
            "\"ACQUISITIONFLAG\":\"ignored\"",
            "\"activeflag\":\"ignored\"",
            "\"ACTIVEFLAG\":\"ignored\"",
        };
        string json = "{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{},"
            + string.Join(",", variants)
            + "}";
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.True(result.IsValid);
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("{")]
    public void NonObjectOrMalformedRoot_IsRejectedWithoutThrowing(string json)
    {
        Assert.False(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out string? error));
        Assert.Null(declaration);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyMetadata_IsRejectedWithoutThrowing(string json)
    {
        Assert.False(StartupLogoDeclarationReader.TryRead(json, out _, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void WrongRequiredFieldTypes_AreRejectedByValidatorNotCoerced()
    {
        string json = "{\"name\":42,\"fileName\":false,\"spriteType\":{},\"fitType\":[]}";
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidName);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidFileName);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedSpriteType);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrUnsupportedFitType);
    }

    [Theory]
    [InlineData("{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":null}")]
    [InlineData("{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":[]}")]
    [InlineData("{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{\"PixelsPerUnit\":\"32\"}}")]
    [InlineData("{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{\"Pivot\":{\"X\":\"0.5\"}}}")]
    [InlineData("{\"name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{\"Pivot\":[0.5,0.5]}}")]
    public void MalformedStaticImport_IsRejectedByValidator(string json)
    {
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidSpriteImportInfo);
    }

    [Theory]
    [InlineData("{\"name\":\"Spin\",\"fileName\":\"spin.png\",\"spriteType\":\"Animated\",\"fitType\":\"FitScreenRatio\"}")]
    [InlineData("{\"name\":\"Spin\",\"fileName\":\"spin.png\",\"spriteType\":\"Animated\",\"fitType\":\"FitScreenRatio\",\"animationImportInfo\":{\"Width\":32,\"Height\":32,\"SecondsPerFrame\":\"0.1\"}}")]
    [InlineData("{\"name\":\"Spin\",\"fileName\":\"spin.png\",\"spriteType\":\"Animated\",\"fitType\":\"FitScreenRatio\",\"animationImportInfo\":{\"Width\":32,\"Height\":0,\"SecondsPerFrame\":0.1}}")]
    public void MissingOrMalformedAnimatedImport_IsRejectedByValidator(string json)
    {
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.InvalidAnimationImportInfo);
    }

    [Fact]
    public void PropertyNamesAndEnumTokens_AreExactOrdinal()
    {
        string json = "{\"Name\":\"Hero\",\"fileName\":\"hero.png\",\"spriteType\":\"Static\",\"fitType\":\"FitScreenRatio\",\"spriteImportInfo\":{}}";
        Assert.True(StartupLogoDeclarationReader.TryRead(json, out StartupLogoDeclaration? declaration, out _));

        StartupLogoMetadataValidationResult result = StartupLogoMetadataValidator.Validate(declaration!, "author.mod");

        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidName);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == StartupLogoDiagnosticCode.MissingOrInvalidFileName);
    }
}
