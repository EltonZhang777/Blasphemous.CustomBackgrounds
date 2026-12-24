namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>
/// The sprite modes understood by the dedicated Startup Logo Page metadata contract.
/// </summary>
public enum StartupLogoSpriteType
{
    /// <summary>One complete still image.</summary>
    Static,
    /// <summary>A fixed spritesheet partitioned into equal frames and looped while the native Landing remains.</summary>
    Animated,
}

/// <summary>
/// How a startup logo is fitted into the virtual 640x360 UI canvas.
/// </summary>
public enum StartupLogoFitType
{
    /// <summary>Stretch to the 640x360 virtual UI dimensions.</summary>
    FitScreenRatio,
    /// <summary>Preserve aspect ratio and fit entirely inside the virtual UI, letterboxing when necessary.</summary>
    KeepRatioFitScreen,
    /// <summary>Preserve aspect ratio and fill the virtual UI, cropping overflow.</summary>
    KeepRatioFillScreen,
    /// <summary>Use the prepared sprite's original pixel dimensions in the virtual UI.</summary>
    KeepOriginalResolution,
}

/// <summary>
/// Validated, immutable metadata owned by an accepted startup logo candidate.
/// </summary>
public sealed class StartupLogoMetadata
{
    internal StartupLogoMetadata(
        string name,
        string fileName,
        StartupLogoSpriteType spriteType,
        StartupLogoFitType fitType,
        StartupLogoSpriteImport spriteImportInfo,
        StartupLogoAnimationImport animationImportInfo)
    {
        Name = name;
        FileName = fileName;
        SpriteType = spriteType;
        FitType = fitType;
        SpriteImportInfo = spriteImportInfo;
        AnimationImportInfo = animationImportInfo;
    }

    /// <summary>Canonical identifier: trimmed, non-empty and ordinal case-sensitive.</summary>
    public string Name { get; }

    /// <summary>Data-file name relative to the declaring mod's data folder.</summary>
    public string FileName { get; }

    /// <summary>The validated sprite mode. Static uses one sprite; Animated uses every complete spritesheet frame.</summary>
    public StartupLogoSpriteType SpriteType { get; }

    /// <summary>The validated fitting rule.</summary>
    public StartupLogoFitType FitType { get; }

    /// <summary>Validated static import settings, or null for an Animated candidate.</summary>
    public StartupLogoSpriteImport SpriteImportInfo { get; }

    /// <summary>Validated animation import settings, or null for a Static candidate.</summary>
    public StartupLogoAnimationImport AnimationImportInfo { get; }
}

/// <summary>
/// Validated settings equivalent to the existing static sprite import conventions.
/// </summary>
public sealed class StartupLogoSpriteImport
{
    internal StartupLogoSpriteImport(int pixelsPerUnit, float pivotX, float pivotY, float pivotZ)
    {
        PixelsPerUnit = pixelsPerUnit;
        PivotX = pivotX;
        PivotY = pivotY;
        PivotZ = pivotZ;
    }

    /// <summary>Positive pixels-per-unit value.</summary>
    public int PixelsPerUnit { get; }

    /// <summary>Normalized horizontal pivot in the inclusive range 0..1.</summary>
    public float PivotX { get; }

    /// <summary>Normalized vertical pivot in the inclusive range 0..1.</summary>
    public float PivotY { get; }

    /// <summary>Finite Z component of the existing three-component pivot convention.</summary>
    public float PivotZ { get; }
}

/// <summary>
/// Validated animation import settings for an Animated startup logo: positive integer frame dimensions and a
/// positive finite per-frame duration. Registration validates these values; readiness additionally requires
/// a fixed spritesheet that tiles completely into the frames and successful preparation of every frame.
/// </summary>
public sealed class StartupLogoAnimationImport
{
    internal StartupLogoAnimationImport(int width, int height, float secondsPerFrame)
    {
        Width = width;
        Height = height;
        SecondsPerFrame = secondsPerFrame;
    }

    /// <summary>Positive spritesheet frame width.</summary>
    public int Width { get; }

    /// <summary>Positive spritesheet frame height.</summary>
    public int Height { get; }

    /// <summary>Positive, finite duration of one frame.</summary>
    public float SecondsPerFrame { get; }
}

/// <summary>
/// Untyped registration input. Adapters convert author metadata into this shape without deciding validity.
/// </summary>
public sealed class StartupLogoDeclaration
{
    /// <summary>Raw name; only surrounding whitespace is removed for identity.</summary>
    public string Name { get; set; }

    /// <summary>Raw data-file name.</summary>
    public string FileName { get; set; }

    /// <summary>Raw sprite type token.</summary>
    public string SpriteType { get; set; }

    /// <summary>Raw fit type token.</summary>
    public string FitType { get; set; }

    /// <summary>Raw static import object, if present.</summary>
    public StartupLogoSpriteImportDeclaration SpriteImportInfo { get; set; }

    /// <summary>Raw animation import object, if present.</summary>
    public StartupLogoAnimationImportDeclaration AnimationImportInfo { get; set; }

    /// <summary>Property names present in the source object, used only to recognize legacy fields.</summary>
    public string[] DeclaredPropertyNames { get; set; }
}

/// <summary>Untyped static import values; <see cref="HasInvalidValues"/> marks malformed source tokens.</summary>
public sealed class StartupLogoSpriteImportDeclaration
{
    /// <summary>Whether the source supplied this required object.</summary>
    public bool IsPresent { get; set; }

    /// <summary>Whether a supplied value had an incompatible JSON shape or type.</summary>
    public bool HasInvalidValues { get; set; }

    /// <summary>Pixels per unit; defaults to 32 when omitted.</summary>
    public double PixelsPerUnit { get; set; } = 32d;

    /// <summary>Horizontal pivot; defaults to 0.5 when omitted.</summary>
    public double PivotX { get; set; } = 0.5d;

    /// <summary>Vertical pivot; defaults to 0.5 when omitted.</summary>
    public double PivotY { get; set; } = 0.5d;

    /// <summary>Depth pivot; defaults to 0.5 when omitted.</summary>
    public double PivotZ { get; set; } = 0.5d;
}

/// <summary>Untyped animation import values; missing width, height or duration remain zero and fail validation.</summary>
public sealed class StartupLogoAnimationImportDeclaration
{
    /// <summary>Whether the source supplied this required object.</summary>
    public bool IsPresent { get; set; }

    /// <summary>Whether a supplied value had an incompatible JSON shape or type.</summary>
    public bool HasInvalidValues { get; set; }

    /// <summary>Frame width.</summary>
    public double Width { get; set; }

    /// <summary>Frame height.</summary>
    public double Height { get; set; }

    /// <summary>Frame duration in seconds.</summary>
    public double SecondsPerFrame { get; set; }
}
