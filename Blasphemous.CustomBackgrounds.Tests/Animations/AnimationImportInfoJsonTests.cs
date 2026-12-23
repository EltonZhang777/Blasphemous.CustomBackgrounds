using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Newtonsoft.Json;
using System;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.Animations;

public class AnimationImportInfoJsonTests
{
    private static readonly byte[] RasterBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    [Fact]
    public void Json_ValidLegacySettings_RetainExistingPublicValuesAndProduceOneCellPlan()
    {
        AnimationImportInfo info = Deserialize(
            "{\"Width\":1920,\"Height\":1080,\"SecondsPerFrame\":0.03333}");

        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(0.03333f, info.SecondsPerFrame);
        Assert.Equal(1920d, info.ImportSettings.Width);
        Assert.Equal(1080d, info.ImportSettings.Height);
        Assert.Equal(0.03333d, info.ImportSettings.SecondsPerFrame);

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("Legacy Sheet", "sheet.png", RasterBytes, info.ImportSettings, 1920, 1080));

        Assert.Equal(1, plan.FrameCount);
        Assert.Equal(1920, plan.FrameWidth);
        Assert.Equal(1080, plan.FrameHeight);
        Assert.Equal(info.SecondsPerFrame, plan.SecondsPerFrame);
    }

    [Theory]
    [InlineData("{\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width")]
    [InlineData("{\"Width\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Height")]
    [InlineData("{\"Width\":2,\"Height\":2}", "animationImportInfo.SecondsPerFrame")]
    [InlineData("{\"Width\":1.5,\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width")]
    [InlineData("{\"Width\":2,\"Height\":2.25,\"SecondsPerFrame\":0.25}", "animationImportInfo.Height")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"NaN\"}", "animationImportInfo.SecondsPerFrame")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"Infinity\"}", "animationImportInfo.SecondsPerFrame")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":1e40}", "animationImportInfo.SecondsPerFrame")]
    [InlineData("{\"Width\":2147483648,\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width")]
    public void Json_UnusableRawSetting_DeserializesForContextualPolicyDiagnostic(string rawSettings, string expectedSetting)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Json Settings", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Equal("Json Settings", error.BackgroundName);
        Assert.Equal("sheet.png", error.FileName);
        Assert.Contains(expectedSetting, error.Message);
        Assert.Contains("configuration error", error.Message);
        Assert.Contains("sheet.png", error.Message);
        Assert.Contains("Json Settings", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":true,\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "boolean", "true")]
    [InlineData("{\"Width\":2,\"Height\":{\"value\":2},\"SecondsPerFrame\":0.25}", "animationImportInfo.Height", "object", "{\"value\":2}")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":[0.25]}", "animationImportInfo.SecondsPerFrame", "array", "[0.25]")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"fast\"}", "animationImportInfo.SecondsPerFrame", "string", "\"fast\"")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"NaN\"}", "animationImportInfo.SecondsPerFrame", "string", "\"NaN\"")]
    [InlineData("{\"Width\":null,\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "null", "null")]
    public void Json_WrongTokenType_ReportsActualJsonKindAndValue(
        string rawSettings,
        string expectedSetting,
        string expectedKind,
        string expectedValue)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Wrong Token", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Contains(expectedKind, error.Message.ToLowerInvariant());
        Assert.Contains($"value was {expectedValue}", error.Message);
        Assert.DoesNotContain("is non-finite", error.Message.ToLowerInvariant());
        Assert.DoesNotContain("value was NaN", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":2.6,\"Height\":2,\"SecondsPerFrame\":0.25}", "Width", "animationImportInfo.Width", "non-integral", "2.6")]
    [InlineData("{\"Width\":2,\"Height\":true,\"SecondsPerFrame\":0.25}", "Height", "animationImportInfo.Height", "boolean", "true")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"NaN\"}", "SecondsPerFrame", "animationImportInfo.SecondsPerFrame", "string", "\"NaN\"")]
    public void Json_InvalidRawSetting_LegacyGetterThrowsNamedDiagnosticInsteadOfZero(
        string rawSettings,
        string memberName,
        string expectedSetting,
        string expectedCause,
        string expectedValue)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() => ReadMember(info, memberName));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Contains("configuration error", error.Message);
        Assert.Contains(expectedCause, error.Message.ToLowerInvariant());
        Assert.Contains($"value was {expectedValue}", error.Message);
    }

    [Theory]
    [InlineData("true", "boolean", "true")]
    [InlineData("\"not an object\"", "string", "\"not an object\"")]
    [InlineData("[1,2]", "array", "[1,2]")]
    public void Json_NonObjectAnimationImportInfo_ReportsActualTokenKindAndValue(
        string rawSettings,
        string expectedKind,
        string expectedValue)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Wrong Shape", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("must be an object", error.Message);
        Assert.Contains(expectedKind, error.Message.ToLowerInvariant());
        Assert.Contains($"value was {expectedValue}", error.Message);
    }

    [Theory]
    [InlineData("{\"name\":\"Broken Value\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":}}")]
    [InlineData("{\"name\":\"Broken Comma\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2,,}}")]
    [InlineData("{\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2,,},\"name\":\"Broken Then Fields\"}")]
    public void Json_MalformedSettings_BaseBackgroundDeserializesAsUnreadableSentinel(string rawBackground)
    {
        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;

        Assert.NotNull(background);
        Assert.Equal("broken.png", background.fileName);
        Assert.NotNull(background.animationImportInfo);
        Assert.NotNull(background.animationImportInfo.ImportSettings);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    background.name,
                    background.fileName,
                    RasterBytes,
                    background.animationImportInfo.ImportSettings,
                    64,
                    32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("configuration error", error.Message);
        Assert.Contains("could not be read", error.Message);
        Assert.Contains(background.name, error.Message);
        Assert.Contains("broken.png", error.Message);
        JsonException parseError = Assert.IsAssignableFrom<JsonException>(error.InnerException);
        Assert.Contains(parseError.Message, error.Message);

        AnimationImportException getterError = Assert.Throws<AnimationImportException>(
            () => ReadMember(background.animationImportInfo, "Width"));
        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, getterError.FailureKind);
        Assert.Equal("animationImportInfo", getterError.SettingName);
        Assert.Contains("could not be read", getterError.Message);
    }

    [Theory]
    [InlineData("{\"name\":\"Broken GIF Value\",\"fileName\":\"hero.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":}}")]
    [InlineData("{\"name\":\"Broken GIF Comma\",\"fileName\":\"hero.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2,,}}")]
    public void Json_MalformedSettingsOnGif_RemainMisplacedConfiguration(string rawBackground)
    {
        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;
        byte[] gif = System.Text.Encoding.ASCII.GetBytes("GIF89a; decoder body");

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    background.name,
                    background.fileName,
                    gif,
                    background.animationImportInfo?.ImportSettings,
                    null,
                    null)));

        Assert.Equal(AnimationImportFailureKind.MisplacedAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("GIF89a", error.Message);
        Assert.Contains(background.name, error.Message);
        Assert.Contains("hero.gif", error.Message);
    }

    [Fact]
    public void Json_FractionalWidthIsNotRoundedOrCoercedIntoAUsableGrid()
    {
        AnimationImportInfo info = Deserialize(
            "{\"Width\":2.6,\"Height\":2,\"SecondsPerFrame\":0.25}");

        Assert.Equal(2.6d, info.ImportSettings.Width);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Fraction", "sheet.png", RasterBytes, info.ImportSettings, 4, 4)));

        Assert.Equal("animationImportInfo.Width", error.SettingName);
        Assert.Contains("non-integral", error.Message);
        Assert.Contains("2.6", error.Message);
    }

    [Fact]
    public void Json_MissingAnimationImportInfo_RemainsNullAndPolicyReportsMissingSetting()
    {
        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(
            "{\"name\":\"No Settings\",\"fileName\":\"sheet.png\",\"spriteType\":\"Animated\"}")!;

        Assert.Null(background.animationImportInfo);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    background.name,
                    background.fileName,
                    RasterBytes,
                    background.animationImportInfo?.ImportSettings,
                    64,
                    32)));

        Assert.Equal(AnimationImportFailureKind.MissingAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("No Settings", error.Message);
        Assert.Contains("missing", error.Message);
    }

    [Fact]
    public void Json_NonObjectAnimationImportInfo_IsRejectedAsConcreteConfigurationError()
    {
        AnimationImportInfo info = Deserialize("42");

        Assert.NotNull(info);
        Assert.False(info.ImportSettings.IsStructured);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Scalar Settings", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("must be an object", error.Message);
        Assert.Contains("Scalar Settings", error.Message);
        Assert.Contains("sheet.png", error.Message);
    }

    [Fact]
    public void Json_NonObjectAnimationImportInfoOnGif_IsStillMisplacedSetting()
    {
        AnimationImportInfo info = Deserialize("\"not an object\"");
        byte[] gif = System.Text.Encoding.ASCII.GetBytes("GIF89a; decoder body");

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("GIF Scalar", "hero.gif", gif, info.ImportSettings, null, null)));

        Assert.Equal(AnimationImportFailureKind.MisplacedAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("GIF89a", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":0.25")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":")]
    [InlineData("{\"Width\":2,")]
    public void Json_MalformedSettingWithoutClosingBrace_DeserializesAsUnreadableSentinel(string rawSettings)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        Assert.NotNull(info);
        Assert.False(info.ImportSettings.IsStructured);
        Assert.NotNull(info.ImportSettings.UnreadableReason);
        Assert.IsAssignableFrom<JsonException>(info.ImportSettings.ParseException);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("Missing Bracket", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));
        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("could not be read", error.Message);
        Assert.Contains("Missing Bracket", error.Message);
        Assert.Contains("sheet.png", error.Message);
    }

    [Fact]
    public void LegacyConstructor_ValidArguments_ExposeExistingMembersAndRawSettings()
    {
        var info = new AnimationImportInfo("Legacy", "sheet.png", 4, 2, 0.125f);

        Assert.Equal(4, info.Width);
        Assert.Equal(2, info.Height);
        Assert.Equal(0.125f, info.SecondsPerFrame);
        Assert.Equal(4d, info.ImportSettings.Width);
        Assert.Equal(2d, info.ImportSettings.Height);
        Assert.Equal(0.125d, info.ImportSettings.SecondsPerFrame);
    }

    [Theory]
    [InlineData(0, 8, 0.25f, "animationImportInfo.Width", "zero")]
    [InlineData(-4, 8, 0.25f, "animationImportInfo.Width", "negative")]
    [InlineData(16, 0, 0.25f, "animationImportInfo.Height", "zero")]
    [InlineData(16, -8, 0.25f, "animationImportInfo.Height", "negative")]
    [InlineData(16, 8, 0f, "animationImportInfo.SecondsPerFrame", "zero")]
    [InlineData(16, 8, -0.25f, "animationImportInfo.SecondsPerFrame", "negative")]
    [InlineData(16, 8, float.NaN, "animationImportInfo.SecondsPerFrame", "non-finite")]
    [InlineData(16, 8, float.PositiveInfinity, "animationImportInfo.SecondsPerFrame", "non-finite")]
    [InlineData(16, 8, float.NegativeInfinity, "animationImportInfo.SecondsPerFrame", "non-finite")]
    public void LegacyConstructor_InvalidArguments_ThrowConcreteNamedSettingError(
        int width,
        int height,
        float secondsPerFrame,
        string expectedSetting,
        string cause)
    {
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            new AnimationImportInfo("Legacy Bad", "sheet.png", width, height, secondsPerFrame));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Equal("Legacy Bad", error.BackgroundName);
        Assert.Equal("sheet.png", error.FileName);
        Assert.Contains("Legacy Bad", error.Message);
        Assert.Contains("sheet.png", error.Message);
        Assert.Contains(expectedSetting, error.Message);
        Assert.Contains(cause, error.Message);
    }

    [Fact]
    public void LegacyConstructor_PositiveFloatEpsilon_IsAcceptedAsFiniteInterval()
    {
        var info = new AnimationImportInfo("Tiny Interval", "sheet.png", 1, 1, float.Epsilon);

        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest("Tiny Interval", "sheet.png", RasterBytes, info.ImportSettings, 1, 1));

        Assert.Equal(float.Epsilon, plan.SecondsPerFrame);
    }

    [Fact]
    public void Json_ValidLineAndBlockCommentsWithBraceText_FullBaseBackgroundInfoDeserializesNormally()
    {
        string rawBackground = "{\n"
            + "  // outer } comment with { brace\n"
            + "  \"name\": \"Commented // Sheet { /* literal */ }\",\n"
            + "  \"fileName\": \"commented.png\",\n"
            + "  \"spriteType\": \"Animated\",\n"
            + "  \"animationImportInfo\": {\n"
            + "    // } line comment with { brace\n"
            + "    \"Width\": 4, /* } block comment with { brace */\n"
            + "    \"label\": \"value // not-a-comment /* } */ { still text\",\n"
            + "    /* multi\r\n       } line block comment { */ \"Height\": 2,\n"
            + "    \"SecondsPerFrame\": 0.25 // } trailing comment with {\n"
            + "  } // } settings closed, comment braces ignored {\n"
            + "}";

        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;

        Assert.Equal("Commented // Sheet { /* literal */ }", background.name);
        Assert.NotNull(background.animationImportInfo);
        Assert.Equal(4, background.animationImportInfo.Width);
        Assert.Equal(2, background.animationImportInfo.Height);
        Assert.Equal(0.25f, background.animationImportInfo.SecondsPerFrame);
        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest(
                background.name,
                background.fileName,
                RasterBytes,
                background.animationImportInfo.ImportSettings,
                8,
                4));
        Assert.Equal(4, plan.FrameCount);
        Assert.Equal(4, plan.FrameWidth);
        Assert.Equal(2, plan.FrameHeight);
        Assert.Equal(0.25f, plan.SecondsPerFrame);
    }

    [Fact]
    public void Json_ValidCommentsCrossingReaderBufferBoundary_FullBaseBackgroundInfoIsNotMisclassifiedAsMalformed()
    {
        string name = new string('n', 1400) + " // { literal /* } */";
        string blockComment = new string('b', 1400) + " } { // not a line ending ";
        string lineComment = new string('l', 1400) + " } { /* not a block ending */";
        string rawBackground = "{\"name\":\"" + name + "\",\"fileName\":\"buffered.png\","
            + "\"spriteType\":\"Animated\",\"animationImportInfo\":{/*" + blockComment + "*/ //" + lineComment + "\n"
            + "\"Width\":8,\"Height\":4,\"SecondsPerFrame\":0.125}}";

        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;

        Assert.Equal(name, background.name);
        Assert.NotNull(background.animationImportInfo);
        Assert.Equal(8, background.animationImportInfo.Width);
        Assert.Equal(4, background.animationImportInfo.Height);
        Assert.Equal(0.125f, background.animationImportInfo.SecondsPerFrame);
        Assert.True(background.animationImportInfo.ImportSettings.IsStructured);
        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest(
                background.name,
                background.fileName,
                RasterBytes,
                background.animationImportInfo.ImportSettings,
                16,
                8));
        Assert.Equal(4, plan.FrameCount);
        Assert.Equal(8, plan.FrameWidth);
        Assert.Equal(4, plan.FrameHeight);
    }

    [Fact]
    public void Json_MalformedSettingsAfterLargeCommentedBuffer_RemainRecoverableUnreadableSentinel()
    {
        string comment = new string('c', 1800) + " } { // braces are comment text ";
        string rawBackground = "{\"name\":\"Large Malformed\",\"fileName\":\"large.png\",\"spriteType\":\"Animated\","
            + "\"animationImportInfo\":{/*" + comment + "*/ \"Width\": }}";

        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;

        Assert.Equal("Large Malformed", background.name);
        Assert.Equal("large.png", background.fileName);
        Assert.NotNull(background.animationImportInfo);
        Assert.False(background.animationImportInfo.ImportSettings.IsStructured);
        Assert.NotNull(background.animationImportInfo.ImportSettings.UnreadableReason);
        Assert.IsAssignableFrom<JsonException>(background.animationImportInfo.ImportSettings.ParseException);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    background.name,
                    background.fileName,
                    RasterBytes,
                    background.animationImportInfo.ImportSettings,
                    64,
                    32)));
        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("could not be read", error.Message);
        Assert.Contains("Large Malformed", error.Message);
        Assert.Contains("large.png", error.Message);
    }

    [Fact]
    public void Json_NumericStrings_FullBaseBackgroundInfoRestoreLegacyNumberCoercionAndKeepRawText()
    {
        string rawBackground = "{\"name\":\"Numeric Strings\",\"fileName\":\"sheet.png\",\"spriteType\":\"Animated\","
            + "\"animationImportInfo\":{\"Width\":\"1920\",\"Height\":\"1080\",\"SecondsPerFrame\":\"0.25\"}}";

        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;
        AnimationImportInfo info = background.animationImportInfo;

        Assert.NotNull(info);
        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(0.25f, info.SecondsPerFrame);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.WidthValue.Kind);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.HeightValue.Kind);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.SecondsPerFrameValue.Kind);
        Assert.Equal("\"1920\"", info.ImportSettings.WidthValue.RawText);
        Assert.Equal("\"1080\"", info.ImportSettings.HeightValue.RawText);
        Assert.Equal("\"0.25\"", info.ImportSettings.SecondsPerFrameValue.RawText);
        AnimationImportPlan plan = AnimationImportPolicy.Evaluate(
            new AnimationImportRequest(
                background.name,
                background.fileName,
                RasterBytes,
                info.ImportSettings,
                1920,
                1080));
        Assert.Equal(1, plan.FrameCount);
        Assert.Equal(1920, plan.FrameWidth);
        Assert.Equal(1080, plan.FrameHeight);
        Assert.Equal(0.25f, plan.SecondsPerFrame);
    }

    [Fact]
    public void Json_NumericStrings_AcceptInvariantSignDecimalExponentAndWhitespace()
    {
        AnimationImportInfo info = Deserialize(
            "{\"Width\":\" +8.0 \",\"Height\":\"4e0\",\"SecondsPerFrame\":\"2.5E-1\"}");

        Assert.Equal(8, info.Width);
        Assert.Equal(4, info.Height);
        Assert.Equal(0.25f, info.SecondsPerFrame);
        Assert.Equal("\" +8.0 \"", info.ImportSettings.WidthValue.RawText);
        Assert.Equal("\"4e0\"", info.ImportSettings.HeightValue.RawText);
        Assert.Equal("\"2.5E-1\"", info.ImportSettings.SecondsPerFrameValue.RawText);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.WidthValue.Kind);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.HeightValue.Kind);
        Assert.Equal(AnimationImportValueKind.Number, info.ImportSettings.SecondsPerFrameValue.Kind);
    }

    [Theory]
    [InlineData("{\"Width\":\"fast\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"fast\"", "is a JSON string")]
    [InlineData("{\"Width\":\"\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"\"", "is a JSON string")]
    [InlineData("{\"Width\":\"12px\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"12px\"", "is a JSON string")]
    [InlineData("{\"Width\":\"1,920\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"1,920\"", "is a JSON string")]
    [InlineData("{\"Width\":\"NaN\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"NaN\"", "is a JSON string")]
    [InlineData("{\"Width\":\"Infinity\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"Infinity\"", "is a JSON string")]
    [InlineData("{\"Width\":\"-Infinity\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"-Infinity\"", "is a JSON string")]
    [InlineData("{\"Width\":\"1e400\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "string", "\"1e400\"", "is a JSON string")]
    [InlineData("{\"Width\":\"2.6\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "number", "\"2.6\"", "non-integral")]
    [InlineData("{\"Width\":2,\"Height\":\"2.25\",\"SecondsPerFrame\":0.25}", "animationImportInfo.Height", "number", "\"2.25\"", "non-integral")]
    [InlineData("{\"Width\":\"0\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "number", "\"0\"", "is zero")]
    [InlineData("{\"Width\":\"-8\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "number", "\"-8\"", "is negative")]
    [InlineData("{\"Width\":2,\"Height\":\"0.0\",\"SecondsPerFrame\":0.25}", "animationImportInfo.Height", "number", "\"0.0\"", "is zero")]
    [InlineData("{\"Width\":2,\"Height\":\"-4\",\"SecondsPerFrame\":0.25}", "animationImportInfo.Height", "number", "\"-4\"", "is negative")]
    [InlineData("{\"Width\":\"2147483648\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "number", "\"2147483648\"", "out of range for a 32-bit integer")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"0\"}", "animationImportInfo.SecondsPerFrame", "number", "\"0\"", "is zero")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"-0.25\"}", "animationImportInfo.SecondsPerFrame", "number", "\"-0.25\"", "is negative")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"NaN\"}", "animationImportInfo.SecondsPerFrame", "string", "\"NaN\"", "is a JSON string")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"Infinity\"}", "animationImportInfo.SecondsPerFrame", "string", "\"Infinity\"", "is a JSON string")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"1e400\"}", "animationImportInfo.SecondsPerFrame", "string", "\"1e400\"", "is a JSON string")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"1e40\"}", "animationImportInfo.SecondsPerFrame", "number", "\"1e40\"", "not representable as a positive finite 32-bit float")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"1e-50\"}", "animationImportInfo.SecondsPerFrame", "number", "\"1e-50\"", "not representable as a positive finite 32-bit float")]
    public void Json_RejectedNumericStrings_KeepRawTextAndConcreteNamedDiagnostics(
        string rawSettings,
        string expectedSetting,
        string expectedKind,
        string expectedValue,
        string expectedCause)
    {
        AnimationImportInfo info = Deserialize(rawSettings);
        AnimationImportValue rawValue = ReadRawValue(info, expectedSetting);

        Assert.Equal(expectedKind, rawValue.Kind == AnimationImportValueKind.Number ? "number" : "string");
        Assert.Equal(expectedValue, rawValue.RawText);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest("String Settings", "sheet.png", RasterBytes, info.ImportSettings, 64, 32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Contains("String Settings", error.Message);
        Assert.Contains("sheet.png", error.Message);
        Assert.Contains(expectedCause, error.Message);
        Assert.Contains($"value was {expectedValue}", error.Message);
        Assert.DoesNotContain("value was NaN", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":\"fast\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "is a JSON string", "\"fast\"")]
    [InlineData("{\"Width\":\"2.6\",\"Height\":2,\"SecondsPerFrame\":0.25}", "animationImportInfo.Width", "non-integral", "\"2.6\"")]
    [InlineData("{\"Width\":2,\"Height\":\"-4\",\"SecondsPerFrame\":0.25}", "animationImportInfo.Height", "is negative", "\"-4\"")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"Infinity\"}", "animationImportInfo.SecondsPerFrame", "is a JSON string", "\"Infinity\"")]
    public void Json_BadNumericStrings_FullBaseBackgroundInfoRetainNamedPolicyDiagnostics(
        string rawSettings,
        string expectedSetting,
        string expectedCause,
        string expectedValue)
    {
        string rawBackground = "{\"name\":\"Full Bad Numeric\",\"fileName\":\"bad-number.png\",\"spriteType\":\"Animated\","
            + "\"animationImportInfo\":" + rawSettings + "}";
        BaseBackgroundInfo background = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground)!;

        AnimationImportException error = Assert.Throws<AnimationImportException>(() =>
            AnimationImportPolicy.Evaluate(
                new AnimationImportRequest(
                    background.name,
                    background.fileName,
                    RasterBytes,
                    background.animationImportInfo.ImportSettings,
                    64,
                    32)));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("Full Bad Numeric", error.BackgroundName);
        Assert.Equal("bad-number.png", error.FileName);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Contains(expectedCause, error.Message);
        Assert.Contains($"value was {expectedValue}", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":true,\"Height\":2,\"SecondsPerFrame\":0.25}", "Width", "animationImportInfo.Width", "boolean", "true")]
    [InlineData("{\"Width\":\"fast\",\"Height\":2,\"SecondsPerFrame\":0.25}", "Width", "animationImportInfo.Width", "string", "\"fast\"")]
    [InlineData("{\"Width\":2,\"Height\":\"2.6\",\"SecondsPerFrame\":0.25}", "Height", "animationImportInfo.Height", "non-integral", "\"2.6\"")]
    [InlineData("{\"Width\":2,\"Height\":2,\"SecondsPerFrame\":\"Infinity\"}", "SecondsPerFrame", "animationImportInfo.SecondsPerFrame", "string", "\"Infinity\"")]
    public void Json_InvalidStringOrBooleanSetting_LegacyGetterThrowsNamedDiagnosticInsteadOfZero(
        string rawSettings,
        string memberName,
        string expectedSetting,
        string expectedCause,
        string expectedValue)
    {
        AnimationImportInfo info = Deserialize(rawSettings);

        AnimationImportException error = Assert.Throws<AnimationImportException>(() => ReadMember(info, memberName));

        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal(expectedSetting, error.SettingName);
        Assert.Contains(expectedCause, error.Message.ToLowerInvariant());
        Assert.Contains($"value was {expectedValue}", error.Message);
    }

    private static AnimationImportInfo Deserialize(string rawJson)
    {
        return JsonConvert.DeserializeObject<AnimationImportInfo>(rawJson)!;
    }

    private static AnimationImportValue ReadRawValue(AnimationImportInfo info, string settingName)
    {
        switch (settingName)
        {
            case "animationImportInfo.Width":
                return info.ImportSettings.WidthValue;
            case "animationImportInfo.Height":
                return info.ImportSettings.HeightValue;
            case "animationImportInfo.SecondsPerFrame":
                return info.ImportSettings.SecondsPerFrameValue;
            default:
                throw new ArgumentOutOfRangeException(nameof(settingName));
        }
    }

    private static object ReadMember(AnimationImportInfo info, string memberName)
    {
        switch (memberName)
        {
            case "Width":
                return info.Width;
            case "Height":
                return info.Height;
            case "SecondsPerFrame":
                return info.SecondsPerFrame;
            default:
                throw new ArgumentOutOfRangeException(nameof(memberName));
        }
    }
}
