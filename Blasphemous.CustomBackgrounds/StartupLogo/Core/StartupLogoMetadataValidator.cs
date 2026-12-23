using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Result of validating one raw registration declaration.</summary>
public sealed class StartupLogoMetadataValidationResult
{
    internal StartupLogoMetadataValidationResult(
        StartupLogoMetadata metadata,
        IList<StartupLogoDiagnostic> diagnostics)
    {
        Metadata = metadata;
        Diagnostics = diagnostics;
    }

    /// <summary>Validated canonical metadata, or null when rejected.</summary>
    public StartupLogoMetadata Metadata { get; }

    /// <summary>Whether the declaration is valid. Warnings do not make it invalid.</summary>
    public bool IsValid => Metadata != null;

    /// <summary>All validation diagnostics, including warnings for otherwise valid candidates.</summary>
    public IList<StartupLogoDiagnostic> Diagnostics { get; }
}

/// <summary>
/// Pure metadata contract validation. No registry ownership or media access happens here.
/// </summary>
public static class StartupLogoMetadataValidator
{
    private static readonly string[] LegacyMenuFields =
    {
        "textColor",
        "localization",
        "blocksVanillaCounterpart",
        "disablesVanillaCounterpart",
        "acquisitionType",
        "acquisitionFlag",
        "activeFlag",
    };

    /// <summary>
    /// Validates a declaration. Unknown properties are ignored; the seven recognized legacy menu fields produce
    /// warnings only when their property names match exactly, including ordinal case-sensitive camelCase.
    /// </summary>
    public static StartupLogoMetadataValidationResult Validate(
        StartupLogoDeclaration declaration,
        string declaringModId)
    {
        List<StartupLogoDiagnostic> diagnostics = new();
        if (declaration == null)
        {
            diagnostics.Add(Error(
                StartupLogoDiagnosticCode.InvalidRegistration,
                "Startup logo registration was rejected: metadata was null.",
                null,
                declaringModId));
            return new StartupLogoMetadataValidationResult(null, diagnostics.AsReadOnly());
        }

        string canonicalName = declaration.Name == null ? null : declaration.Name.Trim();
        string diagnosticId = string.IsNullOrEmpty(canonicalName) ? "(missing)" : canonicalName;

        AddLegacyWarnings(diagnostics, declaration.DeclaredPropertyNames, diagnosticId, declaringModId);

        bool invalid = false;
        if (declaration.Name == null || canonicalName.Length == 0)
        {
            invalid = true;
            diagnostics.Add(Error(
                StartupLogoDiagnosticCode.MissingOrInvalidName,
                $"Startup logo registration for '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: 'name' must be a non-empty string.",
                diagnosticId,
                declaringModId));
        }

        if (IsBlank(declaration.FileName))
        {
            invalid = true;
            diagnostics.Add(Error(
                StartupLogoDiagnosticCode.MissingOrInvalidFileName,
                $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: 'fileName' must be a non-empty string.",
                diagnosticId,
                declaringModId));
        }

        StartupLogoSpriteType spriteType = default;
        bool validSpriteType = TryParseSpriteType(declaration.SpriteType, out spriteType);
        if (!validSpriteType)
        {
            invalid = true;
            diagnostics.Add(Error(
                StartupLogoDiagnosticCode.MissingOrUnsupportedSpriteType,
                $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: 'spriteType' must be exactly 'Static' or 'Animated'.",
                diagnosticId,
                declaringModId));
        }

        StartupLogoFitType fitType = default;
        bool validFitType = TryParseFitType(declaration.FitType, out fitType);
        if (!validFitType)
        {
            invalid = true;
            diagnostics.Add(Error(
                StartupLogoDiagnosticCode.MissingOrUnsupportedFitType,
                $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: 'fitType' must be exactly 'FitScreenRatio', 'KeepRatioFitScreen', 'KeepRatioFillScreen' or 'KeepOriginalResolution'.",
                diagnosticId,
                declaringModId));
        }

        StartupLogoSpriteImport spriteImport = null;
        StartupLogoAnimationImport animationImport = null;
        if (validSpriteType && spriteType == StartupLogoSpriteType.Static)
        {
            string reason;
            if (!TryValidateSpriteImport(declaration.SpriteImportInfo, out spriteImport, out reason))
            {
                invalid = true;
                diagnostics.Add(Error(
                    StartupLogoDiagnosticCode.InvalidSpriteImportInfo,
                    $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: invalid 'spriteImportInfo' for Static ({reason}).",
                    diagnosticId,
                    declaringModId));
            }
        }
        else if (validSpriteType && spriteType == StartupLogoSpriteType.Animated)
        {
            string reason;
            if (!TryValidateAnimationImport(declaration.AnimationImportInfo, out animationImport, out reason))
            {
                invalid = true;
                diagnostics.Add(Error(
                    StartupLogoDiagnosticCode.InvalidAnimationImportInfo,
                    $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' was rejected: invalid 'animationImportInfo' for Animated ({reason}).",
                    diagnosticId,
                    declaringModId));
            }
        }

        if (invalid)
        {
            return new StartupLogoMetadataValidationResult(null, diagnostics.AsReadOnly());
        }

        StartupLogoMetadata metadata = new(
            canonicalName,
            declaration.FileName,
            spriteType,
            fitType,
            spriteImport,
            animationImport);
        return new StartupLogoMetadataValidationResult(metadata, diagnostics.AsReadOnly());
    }

    private static void AddLegacyWarnings(
        List<StartupLogoDiagnostic> diagnostics,
        string[] declaredProperties,
        string diagnosticId,
        string declaringModId)
    {
        if (declaredProperties == null)
        {
            return;
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string legacyField in LegacyMenuFields)
        {
            foreach (string propertyName in declaredProperties)
            {
                if (propertyName == null
                    || !string.Equals(propertyName, legacyField, StringComparison.Ordinal)
                    || !seen.Add(legacyField))
                {
                    continue;
                }

                diagnostics.Add(new StartupLogoDiagnostic(
                    StartupLogoDiagnosticCode.LegacyMenuFieldIgnored,
                    StartupLogoDiagnosticSeverity.Warning,
                    $"Startup logo registration '{diagnosticId}' declared by '{DescribeMod(declaringModId)}' contains legacy menu field '{legacyField}'. It is inert for the Startup Logo Page and was ignored; remove it from startup logo metadata.",
                    diagnosticId,
                    declaringModId));
            }
        }
    }

    private static bool TryParseSpriteType(string value, out StartupLogoSpriteType result)
    {
        if (string.Equals(value, nameof(StartupLogoSpriteType.Static), StringComparison.Ordinal))
        {
            result = StartupLogoSpriteType.Static;
            return true;
        }

        if (string.Equals(value, nameof(StartupLogoSpriteType.Animated), StringComparison.Ordinal))
        {
            result = StartupLogoSpriteType.Animated;
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryParseFitType(string value, out StartupLogoFitType result)
    {
        if (string.Equals(value, nameof(StartupLogoFitType.FitScreenRatio), StringComparison.Ordinal))
        {
            result = StartupLogoFitType.FitScreenRatio;
            return true;
        }

        if (string.Equals(value, nameof(StartupLogoFitType.KeepRatioFitScreen), StringComparison.Ordinal))
        {
            result = StartupLogoFitType.KeepRatioFitScreen;
            return true;
        }

        if (string.Equals(value, nameof(StartupLogoFitType.KeepRatioFillScreen), StringComparison.Ordinal))
        {
            result = StartupLogoFitType.KeepRatioFillScreen;
            return true;
        }

        if (string.Equals(value, nameof(StartupLogoFitType.KeepOriginalResolution), StringComparison.Ordinal))
        {
            result = StartupLogoFitType.KeepOriginalResolution;
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryValidateSpriteImport(
        StartupLogoSpriteImportDeclaration declaration,
        out StartupLogoSpriteImport result,
        out string reason)
    {
        result = null;
        if (declaration == null || !declaration.IsPresent)
        {
            reason = "the required object is missing";
            return false;
        }

        if (declaration.HasInvalidValues)
        {
            reason = "a value has an incompatible type or shape";
            return false;
        }

        if (!TryPositiveInt(declaration.PixelsPerUnit, out int pixelsPerUnit))
        {
            reason = "'PixelsPerUnit' must be a positive 32-bit integer";
            return false;
        }

        if (!IsFinite(declaration.PivotX)
            || !IsFinite(declaration.PivotY)
            || !IsFinite(declaration.PivotZ)
            || declaration.PivotX < 0d
            || declaration.PivotX > 1d
            || declaration.PivotY < 0d
            || declaration.PivotY > 1d)
        {
            reason = "'Pivot' must have finite X, Y and Z components with normalized X and Y in the inclusive range 0..1";
            return false;
        }

        float pivotX = (float)declaration.PivotX;
        float pivotY = (float)declaration.PivotY;
        float pivotZ = (float)declaration.PivotZ;
        if (!IsFinite(pivotX) || !IsFinite(pivotY) || !IsFinite(pivotZ))
        {
            reason = "'Pivot' components must be representable as finite single-precision values";
            return false;
        }

        result = new StartupLogoSpriteImport(pixelsPerUnit, pivotX, pivotY, pivotZ);
        reason = null;
        return true;
    }

    private static bool TryValidateAnimationImport(
        StartupLogoAnimationImportDeclaration declaration,
        out StartupLogoAnimationImport result,
        out string reason)
    {
        result = null;
        if (declaration == null || !declaration.IsPresent)
        {
            reason = "the required object is missing";
            return false;
        }

        if (declaration.HasInvalidValues)
        {
            reason = "a value has an incompatible type or shape";
            return false;
        }

        if (!TryPositiveInt(declaration.Width, out int width))
        {
            reason = "'Width' must be a positive 32-bit integer";
            return false;
        }

        if (!TryPositiveInt(declaration.Height, out int height))
        {
            reason = "'Height' must be a positive 32-bit integer";
            return false;
        }

        if (!IsFinite(declaration.SecondsPerFrame)
            || declaration.SecondsPerFrame <= 0d
            || !IsFinite((float)declaration.SecondsPerFrame)
            || (float)declaration.SecondsPerFrame <= 0f)
        {
            reason = "'SecondsPerFrame' must be positive and finite";
            return false;
        }

        result = new StartupLogoAnimationImport(width, height, (float)declaration.SecondsPerFrame);
        reason = null;
        return true;
    }

    private static bool TryPositiveInt(double value, out int result)
    {
        if (!IsFinite(value)
            || value <= 0d
            || value > int.MaxValue
            || Math.Truncate(value) != value)
        {
            result = 0;
            return false;
        }

        result = (int)value;
        return true;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private static string DescribeMod(string declaringModId) =>
        IsBlank(declaringModId) ? "(unknown)" : declaringModId;

    private static bool IsBlank(string value) => value == null || value.Trim().Length == 0;

    private static StartupLogoDiagnostic Error(
        StartupLogoDiagnosticCode code,
        string message,
        string candidateId,
        string declaringModId) =>
        new(code, StartupLogoDiagnosticSeverity.Error, message, candidateId, declaringModId);
}
