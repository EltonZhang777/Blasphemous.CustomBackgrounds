namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>RectTransform sizing decision for the non-interactive custom image.</summary>
public sealed class StartupLogoLayoutResult
{
    internal StartupLogoLayoutResult(float width, float height, bool preserveAspect)
    {
        Width = width;
        Height = height;
        PreserveAspect = preserveAspect;
    }

    /// <summary>Width in virtual UI units.</summary>
    public float Width { get; }

    /// <summary>Height in virtual UI units.</summary>
    public float Height { get; }

    /// <summary>Image preserveAspect setting for this fit mode.</summary>
    public bool PreserveAspect { get; }
}

/// <summary>
/// Pure fitting rules matching the mod's existing virtual 640x360 background layout conventions.
/// </summary>
public static class StartupLogoLayout
{
    /// <summary>Virtual UI width.</summary>
    public const float UiWidth = 640f;

    /// <summary>Virtual UI height.</summary>
    public const float UiHeight = 360f;

    /// <summary>Computes the centered custom image size for the sprite's pixel dimensions and selected fit.</summary>
    public static StartupLogoLayoutResult Calculate(
        StartupLogoFitType fitType,
        float spriteWidth,
        float spriteHeight)
    {
        switch (fitType)
        {
            case StartupLogoFitType.FitScreenRatio:
                return new StartupLogoLayoutResult(UiWidth, UiHeight, false);
            case StartupLogoFitType.KeepRatioFillScreen:
                return Fill(spriteWidth, spriteHeight);
            case StartupLogoFitType.KeepRatioFitScreen:
                return Fit(spriteWidth, spriteHeight);
            case StartupLogoFitType.KeepOriginalResolution:
                return new StartupLogoLayoutResult(spriteWidth, spriteHeight, true);
            default:
                return new StartupLogoLayoutResult(UiWidth, UiHeight, false);
        }
    }

    private static StartupLogoLayoutResult Fill(float spriteWidth, float spriteHeight)
    {
        float aspect = spriteWidth / spriteHeight;
        if (aspect > UiWidth / UiHeight)
        {
            float scale = spriteHeight / UiHeight;
            return new StartupLogoLayoutResult(spriteWidth / scale, UiHeight, true);
        }
        else
        {
            float scale = spriteWidth / UiWidth;
            return new StartupLogoLayoutResult(UiWidth, spriteHeight / scale, true);
        }
    }

    private static StartupLogoLayoutResult Fit(float spriteWidth, float spriteHeight)
    {
        float aspect = spriteWidth / spriteHeight;
        if (aspect > UiWidth / UiHeight)
        {
            return new StartupLogoLayoutResult(UiWidth, spriteHeight / (spriteWidth / UiWidth), true);
        }
        else
        {
            return new StartupLogoLayoutResult(spriteWidth / (spriteHeight / UiHeight), UiHeight, true);
        }
    }
}
