using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Content classification derived from an animated background's source bytes and file name.
/// </summary>
internal enum AnimationContentKind
{
    /// <summary>
    /// The source is not GIF content and may be handled as a raster candidate.
    /// </summary>
    NonGifRaster,

    /// <summary>
    /// The source starts with a complete GIF87a signature.
    /// </summary>
    Gif87a,

    /// <summary>
    /// The source starts with a complete GIF89a signature.
    /// </summary>
    Gif89a,

    /// <summary>
    /// The file is named like a GIF or starts with a GIF marker without a complete supported signature.
    /// </summary>
    InvalidOrUnsupportedGif
}

/// <summary>
/// Categories of animated background import failures.
/// </summary>
public enum AnimationImportFailureKind
{
    /// <summary>
    /// The source asset is missing or cannot be read.
    /// </summary>
    MissingAsset,

    /// <summary>
    /// The source is named or marked as GIF content but is not a complete supported GIF signature.
    /// </summary>
    InvalidOrUnsupportedGif,

    /// <summary>
    /// A non-GIF raster or a structurally valid GIF frame could not be decoded/composed into usable pixels.
    /// For GIF input this includes rejected LZW code streams and output errors (the decoder's
    /// <see cref="Blasphemous.CustomBackgrounds.Gif.GifDecodeFailureKind.DecodeOrCompositionFailed"/> category), such as an out-of-range code or an
    /// incorrect pixel count, rather than malformed GIF container framing.
    /// </summary>
    ImageDecodeFailed,

    /// <summary>
    /// A non-GIF raster has no fixed-grid animationImportInfo.
    /// </summary>
    MissingAnimationImportInfo,

    /// <summary>
    /// A concrete fixed-grid setting is absent or unusable.
    /// </summary>
    InvalidAnimationImportInfo,

    /// <summary>
    /// Fixed-grid settings were supplied for GIF content.
    /// </summary>
    MisplacedAnimationImportInfo,

    /// <summary>
    /// The decoded raster cannot be divided into the requested cells.
    /// </summary>
    InvalidGridDimensions,

    /// <summary>
    /// GIF content was classified correctly, but this integration does not yet provide a GIF decoder.
    /// </summary>
    GifDecodingUnavailable,

    /// <summary>
    /// The background configuration JSON could not be read completely enough to construct any background.
    /// </summary>
    InvalidBackgroundConfiguration,

    /// <summary>
    /// A GIF has a valid signature but its container structure is malformed: block or extension framing,
    /// descriptors, colour table lengths, the declared minimum-code-size field, image-data sub-block
    /// lengths, or excess data or nonzero padding bits after the end-of-information code. Once container
    /// framing is accepted, failures to expand the compressed codes into pixels - such as an
    /// invalid/undefined code, a truncated code stream or the wrong pixel count - are reported as
    /// <see cref="ImageDecodeFailed"/>.
    /// </summary>
    InvalidGifStructure,

    /// <summary>
    /// A GIF requires more canvas, frames, encoded bytes or decoded memory than the explicit caller budget allows.
    /// </summary>
    GifBudgetExceeded,

    /// <summary>
    /// A GIF is well formed but uses a feature not implemented by this decoder path.
    /// </summary>
    UnsupportedGifFeature
}

/// <summary>
/// Inputs to the pure managed animated background import policy.
/// </summary>
internal sealed class AnimationImportRequest
{
    /// <summary>
    /// The affected background name when it is available.
    /// </summary>
    public string BackgroundName { get; }

    /// <summary>
    /// The affected data file name.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// The original source bytes, or null when the source asset is missing or unreadable.
    /// </summary>
    public byte[] SourceBytes { get; }

    /// <summary>
    /// Raw fixed-grid settings, or null when animationImportInfo is absent.
    /// </summary>
    public AnimationImportSettings ImportSettings { get; }

    /// <summary>
    /// The verified raster width reported by a successful decode, or null when decoding failed.
    /// </summary>
    public int? DecodedWidth { get; }

    /// <summary>
    /// The verified raster height reported by a successful decode, or null when decoding failed.
    /// </summary>
    public int? DecodedHeight { get; }

    /// <summary>
    /// Creates a policy request from source bytes, decoded dimensions, and background settings.
    /// </summary>
    public AnimationImportRequest(
        string backgroundName,
        string fileName,
        byte[] sourceBytes,
        AnimationImportSettings importSettings,
        int? decodedWidth,
        int? decodedHeight)
    {
        BackgroundName = backgroundName;
        FileName = fileName;
        SourceBytes = sourceBytes;
        ImportSettings = importSettings;
        DecodedWidth = decodedWidth;
        DecodedHeight = decodedHeight;
    }
}

/// <summary>
/// A verified cell of a fixed-grid spritesheet in decoded raster coordinates.
/// </summary>
internal sealed class AnimationCell
{
    /// <summary>
    /// Left offset in decoded raster pixels.
    /// </summary>
    public int X { get; }

    /// <summary>
    /// Bottom offset in decoded raster pixels.
    /// </summary>
    public int Y { get; }

    /// <summary>
    /// Cell width in pixels.
    /// </summary>
    public int Width { get; }

    /// <summary>
    /// Cell height in pixels.
    /// </summary>
    public int Height { get; }

    internal AnimationCell(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }
}

/// <summary>
/// The validated import path and fixed-grid frame plan.
/// </summary>
internal sealed class AnimationImportPlan
{
    /// <summary>
    /// The content kind selected from the original bytes.
    /// </summary>
    public AnimationContentKind ContentKind { get; }

    /// <summary>
    /// Whether the selected path is a GIF background path.
    /// </summary>
    public bool IsGif => ContentKind == AnimationContentKind.Gif87a || ContentKind == AnimationContentKind.Gif89a;

    /// <summary>
    /// Verified decoded raster width for a fixed-grid spritesheet.
    /// </summary>
    public int? DecodedWidth { get; }

    /// <summary>
    /// Verified decoded raster height for a fixed-grid spritesheet.
    /// </summary>
    public int? DecodedHeight { get; }

    /// <summary>
    /// Verified frame width for a fixed-grid spritesheet.
    /// </summary>
    public int? FrameWidth { get; }

    /// <summary>
    /// Verified frame height for a fixed-grid spritesheet.
    /// </summary>
    public int? FrameHeight { get; }

    /// <summary>
    /// Number of frame columns for a fixed-grid spritesheet.
    /// </summary>
    public int? Columns { get; }

    /// <summary>
    /// Number of frame rows for a fixed-grid spritesheet.
    /// </summary>
    public int? Rows { get; }

    /// <summary>
    /// Number of frames declared by a valid fixed-grid spritesheet.
    /// </summary>
    public int? FrameCount { get; }

    /// <summary>
    /// Uniform interval between fixed-grid frames in seconds.
    /// </summary>
    public float? SecondsPerFrame { get; }

    /// <summary>
    /// Every fixed-grid cell in display order: bottom-to-top rows, left-to-right within a row.
    /// </summary>
    public ReadOnlyCollection<AnimationCell> Cells { get; }

    internal AnimationImportPlan(
        AnimationContentKind contentKind,
        int? decodedWidth,
        int? decodedHeight,
        int? frameWidth,
        int? frameHeight,
        int? columns,
        int? rows,
        int? frameCount,
        float? secondsPerFrame,
        AnimationCell[] cells)
    {
        ContentKind = contentKind;
        DecodedWidth = decodedWidth;
        DecodedHeight = decodedHeight;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        Columns = columns;
        Rows = rows;
        FrameCount = frameCount;
        SecondsPerFrame = secondsPerFrame;
        Cells = Array.AsReadOnly(cells);
    }
}

/// <summary>
/// Pure managed policy for animated background source classification and fixed-grid validation.
/// </summary>
internal static class AnimationImportPolicy
{
    /// <summary>
    /// Classifies source bytes before an image loader is selected. A file name alone never
    /// selects the GIF path; a .gif name or a truncated GIF marker is classified as invalid GIF.
    /// </summary>
    public static AnimationContentKind Classify(byte[] sourceBytes, string fileName)
    {
        if (sourceBytes == null)
            throw new ArgumentNullException(nameof(sourceBytes));

        if (HasSignature(sourceBytes, "GIF87a"))
            return AnimationContentKind.Gif87a;
        if (HasSignature(sourceBytes, "GIF89a"))
            return AnimationContentKind.Gif89a;

        if (HasGifExtension(fileName) || HasGifMarker(sourceBytes))
            return AnimationContentKind.InvalidOrUnsupportedGif;

        return AnimationContentKind.NonGifRaster;
    }

    /// <summary>
    /// Evaluates source classification, fixed-grid settings, and verified raster dimensions.
    /// GIF content with no fixed-grid settings returns a GIF import plan for the decoder integration.
    /// </summary>
    public static AnimationImportPlan Evaluate(AnimationImportRequest request)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        string context = DescribeContext(request.BackgroundName, request.FileName);
        if (request.SourceBytes == null)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.MissingAsset,
                request.BackgroundName,
                request.FileName,
                null,
                $"{context}: asset error: the source file is missing or could not be read.");
        }

        AnimationContentKind contentKind = Classify(request.SourceBytes, request.FileName);

        if (contentKind == AnimationContentKind.InvalidOrUnsupportedGif)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidOrUnsupportedGif,
                request.BackgroundName,
                request.FileName,
                null,
                $"{context}: GIF error: the source does not start with a complete GIF87a or GIF89a signature; it is invalid or unsupported GIF content.");
        }

        if (contentKind == AnimationContentKind.Gif87a || contentKind == AnimationContentKind.Gif89a)
        {
            if (request.ImportSettings != null)
            {
                throw new AnimationImportException(
                    AnimationImportFailureKind.MisplacedAnimationImportInfo,
                    request.BackgroundName,
                    request.FileName,
                    "animationImportInfo",
                    $"{context}: configuration error: `animationImportInfo` is misplaced for {(contentKind == AnimationContentKind.Gif87a ? "GIF87a" : "GIF89a")} content; omit fixed-grid settings (Width, Height, SecondsPerFrame) for GIF backgrounds.");
            }

            return new AnimationImportPlan(contentKind, null, null, null, null, null, null, null, null, new AnimationCell[0]);
        }

        if (!request.DecodedWidth.HasValue || !request.DecodedHeight.HasValue
            || request.DecodedWidth.Value <= 0 || request.DecodedHeight.Value <= 0)
        {
            string decodedWidthText = request.DecodedWidth.HasValue ? request.DecodedWidth.Value.ToString(CultureInfo.InvariantCulture) : "unavailable";
            string decodedHeightText = request.DecodedHeight.HasValue ? request.DecodedHeight.Value.ToString(CultureInfo.InvariantCulture) : "unavailable";
            throw new AnimationImportException(
                AnimationImportFailureKind.ImageDecodeFailed,
                request.BackgroundName,
                request.FileName,
                null,
                $"{context}: image error: the non-GIF source could not be decoded to a raster with positive verified dimensions (decoded width {decodedWidthText}, height {decodedHeightText}).");
        }

        if (request.ImportSettings == null)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.MissingAnimationImportInfo,
                request.BackgroundName,
                request.FileName,
                "animationImportInfo",
                $"{context}: configuration error: `animationImportInfo` is missing for decoded raster {request.DecodedWidth.Value}x{request.DecodedHeight.Value}; `Width`, `Height`, and `SecondsPerFrame` are required for a fixed-grid spritesheet.");
        }

        int decodedWidth = request.DecodedWidth.Value;
        int decodedHeight = request.DecodedHeight.Value;
        float secondsPerFrame = ValidateSettings(
            request.ImportSettings,
            request.BackgroundName,
            request.FileName,
            decodedWidth,
            decodedHeight,
            out int frameWidth,
            out int frameHeight);
        if (frameWidth > decodedWidth || frameHeight > decodedHeight)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidGridDimensions,
                request.BackgroundName,
                request.FileName,
                "animationImportInfo",
                $"{context}: grid error: requested cell size {frameWidth}x{frameHeight} does not fit decoded raster {decodedWidth}x{decodedHeight}; both cell dimensions must fit and the raster must contain at least one complete cell.");
        }

        int widthRemainder = decodedWidth % frameWidth;
        int heightRemainder = decodedHeight % frameHeight;
        if (widthRemainder != 0 || heightRemainder != 0)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidGridDimensions,
                request.BackgroundName,
                request.FileName,
                "animationImportInfo",
                $"{context}: grid error: decoded raster {decodedWidth}x{decodedHeight} cannot be divided into cells of {frameWidth}x{frameHeight} without remainder (width remainder {widthRemainder}, height remainder {heightRemainder}); both axes must divide exactly.");
        }

        int columns = decodedWidth / frameWidth;
        int rows = decodedHeight / frameHeight;
        long frameCount = (long)columns * rows;
        if (columns < 1 || rows < 1 || frameCount > int.MaxValue)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidGridDimensions,
                request.BackgroundName,
                request.FileName,
                "animationImportInfo",
                $"{context}: grid error: requested cell size {frameWidth}x{frameHeight} cannot produce a usable frame set for decoded raster {decodedWidth}x{decodedHeight}; at least one cell must exist and the frame count must fit in a 32-bit integer.");
        }

        AnimationCell[] cells = new AnimationCell[(int)frameCount];
        int frameIndex = 0;
        for (int y = decodedHeight - frameHeight; y >= 0; y -= frameHeight)
        {
            for (int x = 0; x <= decodedWidth - frameWidth; x += frameWidth)
            {
                cells[frameIndex++] = new AnimationCell(x, y, frameWidth, frameHeight);
            }
        }

        return new AnimationImportPlan(
            contentKind,
            decodedWidth,
            decodedHeight,
            frameWidth,
            frameHeight,
            columns,
            rows,
            cells.Length,
            secondsPerFrame,
            cells);
    }

    private static bool HasSignature(byte[] sourceBytes, string signature)
    {
        if (sourceBytes.Length < signature.Length)
            return false;

        for (int index = 0; index < signature.Length; index++)
        {
            if (sourceBytes[index] != (byte)signature[index])
                return false;
        }
        return true;
    }

    private static bool HasGifMarker(byte[] sourceBytes)
    {
        const string marker = "GIF";
        if (sourceBytes.Length < marker.Length)
            return false;

        for (int index = 0; index < marker.Length; index++)
        {
            if (sourceBytes[index] != (byte)marker[index])
                return false;
        }
        return true;
    }

    private static bool HasGifExtension(string fileName)
    {
        return !string.IsNullOrEmpty(fileName) && fileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
    }

    internal static float ValidateSettings(
        AnimationImportSettings settings,
        string backgroundName,
        string fileName,
        int? decodedWidth,
        int? decodedHeight,
        out int frameWidth,
        out int frameHeight)
    {
        string context = DescribeContext(backgroundName, fileName);
        string raster = decodedWidth.HasValue && decodedHeight.HasValue
            ? $" for decoded raster {decodedWidth.Value}x{decodedHeight.Value}"
            : string.Empty;

        ValidateReadableSettings(settings, backgroundName, fileName, context, raster);

        frameWidth = ValidatePositiveInteger(
            settings.WidthValue,
            "animationImportInfo.Width",
            backgroundName,
            fileName,
            context,
            raster);
        frameHeight = ValidatePositiveInteger(
            settings.HeightValue,
            "animationImportInfo.Height",
            backgroundName,
            fileName,
            context,
            raster);
        return ValidateSecondsPerFrame(
            settings.SecondsPerFrameValue,
            backgroundName,
            fileName,
            context,
            raster);
    }

    internal static int ValidateWidthForGetter(AnimationImportSettings settings)
    {
        string context = DescribeContext(null, null);
        ValidateReadableSettings(settings, null, null, context, string.Empty);
        return ValidatePositiveInteger(
            settings.WidthValue, "animationImportInfo.Width", null, null, context, string.Empty);
    }

    internal static int ValidateHeightForGetter(AnimationImportSettings settings)
    {
        string context = DescribeContext(null, null);
        ValidateReadableSettings(settings, null, null, context, string.Empty);
        return ValidatePositiveInteger(
            settings.HeightValue, "animationImportInfo.Height", null, null, context, string.Empty);
    }

    internal static float ValidateSecondsPerFrameForGetter(AnimationImportSettings settings)
    {
        string context = DescribeContext(null, null);
        ValidateReadableSettings(settings, null, null, context, string.Empty);
        return ValidateSecondsPerFrame(
            settings.SecondsPerFrameValue, null, null, context, string.Empty);
    }

    private static void ValidateReadableSettings(
        AnimationImportSettings settings,
        string backgroundName,
        string fileName,
        string context,
        string raster)
    {
        if (settings.UnreadableReason != null)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidAnimationImportInfo,
                backgroundName,
                fileName,
                "animationImportInfo",
                $"{context}: configuration error: `animationImportInfo`{raster} could not be read as JSON: {settings.UnreadableReason}",
                settings.ParseException);
        }

        if (!settings.IsStructured)
        {
            AnimationImportValue suppliedValue = settings.TopLevelValue;
            string valueText = suppliedValue.Kind == AnimationImportValueKind.Missing
                ? "missing"
                : suppliedValue.RawText;
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidAnimationImportInfo,
                backgroundName,
                fileName,
                "animationImportInfo",
                $"{context}: configuration error: `animationImportInfo`{raster} must be an object with `Width`, `Height`, and `SecondsPerFrame` settings; value was {valueText} (JSON {suppliedValue.JsonTypeName}).");
        }
    }

    private static int ValidatePositiveInteger(
        AnimationImportValue rawValue,
        string settingName,
        string backgroundName,
        string fileName,
        string context,
        string raster)
    {
        string badReason = DescribeBadValue(rawValue, true);
        if (badReason != null)
            throw InvalidSetting(settingName, badReason, "it must be a positive integer", rawValue, backgroundName, fileName, context, raster);

        if (rawValue.Number.Value > int.MaxValue)
            throw InvalidSetting(settingName, "is out of range for a 32-bit integer", "it must be a positive integer", rawValue, backgroundName, fileName, context, raster);

        return (int)rawValue.Number.Value;
    }

    private static float ValidateSecondsPerFrame(
        AnimationImportValue rawValue,
        string backgroundName,
        string fileName,
        string context,
        string raster)
    {
        string badReason = DescribeBadValue(rawValue, false);
        if (badReason != null)
            throw InvalidSetting("animationImportInfo.SecondsPerFrame", badReason, "it must be a positive finite number", rawValue, backgroundName, fileName, context, raster);

        float seconds = (float)rawValue.Number.Value;
        if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
            throw InvalidSetting("animationImportInfo.SecondsPerFrame", "is not representable as a positive finite 32-bit float", "it must be a positive finite number", rawValue, backgroundName, fileName, context, raster);

        return seconds;
    }

    private static string DescribeBadValue(AnimationImportValue rawValue, bool requireIntegral)
    {
        if (rawValue.Kind == AnimationImportValueKind.Missing)
            return "is missing";
        if (rawValue.Kind == AnimationImportValueKind.Null)
            return "is a JSON null";
        if (rawValue.Kind == AnimationImportValueKind.InvalidNumber)
            return $"is a JSON number that could not be read as a finite numeric value ({rawValue.Error})";
        if (rawValue.Kind != AnimationImportValueKind.Number)
            return $"is a JSON {rawValue.JsonTypeName}";

        double value = rawValue.Number.Value;
        if (double.IsNaN(value) || double.IsInfinity(value))
            return "is non-finite";
        if (value == 0d)
            return "is zero";
        if (value < 0d)
            return "is negative";
        if (requireIntegral && Math.Truncate(value) != value)
            return "is non-integral";
        return null;
    }

    private static AnimationImportException InvalidSetting(
        string settingName,
        string badReason,
        string requirement,
        AnimationImportValue rawValue,
        string backgroundName,
        string fileName,
        string context,
        string raster)
    {
        string valueText = rawValue.Kind != AnimationImportValueKind.Missing
            ? rawValue.RawText
            : "missing";
        return new AnimationImportException(
            AnimationImportFailureKind.InvalidAnimationImportInfo,
            backgroundName,
            fileName,
            settingName,
            $"{context}: configuration error: `{settingName}`{raster} {badReason}; {requirement}, but value was {valueText}.");
    }

    internal static string DescribeContext(string backgroundName, string fileName)
    {
        StringBuilder message = new StringBuilder();
        message.Append(string.IsNullOrEmpty(backgroundName)
            ? "Animated background"
            : $"Animated background `{backgroundName}`");
        message.Append(string.IsNullOrEmpty(fileName)
            ? ", file name not specified"
            : $", file `{fileName}`");
        return message.ToString();
    }
}
