using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Reflection;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Fixed-grid spritesheet settings supplied by a background author.
/// </summary>
[JsonConverter(typeof(AnimationImportInfoJsonConverter))]
public class AnimationImportInfo
{
    /// <summary>
    /// Requested frame width in pixels.
    /// </summary>
    public int Width => AnimationImportPolicy.ValidateWidthForGetter(ImportSettings);

    /// <summary>
    /// Requested frame height in pixels.
    /// </summary>
    public int Height => AnimationImportPolicy.ValidateHeightForGetter(ImportSettings);

    /// <summary>
    /// Requested uniform interval between fixed-grid frames in seconds.
    /// </summary>
    public float SecondsPerFrame => AnimationImportPolicy.ValidateSecondsPerFrameForGetter(ImportSettings);

    /// <summary>
    /// Unvalidated setting values exactly as supplied by the author. The import policy validates
    /// these values and reports the concrete bad setting.
    /// </summary>
    internal AnimationImportSettings ImportSettings { get; }

    /// <summary>
    /// Creates fixed-grid animation settings using the existing public constructor signature.
    /// Invalid arguments throw a concrete named setting diagnostic.
    /// </summary>
    public AnimationImportInfo(string name, string filePath, int width, int height, float secondsPerFrame)
    {
        ImportSettings = new AnimationImportSettings(width, height, secondsPerFrame);
        AnimationImportPolicy.ValidateSettings(ImportSettings, name, filePath, null, null, out _, out _);
    }

    private AnimationImportInfo(AnimationImportSettings importSettings)
    {
        ImportSettings = importSettings;
    }

    internal static AnimationImportInfo FromRawSettings(AnimationImportSettings importSettings)
    {
        return new AnimationImportInfo(importSettings);
    }
}

/// <summary>
/// Reads fixed-grid settings without letting JSON.NET round fractional widths, silently coerce
/// missing fields, or lose the original bad token or syntax failure before the import policy runs.
/// </summary>
internal sealed class AnimationImportInfoJsonConverter : JsonConverter
{
    public override bool CanWrite => false;

    public override bool CanConvert(Type objectType)
    {
        return objectType == typeof(AnimationImportInfo);
    }

    public override object ReadJson(
        JsonReader reader,
        Type objectType,
        object existingValue,
        JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
            return null;

        if (reader.TokenType != JsonToken.StartObject)
        {
            try
            {
                JToken value = JToken.Load(reader);
                return AnimationImportInfo.FromRawSettings(AnimationImportSettings.FromNonObject(value));
            }
            catch (JsonException exception)
            {
                return AnimationImportInfo.FromRawSettings(AnimationImportSettings.FromUnreadable(exception));
            }
        }

        if (TryReadMalformedObject(
            reader,
            out string rawObject,
            out int closingBrace,
            out JsonException syntaxError,
            out bool mismatchedCloser))
        {
            if (mismatchedCloser)
                throw syntaxError;

            if (TryAdvancePastMalformedObject(reader, closingBrace))
                return AnimationImportInfo.FromRawSettings(AnimationImportSettings.FromUnreadable(syntaxError));
        }

        try
        {
            JObject value = JObject.Load(reader);
            return AnimationImportInfo.FromRawSettings(AnimationImportSettings.FromObject(value));
        }
        catch (JsonException exception)
        {
            return AnimationImportInfo.FromRawSettings(AnimationImportSettings.FromUnreadable(exception));
        }
    }

    public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
    {
        throw new NotSupportedException("AnimationImportInfo is only read from background configuration.");
    }

    /// <summary>
    /// JSON.NET advances past the opening brace before invoking a converter, but a syntax error
    /// inside the converted object otherwise escapes from the parent deserializer after the
    /// converter has returned the unreadable sentinel. Inspect the buffered object first, and
    /// only rewind/resynchronize the reader for a genuinely malformed converted subtree.
    /// </summary>
    private static bool TryReadMalformedObject(
        JsonReader reader,
        out string rawObject,
        out int closingBrace,
        out JsonException syntaxError,
        out bool mismatchedCloser)
    {
        rawObject = null;
        closingBrace = -1;
        syntaxError = null;
        mismatchedCloser = false;

        JsonTextReader textReader = reader as JsonTextReader;
        if (textReader == null || reader.TokenType != JsonToken.StartObject)
            return false;

        if (!TryCaptureRawObject(textReader, out rawObject, out closingBrace, out mismatchedCloser))
            return false;

        try
        {
            JObject.Parse(rawObject);
            if (mismatchedCloser)
            {
                syntaxError = new JsonReaderException(
                    "The converted JSON object is closed by a bracket that does not match its opening brace.");
                return true;
            }
            return false;
        }
        catch (JsonException exception)
        {
            syntaxError = exception;
            return true;
        }
    }

    private static bool TryCaptureRawObject(
        JsonTextReader reader,
        out string rawObject,
        out int closingBrace,
        out bool mismatchedCloser)
    {
        rawObject = null;
        closingBrace = -1;
        mismatchedCloser = false;

        Type readerType = typeof(JsonTextReader);
        BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo charsField = readerType.GetField("_chars", instanceFlags);
        FieldInfo charsUsedField = readerType.GetField("_charsUsed", instanceFlags);
        FieldInfo charPosField = readerType.GetField("_charPos", instanceFlags);
        MethodInfo readData = readerType.GetMethod("ReadData", instanceFlags, null, new[] { typeof(bool) }, null);
        if (charsField == null || charsUsedField == null || charPosField == null || readData == null)
            return false;

        try
        {
            char[] chars = charsField.GetValue(reader) as char[];
            if (chars == null)
                return false;

            int start = (int)charPosField.GetValue(reader);
            int charsUsed = (int)charsUsedField.GetValue(reader);
            if (start <= 0 || start > charsUsed || chars[start - 1] != '{')
                return false;

            int scan = start;
            int depth = 1;
            bool inString = false;
            bool escaped = false;
            char quote = '\0';
            // 0 outside comments, 1 line comment, 2 block comment.
            int commentKind = 0;
            while (true)
            {
                if (scan >= charsUsed)
                {
                    int previousCharsUsed = charsUsed;
                    readData.Invoke(reader, new object[] { true });
                    chars = charsField.GetValue(reader) as char[];
                    charsUsed = (int)charsUsedField.GetValue(reader);
                    if (chars == null || charsUsed <= previousCharsUsed)
                        return false;
                }

                char current = chars[scan];
                if (inString)
                {
                    if (escaped)
                        escaped = false;
                    else if (current == '\\')
                        escaped = true;
                    else if (current == quote)
                        inString = false;
                    scan++;
                    continue;
                }

                if (commentKind == 1)
                {
                    if (current == '\r' || current == '\n')
                        commentKind = 0;
                    scan++;
                    continue;
                }

                if (commentKind == 2)
                {
                    if (current == '*')
                    {
                        scan++;
                        if (scan >= charsUsed)
                        {
                            int previousCharsUsed = charsUsed;
                            readData.Invoke(reader, new object[] { true });
                            chars = charsField.GetValue(reader) as char[];
                            charsUsed = (int)charsUsedField.GetValue(reader);
                            if (chars == null || charsUsed <= previousCharsUsed)
                                return false;
                        }
                        if (chars[scan] == '/')
                        {
                            commentKind = 0;
                            scan++;
                        }
                        continue;
                    }
                    scan++;
                    continue;
                }

                if (current == '"' || current == '\'')
                {
                    inString = true;
                    quote = current;
                    scan++;
                    continue;
                }

                if (current == '/')
                {
                    scan++;
                    if (scan >= charsUsed)
                    {
                        int previousCharsUsed = charsUsed;
                        readData.Invoke(reader, new object[] { true });
                        chars = charsField.GetValue(reader) as char[];
                        charsUsed = (int)charsUsedField.GetValue(reader);
                        if (chars == null || charsUsed <= previousCharsUsed)
                            return false;
                    }
                    if (chars[scan] == '/')
                    {
                        commentKind = 1;
                        scan++;
                    }
                    else if (chars[scan] == '*')
                    {
                        commentKind = 2;
                        scan++;
                    }
                    continue;
                }

                if (current == '{' || current == '[')
                {
                    depth++;
                }
                else if (current == '}' || current == ']')
                {
                    depth--;
                    if (depth == 0)
                    {
                        closingBrace = scan;
                        rawObject = new string(chars, start - 1, scan - start + 2);
                        mismatchedCloser = current != '}';
                        return true;
                    }
                }
                scan++;
            }
        }
        catch (Exception)
        {
            mismatchedCloser = false;
            return false;
        }
    }

    private static bool TryAdvancePastMalformedObject(JsonReader reader, int closingBrace)
    {
        if (closingBrace < 0)
            return false;

        try
        {
            FieldInfo charPosField = typeof(JsonTextReader).GetField(
                "_charPos", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo setToken = typeof(JsonReader).GetMethod(
                "SetToken",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(JsonToken) },
                null);
            if (charPosField == null || setToken == null)
                return false;

            charPosField.SetValue(reader, closingBrace + 1);
            setToken.Invoke(reader, new object[] { JsonToken.EndObject });
            return reader.TokenType == JsonToken.EndObject;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
