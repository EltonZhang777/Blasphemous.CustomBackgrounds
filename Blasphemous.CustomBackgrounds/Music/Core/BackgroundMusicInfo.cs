using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// Optional background field. Parsing never opens a file and never throws into visual deserialization.
/// <summary>
/// Tolerant, metadata-only music declaration attached to a background; omitted or blank means silence.
/// </summary>
[JsonConverter(typeof(BackgroundMusicInfoConverter))]
public sealed class BackgroundMusicInfo
{
    internal BackgroundMusicInfo(MusicDeclarationParseResult parsed)
    {
        Parsed = parsed ?? MusicDeclarationParseResult.Silent();
    }

    internal MusicDeclarationParseResult Parsed { get; private set; }
}

internal sealed class BackgroundMusicInfoConverter : JsonConverter
{
    public override bool CanWrite
    {
        get { return false; }
    }

    public override bool CanConvert(Type objectType)
    {
        return objectType == typeof(BackgroundMusicInfo);
    }

    public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
        {
            return new BackgroundMusicInfo(MusicDeclarationParseResult.Silent());
        }

        if (reader.TokenType != JsonToken.StartObject)
        {
            JToken unexpected = JToken.ReadFrom(reader);
            return new BackgroundMusicInfo(MusicDeclarationParseResult.Invalid("music must be a JSON object or null; found " + unexpected.Type + "."));
        }

        // Consume every object property even after detecting a bad one. Leaving the reader before the
        // matching EndObject would let the outer visual DTO deserialization fail instead of degrading.
        List<KeyValuePair<string, JToken>> properties = new List<KeyValuePair<string, JToken>>();
        while (ReadNextSignificantToken(reader))
        {
            if (reader.TokenType == JsonToken.EndObject)
            {
                break;
            }

            if (reader.TokenType != JsonToken.PropertyName)
            {
                return new BackgroundMusicInfo(MusicDeclarationParseResult.Invalid("music must be a JSON object with named properties."));
            }

            string name = reader.Value as string ?? reader.Value.ToString();
            if (!ReadNextSignificantToken(reader))
            {
                return new BackgroundMusicInfo(MusicDeclarationParseResult.Invalid("music declaration ended before the value of '" + name + "'."));
            }

            if (reader.TokenType == JsonToken.EndObject)
            {
                return new BackgroundMusicInfo(MusicDeclarationParseResult.Invalid("music declaration ended before the value of '" + name + "'."));
            }

            properties.Add(new KeyValuePair<string, JToken>(name, JToken.ReadFrom(reader)));
        }

        return new BackgroundMusicInfo(Parse(properties));
    }

    // Comments are valid between object tokens. Skipping only Comment tokens preserves their
    // lexical meaning inside JSON strings and still leaves the reader on the matching EndObject.
    private static bool ReadNextSignificantToken(JsonReader reader)
    {
        while (reader.Read())
        {
            if (reader.TokenType != JsonToken.Comment)
            {
                return true;
            }
        }

        return false;
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        throw new NotSupportedException("Background music declarations are read-only metadata.");
    }

    private static MusicDeclarationParseResult Parse(List<KeyValuePair<string, JToken>> properties)
    {
        JToken fileNameToken = null;
        JToken playbackToken = null;
        JToken suppressToken = null;
        bool hasFileName = false;
        bool hasPlayback = false;
        bool hasSuppress = false;
        bool duplicateFileName = false;
        bool duplicatePlayback = false;
        bool duplicateSuppress = false;
        string unknownField = null;

        foreach (KeyValuePair<string, JToken> property in properties)
        {
            switch (property.Key)
            {
                case "fileName":
                    if (hasFileName)
                    {
                        duplicateFileName = true;
                    }
                    else
                    {
                        fileNameToken = property.Value;
                        hasFileName = true;
                    }

                    break;
                case "playback":
                    if (hasPlayback)
                    {
                        duplicatePlayback = true;
                    }
                    else
                    {
                        playbackToken = property.Value;
                        hasPlayback = true;
                    }

                    break;
                case "suppressVanillaMusic":
                    if (hasSuppress)
                    {
                        duplicateSuppress = true;
                    }
                    else
                    {
                        suppressToken = property.Value;
                        hasSuppress = true;
                    }

                    break;
                default:
                    if (unknownField == null)
                    {
                        unknownField = property.Key;
                    }

                    break;
            }
        }

        if (!hasFileName || fileNameToken.Type == JTokenType.Null)
        {
            return MusicDeclarationParseResult.Silent();
        }

        if (fileNameToken.Type != JTokenType.String)
        {
            return MusicDeclarationParseResult.Invalid("music.fileName must be a JSON string.");
        }

        string fileName = (string)fileNameToken;
        if (string.IsNullOrEmpty(fileName) || fileName.Trim().Length == 0)
        {
            return MusicDeclarationParseResult.Silent();
        }

        if (duplicateFileName)
        {
            return MusicDeclarationParseResult.Invalid("music.fileName is specified more than once.");
        }

        if (duplicatePlayback)
        {
            return MusicDeclarationParseResult.Invalid("music.playback is specified more than once.");
        }

        if (duplicateSuppress)
        {
            return MusicDeclarationParseResult.Invalid("music.suppressVanillaMusic is specified more than once.");
        }

        if (unknownField != null)
        {
            return MusicDeclarationParseResult.Invalid("music contains unsupported field '" + unknownField + "'.");
        }

        if (!hasPlayback)
        {
            return MusicDeclarationParseResult.Invalid("music.playback is required when music.fileName is declared; expected exact 'Loop' or 'Once'.");
        }

        if (playbackToken.Type != JTokenType.String)
        {
            return MusicDeclarationParseResult.Invalid("music.playback must be the exact string 'Loop' or 'Once'.");
        }

        string playbackText = (string)playbackToken;
        MusicPlayback playback;
        if (string.Equals(playbackText, "Loop", StringComparison.Ordinal))
        {
            playback = MusicPlayback.Loop;
        }
        else if (string.Equals(playbackText, "Once", StringComparison.Ordinal))
        {
            playback = MusicPlayback.Once;
        }
        else
        {
            return MusicDeclarationParseResult.Invalid("music.playback value '" + playbackText + "' is not supported; expected exact 'Loop' or 'Once'.");
        }

        bool suppressVanillaMusic = false;
        if (hasSuppress)
        {
            if (suppressToken.Type != JTokenType.Boolean)
            {
                return MusicDeclarationParseResult.Invalid("music.suppressVanillaMusic must be a JSON Boolean.");
            }

            suppressVanillaMusic = (bool)suppressToken;
        }

        return MusicDeclarationParseResult.Declared(fileName, playback, suppressVanillaMusic);
    }
}
