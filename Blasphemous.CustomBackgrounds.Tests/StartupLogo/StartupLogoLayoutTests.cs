using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoLayoutTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(320, 180)]
    [InlineData(1920, 1080)]
    [InlineData(100, 900)]
    public void FitScreenRatio_UsesVirtualScreenAndAllowsNonUniformAspect(float width, float height)
    {
        StartupLogoLayoutResult result = StartupLogoLayout.Calculate(StartupLogoFitType.FitScreenRatio, width, height);

        Assert.Equal(640f, result.Width, 4);
        Assert.Equal(360f, result.Height, 4);
        Assert.False(result.PreserveAspect);
    }

    [Theory]
    [InlineData(320, 180, 320f, 180f)]
    [InlineData(1, 1, 1f, 1f)]
    [InlineData(1920, 1080, 1920f, 1080f)]
    [InlineData(333, 777, 333f, 777f)]
    public void KeepOriginalResolution_UsesDecodedSpriteSizeAndPreservesAspect(
        float spriteWidth,
        float spriteHeight,
        float expectedWidth,
        float expectedHeight)
    {
        StartupLogoLayoutResult result =
            StartupLogoLayout.Calculate(StartupLogoFitType.KeepOriginalResolution, spriteWidth, spriteHeight);

        Assert.Equal(expectedWidth, result.Width, 4);
        Assert.Equal(expectedHeight, result.Height, 4);
        Assert.True(result.PreserveAspect);
    }

    [Theory]
    [InlineData(640, 360, 640f, 360f)]
    [InlineData(1920, 1080, 640f, 360f)]
    [InlineData(1920, 800, 864f, 360f)]
    [InlineData(4000, 1000, 1440f, 360f)]
    [InlineData(400, 800, 640f, 1280f)]
    [InlineData(100, 1000, 640f, 6400f)]
    public void KeepRatioFillScreen_CoversVirtualScreenWithoutDistortion(
        float spriteWidth,
        float spriteHeight,
        float expectedWidth,
        float expectedHeight)
    {
        StartupLogoLayoutResult result =
            StartupLogoLayout.Calculate(StartupLogoFitType.KeepRatioFillScreen, spriteWidth, spriteHeight);

        Assert.Equal(expectedWidth, result.Width, 3);
        Assert.Equal(expectedHeight, result.Height, 3);
        Assert.True(result.PreserveAspect);
        Assert.True(result.Width >= 640f && result.Height >= 360f);
        Assert.Equal(spriteWidth / spriteHeight, result.Width / result.Height, 4);
    }

    [Theory]
    [InlineData(640, 360, 640f, 360f)]
    [InlineData(1920, 1080, 640f, 360f)]
    [InlineData(1920, 800, 640f, 266.66667f)]
    [InlineData(4000, 1000, 640f, 160f)]
    [InlineData(400, 800, 180f, 360f)]
    [InlineData(100, 1000, 36f, 360f)]
    public void KeepRatioFitScreen_ContainsWholeSpriteWithinVirtualScreen(
        float spriteWidth,
        float spriteHeight,
        float expectedWidth,
        float expectedHeight)
    {
        StartupLogoLayoutResult result =
            StartupLogoLayout.Calculate(StartupLogoFitType.KeepRatioFitScreen, spriteWidth, spriteHeight);

        Assert.Equal(expectedWidth, result.Width, 3);
        Assert.Equal(expectedHeight, result.Height, 3);
        Assert.True(result.PreserveAspect);
        Assert.True(result.Width <= 640f && result.Height <= 360f);
        Assert.Equal(spriteWidth / spriteHeight, result.Width / result.Height, 4);
    }

    [Fact]
    public void Layout_IsDeterministicAndIndependentOfFitEnumerationValues()
    {
        StartupLogoLayoutResult first =
            StartupLogoLayout.Calculate(StartupLogoFitType.KeepRatioFitScreen, 1366, 768);
        StartupLogoLayoutResult second =
            StartupLogoLayout.Calculate(StartupLogoFitType.KeepRatioFitScreen, 1366, 768);

        Assert.NotSame(first, second);
        Assert.Equal(first.Width, second.Width);
        Assert.Equal(first.Height, second.Height);
        Assert.Equal(first.PreserveAspect, second.PreserveAspect);
    }
}
