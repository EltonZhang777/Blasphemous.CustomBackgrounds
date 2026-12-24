using System;
using System.IO;
using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Music.Core;
using Newtonsoft.Json;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public class MusicDeclarationTests
{
    private static BaseBackgroundInfo Parse(string? musicJson)
    {
        string json = "{\"name\":\"tracks/one\",\"textColor\":\"#112233\",\"fileName\":\"picture.png\",\"spriteType\":\"Static\",\"acquisitionType\":\"OnInitialize\",\"blocksVanillaCounterpart\":false,\"disablesVanillaCounterpart\":false,\"localization\":{\"en\":\"One\"}";
        if (musicJson != null)
        {
            json += ",\"music\":" + musicJson;
        }

        return JsonConvert.DeserializeObject<BaseBackgroundInfo>(json + "}")!;
    }

    private static MusicDeclarationParseResult Music(string? musicJson)
    {
        BaseBackgroundInfo info = Parse(musicJson);
        Assert.NotNull(info);
        return info.music == null ? MusicDeclarationParseResult.Silent() : info.music.Parsed;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"fileName\":null,\"playback\":\"invalid\",\"extra\":true}")]
    [InlineData("{\"fileName\":\"   \\t\\r\\n \"}")]
    [InlineData("{\"playback\":\"Once\",\"suppressVanillaMusic\":\"not-a-boolean\"}")]
    public void OmittedNullBlank_IsIntentionalSilence_WithoutErrors(string? musicJson)
    {
        BaseBackgroundInfo info = Parse(musicJson);
        Assert.True(info.music == null || info.music.Parsed.State == MusicDeclarationState.Silent);
        Assert.Null(info.music?.Parsed.Error);
        Assert.Equal("tracks/one", info.name);
        Assert.Equal("picture.png", info.fileName);
    }

    [Theory]
    [InlineData("\"text\"")]
    [InlineData("123")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{\"fileName\":42,\"playback\":\"Loop\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"loop\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"ONCE\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\" RepeatOne \"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":1}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"Loop\",\"unknown\":1}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"Loop\",\"suppressVanillaMusic\":null}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"Loop\",\"suppressVanillaMusic\":0}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"Loop\",\"suppressVanillaMusic\":\"false\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"fileName\":\"./b.mp3\",\"playback\":\"Loop\"}")]
    [InlineData("{\"fileName\":\"./a.mp3\",\"playback\":\"Loop\",\"playback\":\"Once\"}")]
    public void MalformedDeclaration_IsSoftInvalid_AndVisualFieldsSurvive(string musicJson)
    {
        BaseBackgroundInfo info = Parse(musicJson);
        Assert.NotNull(info);
        MusicDeclarationParseResult parsed = Assert.IsType<MusicDeclarationParseResult>(info.music.Parsed);
        Assert.Equal(MusicDeclarationState.Invalid, parsed.State);
        Assert.False(string.IsNullOrEmpty(parsed.Error));
        Assert.Equal("tracks/one", info.name);
        Assert.Equal("#112233", info.textColor);
        Assert.Equal("picture.png", info.fileName);
        Assert.Equal(BaseBackgroundInfo.SpriteType.Static, info.spriteType);
        Assert.Equal(BaseBackgroundInfo.AcquisitionType.OnInitialize, info.acquisitionType);
        Assert.False(info.blocksVanillaCounterpart);
        Assert.Equal("One", info.localization["en"]);
    }

    [Theory]
    [InlineData("Loop", false, "Loop")]
    [InlineData("Once", false, "Once")]
    [InlineData("Loop", true, "Loop")]
    [InlineData("Once", true, "Once")]
    public void ValidDeclaration_RequiresExactPlayback_AndDefaultsSuppressToFalse(string playback, bool suppress, string expected)
    {
        string music = "{\"fileName\":\"audio/Custom Track.MP3\",\"playback\":\"" + playback + "\"";
        if (suppress)
        {
            music += ",\"suppressVanillaMusic\":true";
        }

        MusicDeclarationParseResult result = Music(music + "}");
        Assert.Equal(MusicDeclarationState.Valid, result.State);
        Assert.Equal(expected == "Loop" ? MusicPlayback.Loop : MusicPlayback.Once, result.Playback);
        Assert.Equal(suppress, result.SuppressVanillaMusic);
        Assert.Equal("audio/Custom Track.MP3", result.FileName);
    }

    [Fact]
    public void MissingSuppress_DefaultsFalse_ExplicitFalsePreserved()
    {
        Assert.False(Music("{\"fileName\":\"a.wav\",\"playback\":\"Once\"}").SuppressVanillaMusic);
        Assert.False(Music("{\"fileName\":\"a.wav\",\"playback\":\"Once\",\"suppressVanillaMusic\":false}").SuppressVanillaMusic);
    }

    [Fact]
    public void Resolver_NormalizesSeparatorsAndDotSegments_WithoutFileSystemAccess()
    {
        string temp = Path.GetTempPath();
        string root = Path.Combine(temp, "music-resolver-no-such-dir-" + Guid.NewGuid().ToString("N"));
        MusicDeclarationParseResult parsed = Music("{\"fileName\":\"Sub\\\\inner///..\\\\TrackName//.\\\\Final.WAV\",\"playback\":\"Once\"}");
        Assert.Equal(MusicDeclarationState.Valid, parsed.State);
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve("modid/song", "modid", root, parsed);
        Assert.Equal(MusicDeclarationState.Valid, registration.State);
        Assert.Equal("Sub/TrackName/Final.WAV", registration.NormalizedRelativePath);
        Assert.Equal(MusicFileFormat.Wav, registration.Format);
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "Sub", "TrackName", "Final.WAV")), registration.FullPath);
        Assert.False(Directory.Exists(root));
    }

    [Theory]
    [InlineData("../escape.mp3")]
    [InlineData("folder/../../escape.mp3")]
    [InlineData("/rooted.mp3")]
    [InlineData("\\\\server\\share\\song.mp3")]
    [InlineData("C:\\absolute\\song.mp3")]
    [InlineData("C:song.mp3")]
    [InlineData("a:b.mp3")]
    [InlineData("song.mp3/")]
    [InlineData("folder\\")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("song.mp4")]
    [InlineData("song")]
    [InlineData("song.mp3 ")]
    [InlineData("song.mp3.")]
    [InlineData("bad?.mp3")]
    [InlineData("bad\u0001.mp3")]
    public void Resolver_RejectsUnsafeRootedEscapingOrUnsupportedPaths(string fileName)
    {
        string root = Path.Combine(Path.GetTempPath(), "music-resolver-root");
        MusicDeclarationRegistration registration = MusicDeclarationResolver.Resolve("mod/song", "mod", root, MusicDeclarationParseResult.Declared(fileName, MusicPlayback.Loop, false));
        Assert.Equal(MusicDeclarationState.Invalid, registration.State);
        Assert.False(string.IsNullOrEmpty(registration.Error));
        Assert.Null(registration.FullPath);
    }

    [Fact]
    public void Resolver_RequiresAbsoluteRegisteringModDirectory_AndHandlesBadInput()
    {
        MusicDeclarationRegistration relative = MusicDeclarationResolver.Resolve("m/a", "m", "relative/data", MusicDeclarationParseResult.Declared("a.mp3", MusicPlayback.Once, false));
        Assert.Equal(MusicDeclarationState.Invalid, relative.State);
        Assert.Null(MusicDeclarationResolver.Resolve("m/a", "m", Path.GetTempPath(), MusicDeclarationParseResult.Declared("a\0.mp3", MusicPlayback.Once, false)).FullPath);
        MusicDeclarationRegistration silent = MusicDeclarationResolver.Resolve("m/a", "m", Path.GetTempPath(), null);
        Assert.Equal(MusicDeclarationState.Silent, silent.State);
        MusicDeclarationRegistration invalid = MusicDeclarationResolver.Resolve("m/a", "m", Path.GetTempPath(), MusicDeclarationParseResult.Invalid("bad playback"));
        Assert.Equal(MusicDeclarationState.Invalid, invalid.State);
        Assert.Equal("bad playback", invalid.Error);
    }

    [Fact]
    public void ValidMusicWithLineAndBlockComments_StillParsesAndPreservesFollowingVisualFields()
    {
        string json = "{"
            + "\"name\":\"commented/valid\","
            + "\"music\":{"
            + "// a line comment before the first property\n"
            + "\"fileName\":\"audio/not-a-comment//keep.mp3\","
            + "/* between properties */\n"
            + "\"playback\":/* before value */\"Loop\","
            + "\"suppressVanillaMusic\":true // trailing line comment\n"
            + "/* before closing brace */"
            + "},"
            + "\"textColor\":\"#445566\","
            + "\"fileName\":\"after-music.png\","
            + "\"spriteType\":\"Static\","
            + "\"acquisitionType\":\"OnInitialize\","
            + "\"blocksVanillaCounterpart\":false,"
            + "\"disablesVanillaCounterpart\":false,"
            + "\"localization\":{\"en\":\"Commented\"}"
            + "}";

        BaseBackgroundInfo info = JsonConvert.DeserializeObject<BaseBackgroundInfo>(json)!;

        MusicDeclarationParseResult parsed = Assert.IsType<MusicDeclarationParseResult>(info.music.Parsed);
        Assert.Equal(MusicDeclarationState.Valid, parsed.State);
        Assert.Equal("audio/not-a-comment//keep.mp3", parsed.FileName);
        Assert.Equal(MusicPlayback.Loop, parsed.Playback);
        Assert.True(parsed.SuppressVanillaMusic);
        Assert.Equal("commented/valid", info.name);
        Assert.Equal("#445566", info.textColor);
        Assert.Equal("after-music.png", info.fileName);
        Assert.Equal(BaseBackgroundInfo.SpriteType.Static, info.spriteType);
        Assert.Equal(BaseBackgroundInfo.AcquisitionType.OnInitialize, info.acquisitionType);
        Assert.False(info.blocksVanillaCounterpart);
        Assert.Equal("Commented", info.localization["en"]);
    }

    [Fact]
    public void InvalidMusicWithComments_IsConsumedThroughMatchingEndObject_AndFollowingVisualFieldsSurvive()
    {
        string json = "{"
            + "\"music\":{"
            + "// invalid playback but the whole object must still be consumed\n"
            + "\"fileName\":\"audio/song.mp3\","
            + "/* block comment before the bad value */"
            + "\"playback\":\"loop\" // not the exact token\n"
            + "/* comment before end */"
            + "},"
            + "// the outer visual object must continue here\n"
            + "\"name\":\"commented/invalid\","
            + "\"textColor\":\"#778899\","
            + "\"fileName\":\"after-invalid-music.png\","
            + "\"spriteType\":\"Static\","
            + "\"acquisitionType\":\"OnInitialize\","
            + "\"blocksVanillaCounterpart\":false,"
            + "\"disablesVanillaCounterpart\":false,"
            + "\"localization\":{\"en\":\"Still visible\"}"
            + "}";

        BaseBackgroundInfo info = JsonConvert.DeserializeObject<BaseBackgroundInfo>(json)!;

        MusicDeclarationParseResult parsed = Assert.IsType<MusicDeclarationParseResult>(info.music.Parsed);
        Assert.Equal(MusicDeclarationState.Invalid, parsed.State);
        Assert.Contains("playback", parsed.Error);
        Assert.Equal("commented/invalid", info.name);
        Assert.Equal("#778899", info.textColor);
        Assert.Equal("after-invalid-music.png", info.fileName);
        Assert.Equal(BaseBackgroundInfo.SpriteType.Static, info.spriteType);
        Assert.Equal(BaseBackgroundInfo.AcquisitionType.OnInitialize, info.acquisitionType);
        Assert.False(info.blocksVanillaCounterpart);
        Assert.Equal("Still visible", info.localization["en"]);
    }
}
