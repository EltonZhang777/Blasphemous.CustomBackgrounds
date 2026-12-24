using Blasphemous.CustomBackgrounds.Gif;
using System;
using System.Globalization;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Translates a structured decoder failure into the mod's existing contextual import
/// exception. Background name, authored file name, decoder category/cause and budget details
/// survive for both programmatic callers and the existing BaseBackground ModLog.Error path.
/// </summary>
internal static class GifImportDiagnostics
{
    internal static AnimationImportException ToImportException(GifDecodeError error, string backgroundName, string fileName)
    {
        if (error == null)
            throw new ArgumentNullException(nameof(error));

        string context = AnimationImportPolicy.DescribeContext(backgroundName, fileName);
        string location = error.EncodedByteOffset.HasValue
            ? " at encoded byte offset " + error.EncodedByteOffset.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        string frame = error.FrameIndex.HasValue
            ? ", frame index " + error.FrameIndex.Value.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        string budget = error.Limit == GifDecodeLimit.None
            ? string.Empty
            : "; budget " + error.LimitName
                + ", observed " + (error.ObservedValue.HasValue ? error.ObservedValue.Value.ToString(CultureInfo.InvariantCulture) : "unavailable")
                + ", allowed " + (error.AllowedValue.HasValue ? error.AllowedValue.Value.ToString(CultureInfo.InvariantCulture) : "unavailable");

        string message = context
            + ": GIF " + DescribeCategory(error.Kind) + " error: " + error.Kind
            + " [" + error.Cause + "]" + location + frame + budget + ": " + error.Message
            + " Nothing was registered; no raster fallback, placeholder or partial frame set was used.";

        return new AnimationImportException(
            MapFailureKind(error.Kind),
            backgroundName,
            fileName,
            null,
            message,
            null,
            error);
    }

    private static AnimationImportFailureKind MapFailureKind(GifDecodeFailureKind kind)
    {
        switch (kind)
        {
            case GifDecodeFailureKind.InvalidOrUnsupportedSignature:
                return AnimationImportFailureKind.InvalidOrUnsupportedGif;
            case GifDecodeFailureKind.MalformedStructureOrImage:
                return AnimationImportFailureKind.InvalidGifStructure;
            case GifDecodeFailureKind.BudgetExceeded:
                return AnimationImportFailureKind.GifBudgetExceeded;
            case GifDecodeFailureKind.UnsupportedFeature:
                return AnimationImportFailureKind.UnsupportedGifFeature;
            default:
                return AnimationImportFailureKind.ImageDecodeFailed;
        }
    }

    private static string DescribeCategory(GifDecodeFailureKind kind)
    {
        switch (kind)
        {
            case GifDecodeFailureKind.InvalidOrUnsupportedSignature:
                return "signature";
            case GifDecodeFailureKind.MalformedStructureOrImage:
                return "structure";
            case GifDecodeFailureKind.BudgetExceeded:
                return "budget";
            case GifDecodeFailureKind.UnsupportedFeature:
                return "feature";
            default:
                return "decode/composition";
        }
    }
}
