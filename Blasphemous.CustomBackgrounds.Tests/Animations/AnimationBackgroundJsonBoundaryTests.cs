using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.ModdingAPI.Files;
using Newtonsoft.Json;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.Animations;

public class AnimationBackgroundJsonBoundaryTests
{
    [Fact]
    public void Json_DirectAnimationImportInfo_TruncatedString_IsOnlyAnUnreadableSentinel()
    {
        const string rawSettings = "{\"Width\":\"unterminated}";
        AnimationImportInfo info = JsonConvert.DeserializeObject<AnimationImportInfo>(rawSettings)!;

        Assert.NotNull(info);
        Assert.False(info.ImportSettings.IsStructured);
        Assert.NotNull(info.ImportSettings.UnreadableReason);
        Assert.IsAssignableFrom<JsonException>(info.ImportSettings.ParseException);
        AnimationImportException error = Assert.Throws<AnimationImportException>(() => info.Width);
        Assert.Equal(AnimationImportFailureKind.InvalidAnimationImportInfo, error.FailureKind);
        Assert.Equal("animationImportInfo", error.SettingName);
        Assert.Contains("could not be read", error.Message);
    }

    [Theory]
    [InlineData("{\"Width\":2]}")]
    [InlineData("{\"Width\":4,\"Height\":2]}")]
    public void Json_DirectAnimationImportInfo_MismatchedCloser_ThrowsJsonExceptionInsteadOfBecomingSettings(string rawSettings)
    {
        JsonException error = Assert.ThrowsAny<JsonException>(
            () => JsonConvert.DeserializeObject<AnimationImportInfo>(rawSettings));

        Assert.Contains("not valid for closing", error.Message);
    }

    [Theory]
    [InlineData("{\"name\":\"Unbalanced Raster\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2]}")]
    [InlineData("{\"name\":\"Unbalanced Height\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":4,\"Height\":2]}")]
    [InlineData("{\"name\":\"Unclosed Raster String\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":\"unterminated}}")]
    [InlineData("{\"name\":\"Unbalanced Gif\",\"fileName\":\"broken.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2]}")]
    [InlineData("{\"name\":\"Unclosed Gif String\",\"fileName\":\"broken.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":\"unterminated}}")]
    [InlineData("{\"name\":\"Broken Root Json\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",]}")]
    public void Json_FullBaseBackgroundInfo_UnbalancedOrTruncated_StillCannotBecomeAUsableDto(string rawBackground)
    {
        Assert.ThrowsAny<JsonException>(() => JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawBackground));
    }

    [Theory]
    [InlineData("{\"name\":\"Unbalanced Raster\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2]}", "Unbalanced Raster")]
    [InlineData("{\"name\":\"Unbalanced Height\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":4,\"Height\":2]}", "Unbalanced Height")]
    [InlineData("{\"name\":\"Unclosed Raster String\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":\"unterminated}}", "Unclosed Raster String")]
    [InlineData("{\"name\":\"Unbalanced Gif\",\"fileName\":\"broken.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2]}", "Unbalanced Gif")]
    [InlineData("{\"name\":\"Unclosed Gif String\",\"fileName\":\"broken.gif\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":\"unterminated}}", "Unclosed Gif String")]
    [InlineData("{\"name\":\"Broken Root Json\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",]}", "Broken Root Json")]
    [InlineData("{\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":2],\"name\":\"Name After Error\"}", null)]
    [InlineData("{\n  // } comment before the documented name {\n  \"name\": \"Commented Boundary\",\n  \"fileName\": \"broken.png\",\n  \"spriteType\": \"Animated\",\n  \"animationImportInfo\": { /* } { */ \"Width\": 2,, }\n}", "Commented Boundary")]
    [InlineData("{\"name\":\"Recoverable Sentinel Is Still Invalid Document\",\"fileName\":\"broken.png\",\"spriteType\":\"Animated\",\"animationImportInfo\":{\"Width\":}}", "Recoverable Sentinel Is Still Invalid Document")]
    [InlineData("null", null)]
    public void RecommendedBaseBackgroundConstructor_UnrecoverableJson_ThrowsStructuredErrorBeforeConstruction(
        string rawBackground,
        string expectedName)
    {
        const string configurationFile = "broken-background.json";
        string directory = Path.Combine(
            Path.GetTempPath(),
            "custom-backgrounds-json-boundary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, configurationFile), rawBackground);
            FileHandler fileHandler = CreateDataFileHandler(directory);

            AnimationImportException error = Assert.Throws<AnimationImportException>(
                () => new BoundaryProbeBackground(fileHandler, configurationFile));

            Assert.Equal(AnimationImportFailureKind.InvalidBackgroundConfiguration, error.FailureKind);
            Assert.Equal(expectedName, error.BackgroundName);
            Assert.Equal(configurationFile, error.FileName);
            Assert.Null(error.SettingName);
            Assert.Contains("configuration error", error.Message);
            Assert.Contains("could not be read as background JSON", error.Message);
            Assert.Contains(configurationFile, error.Message);
            if (!string.IsNullOrEmpty(expectedName))
                Assert.Contains(expectedName, error.Message);
            else
                Assert.DoesNotContain("Name After Error", error.Message);
            JsonException parseError = Assert.IsAssignableFrom<JsonException>(error.InnerException);
            Assert.Contains(parseError.Message, error.Message);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static FileHandler CreateDataFileHandler(string directory)
    {
        FileHandler fileHandler = (FileHandler)FormatterServices.GetUninitializedObject(typeof(FileHandler));
        FieldInfo dataPathField = typeof(FileHandler).GetField(
            "dataPath", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(dataPathField);
        dataPathField.SetValue(fileHandler, directory + Path.DirectorySeparatorChar);
        return fileHandler;
    }

    private sealed class BoundaryProbeBackground : BaseBackground
    {
        public BoundaryProbeBackground(FileHandler fileHandler, string backgroundInfoJsonFileLocation)
            : base(fileHandler, backgroundInfoJsonFileLocation)
        { }

        protected override bool ShouldShowPopup => false;

        protected internal override void SetGameObjectLayer()
        { }
    }
}
