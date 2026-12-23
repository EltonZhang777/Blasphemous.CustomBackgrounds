using Blasphemous.CustomBackgrounds.Components.Animations;
using System.Collections.Generic;
using System.Text;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.Animations;

public class AnimationImportPolicyTests
{
    [Theory]
    [InlineData("GIF87a", "banner.png", "Gif87a")]
    [InlineData("GIF89a", "banner.jpg", "Gif89a")]
    [InlineData("GIF89a", "banner", "Gif89a")]
    public void Classify_CompleteGifSignature_SelectsGifFromBytesRegardlessOfExtension(
        string signature,
        string fileName,
        string expectedKind)
    {
        byte[] source = Encoding.ASCII.GetBytes(signature + "; trailing bytes are not needed for classification");

        AnimationContentKind actual = AnimationImportPolicy.Classify(source, fileName);

        Assert.Equal(expectedKind, actual.ToString());
    }

    [Theory]
    [InlineData("GIF87a", "Gif87a")]
    [InlineData("GIF89a", "Gif89a")]
    public void Evaluate_CompleteGifWithNoFixedGridSettings_SelectsGifPath(
        string signature,
        string expectedKind)
    {
        byte[] source = Encoding.ASCII.GetBytes(signature + "; body belongs to the GIF decoder");

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("Hero GIF", "hero.png", source, null, null, null));

        Assert.Equal(expectedKind, plan.ContentKind.ToString());
        Assert.True(plan.IsGif);
        Assert.Null(plan.FrameCount);
        Assert.Empty(plan.Cells);
    }

    [Fact]
    public void Evaluate_GifWithAnyFixedGridSettings_ReportsMisplacedSetting()
    {
        byte[] source = Encoding.ASCII.GetBytes("GIF89a; body belongs to the GIF decoder");
        var settings = new AnimationImportSettings(16, 8, 0.25);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Hero GIF", "hero.png", source, settings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.MisplacedAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Equal("Hero GIF", error.BackgroundName);
        Assert.Equal("hero.png", error.FileName);
        Assert.Contains("Hero GIF", error.Message);
        Assert.Contains("hero.png", error.Message);
        Assert.Contains("configuration error", error.Message);
        Assert.Contains("animationImportInfo", error.Message);
        Assert.Contains("GIF89a", error.Message);
    }

    [Fact]
    public void Evaluate_ValidMultiRowSheet_ProducesEveryCellInExistingDisplayOrder()
    {
        byte[] source = NonGifRasterBytes();
        var settings = new AnimationImportSettings(2, 2, 0.125);

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("Four Frames", "sheet.png", source, settings, 4, 4));

        Assert.Equal(AnimationContentKind.NonGifRaster, plan.ContentKind);
        Assert.False(plan.IsGif);
        Assert.Equal(4, plan.DecodedWidth);
        Assert.Equal(4, plan.DecodedHeight);
        Assert.Equal(2, plan.FrameWidth);
        Assert.Equal(2, plan.FrameHeight);
        Assert.Equal(2, plan.Columns);
        Assert.Equal(2, plan.Rows);
        Assert.Equal(4, plan.FrameCount);
        Assert.Equal(0.125f, plan.SecondsPerFrame);
        Assert.Equal(4, plan.Cells.Count);
        AssertCell(plan.Cells[0], 0, 2, 2, 2);
        AssertCell(plan.Cells[1], 2, 2, 2, 2);
        AssertCell(plan.Cells[2], 0, 0, 2, 2);
        AssertCell(plan.Cells[3], 2, 0, 2, 2);
    }

    [Fact]
    public void Evaluate_ValidOneRowSheet_ProducesLeftToRightFrames()
    {
        var settings = new AnimationImportSettings(2, 2, 0.5);

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("One Row", "row.png", NonGifRasterBytes(), settings, 6, 2));

        Assert.Equal(1, plan.Rows);
        Assert.Equal(3, plan.Columns);
        Assert.Equal(3, plan.FrameCount);
        Assert.Equal(3, plan.Cells.Count);
        AssertCell(plan.Cells[0], 0, 0, 2, 2);
        AssertCell(plan.Cells[1], 2, 0, 2, 2);
        AssertCell(plan.Cells[2], 4, 0, 2, 2);
        Assert.Equal(0.5f, plan.SecondsPerFrame);
    }

    [Fact]
    public void Evaluate_ValidOneCellSheet_ProducesOneFullRasterFrame()
    {
        var settings = new AnimationImportSettings(3, 5, 2f);

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("One Cell", "cell.png", NonGifRasterBytes(), settings, 3, 5));

        Assert.Equal(1, plan.Rows);
        Assert.Equal(1, plan.Columns);
        Assert.Equal(1, plan.FrameCount);
        Assert.Single(plan.Cells);
        AssertCell(plan.Cells[0], 0, 0, 3, 5);
        Assert.Equal(2f, plan.SecondsPerFrame);
    }

    public static IEnumerable<object[]> InvalidWidthCases()
    {
        yield return new object[] { null!, "missing" };
        yield return new object[] { 0d, "zero" };
        yield return new object[] { -4d, "negative" };
        yield return new object[] { 2.5d, "non-integral" };
        yield return new object[] { double.NaN, "non-finite" };
        yield return new object[] { double.PositiveInfinity, "non-finite" };
        yield return new object[] { 2147483648d, "out of range" };
    }

    public static IEnumerable<object[]> InvalidHeightCases()
    {
        yield return new object[] { null!, "missing" };
        yield return new object[] { 0d, "zero" };
        yield return new object[] { -8d, "negative" };
        yield return new object[] { 1.25d, "non-integral" };
        yield return new object[] { double.NaN, "non-finite" };
        yield return new object[] { double.NegativeInfinity, "non-finite" };
        yield return new object[] { 2147483648d, "out of range" };
    }

    [Theory]
    [MemberData(nameof(InvalidWidthCases))]
    public void Evaluate_InvalidWidth_NamesWidthAndConcreteCause(double? width, string cause)
    {
        AssertInvalidSetting(new AnimationImportSettings(width, 8, 0.25), "animationImportInfo.Width", cause);
    }

    [Theory]
    [MemberData(nameof(InvalidHeightCases))]
    public void Evaluate_InvalidHeight_NamesHeightAndConcreteCause(double? height, string cause)
    {
        AssertInvalidSetting(new AnimationImportSettings(16, height, 0.25), "animationImportInfo.Height", cause);
    }

    [Theory]
    [InlineData(null, "missing")]
    [InlineData(0d, "zero")]
    [InlineData(-0.25d, "negative")]
    [InlineData(double.NaN, "non-finite")]
    [InlineData(double.PositiveInfinity, "non-finite")]
    [InlineData(double.NegativeInfinity, "non-finite")]
    [InlineData(1e-50d, "not representable")]
    [InlineData(1e40d, "not representable")]
    public void Evaluate_InvalidSecondsPerFrame_NamesSettingAndConcreteCause(double? seconds, string cause)
    {
        AssertInvalidSetting(new AnimationImportSettings(16, 8, seconds), "animationImportInfo.SecondsPerFrame", cause);
    }

    [Fact]
    public void Evaluate_NonGifRasterWithoutAnimationImportInfo_ReportsMissingSetting()
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Missing Settings", "sheet.png", NonGifRasterBytes(), null, 60, 32)));

        Assert.Equal(AnimationImportFailureKind.MissingAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        AssertContext(error, "Missing Settings", "sheet.png");
        Assert.Contains("configuration error", error.Message);
        Assert.Contains("missing", error.Message);
        Assert.Contains("animationImportInfo", error.Message);
        Assert.Contains("60x32", error.Message);
    }

    [Theory]
    [InlineData(34, 16, 16, 8, 2, 0)]
    [InlineData(32, 18, 16, 8, 0, 2)]
    [InlineData(33, 17, 16, 8, 1, 1)]
    public void Evaluate_RasterWithDivisionalRemainder_RejectsGridWithDimensionsAndCellSize(
        int decodedWidth,
        int decodedHeight,
        int cellWidth,
        int cellHeight,
        int widthRemainder,
        int heightRemainder)
    {
        AnimationImportException error = AssertGridError(decodedWidth, decodedHeight, cellWidth, cellHeight);

        Assert.Contains("remainder", error.Message);
        Assert.Contains($"width remainder {widthRemainder}", error.Message);
        Assert.Contains($"height remainder {heightRemainder}", error.Message);
    }

    [Theory]
    [InlineData(32, 8)]
    [InlineData(8, 32)]
    [InlineData(20, 20)]
    public void Evaluate_CellLargerThanDecodedRaster_RejectsOversizedGrid(
        int cellWidth,
        int cellHeight)
    {
        AnimationImportException error = AssertGridError(16, 16, cellWidth, cellHeight);

        Assert.Contains("does not fit", error.Message);
        Assert.Contains("at least one complete cell", error.Message);
    }

    [Fact]
    public void Evaluate_GridWithMoreCellsThanAFrameArrayCanHold_RejectsBeforeCreatingCells()
    {
        var settings = new AnimationImportSettings(1, 1, 0.25);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Impossible Grid", "huge.png", NonGifRasterBytes(), settings, int.MaxValue, 3)));

        Assert.Equal(AnimationImportFailureKind.InvalidGridDimensions, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        AssertContext(error, "Impossible Grid", "huge.png");
        Assert.Contains("grid error", error.Message);
        Assert.Contains("2147483647x3", error.Message);
        Assert.Contains("1x1", error.Message);
        Assert.Contains("frame count", error.Message);
        Assert.Contains("32-bit integer", error.Message);
    }

    [Theory]
    [InlineData("hero.png")]
    [InlineData("hero.gif")]
    [InlineData("")]
    public void Evaluate_MissingSourceAsset_ReportsAssetErrorBeforeClassifying(string fileName)
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Missing File", fileName, null, new AnimationImportSettings(16, 8, 0.25), null, null)));

        Assert.Equal(AnimationImportFailureKind.MissingAsset, error.FailureKind);
        Assert.Null(error.SettingName);
        Assert.Equal("Missing File", error.BackgroundName);
        Assert.Equal(fileName, error.FileName);
        Assert.Contains("Missing File", error.Message);
        Assert.Contains("asset error", error.Message);
        Assert.Contains("missing", error.Message);
        Assert.DoesNotContain("configuration error", error.Message);
        Assert.DoesNotContain("GIF error", error.Message);
    }

    [Theory]
    [InlineData("hero.gif")]
    [InlineData("hero.GIF")]
    public void Evaluate_GifFileNameWithoutCompleteSignature_ReportsInvalidGifNotMissingSettings(string fileName)
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Fake GIF", fileName, NonGifRasterBytes(), null, null, null)));

        AssertInvalidGif(error, "Fake GIF", fileName);
    }

    [Theory]
    [InlineData("GIF")]
    [InlineData("GIF8")]
    [InlineData("GIF87")]
    [InlineData("GIF89")]
    [InlineData("GIF89b")]
    public void Evaluate_TruncatedOrUnsupportedGifMarker_ReportsInvalidGifWithoutRequiringSettings(string marker)
    {
        byte[] source = Encoding.ASCII.GetBytes(marker);

        Assert.Equal(AnimationContentKind.InvalidOrUnsupportedGif, AnimationImportPolicy.Classify(source, "hero.png"));
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Broken Marker", "hero.png", source, null, null, null)));

        AssertInvalidGif(error, "Broken Marker", "hero.png");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(64, -1)]
    [InlineData(null, null)]
    public void Evaluate_NonGifRasterThatDidNotDecodeToPositiveDimensions_ReportsImageError(int? decodedWidth, int? decodedHeight)
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Damaged Raster", "broken.png", NonGifRasterBytes(), null, decodedWidth, decodedHeight)));

        Assert.Equal(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
        Assert.Null(error.SettingName);
        AssertContext(error, "Damaged Raster", "broken.png");
        Assert.Contains("image error", error.Message);
        Assert.DoesNotContain("configuration error", error.Message);
        Assert.DoesNotContain("GIF error", error.Message);
    }

    [Fact]
    public void Evaluate_RandomBytesWithoutGifNameOrMarker_ReportsImageErrorRatherThanMissingGrid()
    {
        byte[] random = Encoding.ASCII.GetBytes("not an image and not a GIF");

        Assert.Equal(AnimationContentKind.NonGifRaster, AnimationImportPolicy.Classify(random, "mystery.png"));
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Random Asset", "mystery.png", random, null, null, null)));

        Assert.Equal(AnimationImportFailureKind.ImageDecodeFailed, error.FailureKind);
        AssertContext(error, "Random Asset", "mystery.png");
        Assert.Contains("image error", error.Message);
        Assert.DoesNotContain("animationImportInfo", error.Message);
    }

    [Fact]
    public void Classify_PngBytesWithPngName_DoesNotInferGifFromExtension()
    {
        Assert.Equal(AnimationContentKind.NonGifRaster, AnimationImportPolicy.Classify(NonGifRasterBytes(), "sheet.PNG"));
    }

    private static void AssertInvalidGif(AnimationImportException error, string backgroundName, string fileName)
    {
        Assert.Equal(AnimationImportFailureKind.InvalidOrUnsupportedGif, error.FailureKind);
        Assert.Null(error.SettingName);
        AssertContext(error, backgroundName, fileName);
        Assert.Contains("GIF error", error.Message);
        Assert.Contains("complete GIF87a or GIF89a signature", error.Message);
        Assert.DoesNotContain("animationImportInfo", error.Message);
        Assert.DoesNotContain("image error", error.Message);
    }

    private static AnimationImportException AssertGridError(
        int decodedWidth,
        int decodedHeight,
        int cellWidth,
        int cellHeight)
    {
        var settings = new AnimationImportSettings(cellWidth, cellHeight, 0.25);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Bad Grid", "sheet.png", NonGifRasterBytes(), settings, decodedWidth, decodedHeight)));

        Assert.Equal(AnimationImportFailureKind.InvalidGridDimensions, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        AssertContext(error, "Bad Grid", "sheet.png");
        Assert.Contains("grid error", error.Message);
        Assert.Contains($"{decodedWidth}x{decodedHeight}", error.Message);
        Assert.Contains($"{cellWidth}x{cellHeight}", error.Message);
        return error;
    }

    private static void AssertInvalidSetting(AnimationImportSettings settings, string settingName, string cause)
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Bad Settings", "sheet.png", NonGifRasterBytes(), settings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(settingName, error.SettingName);
        AssertContext(error, "Bad Settings", "sheet.png");
        Assert.Contains("configuration error", error.Message);
        Assert.Contains(settingName, error.Message);
        Assert.Contains(cause, error.Message);
        Assert.Contains("64x32", error.Message);
        double? rawValue = settingName.EndsWith(".Width")
            ? settings.Width
            : settingName.EndsWith(".Height")
                ? settings.Height
                : settings.SecondsPerFrame;
        if (rawValue.HasValue && !double.IsNaN(rawValue.Value) && !double.IsInfinity(rawValue.Value))
        {
            Assert.Contains(rawValue.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture), error.Message);
        }
        else if (!rawValue.HasValue)
        {
            Assert.Contains("missing", error.Message);
        }
    }

    private static void AssertContext(AnimationImportException error, string backgroundName, string fileName)
    {
        Assert.Equal(backgroundName, error.BackgroundName);
        Assert.Equal(fileName, error.FileName);
        Assert.Contains(backgroundName, error.Message);
        Assert.Contains(fileName, error.Message);
    }

    private static byte[] NonGifRasterBytes()
    {
        return new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };
    }

    private static void AssertCell(AnimationCell cell, int x, int y, int width, int height)
    {
        Assert.Equal(x, cell.X);
        Assert.Equal(y, cell.Y);
        Assert.Equal(width, cell.Width);
        Assert.Equal(height, cell.Height);
    }
}
