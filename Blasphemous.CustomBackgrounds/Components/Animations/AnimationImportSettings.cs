using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Globalization;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

internal enum AnimationImportValueKind
{
    Missing,
    Null,
    Number,
    String,
    Boolean,
    Object,
    Array,
    Other,
    InvalidNumber
}

internal sealed class AnimationImportValue
{
    internal AnimationImportValueKind Kind { get; }

    internal string JsonTypeName { get; }

    internal string RawText { get; }

    internal double? Number { get; }

    internal string Error { get; }

    private AnimationImportValue(
        AnimationImportValueKind kind,
        string jsonTypeName,
        string rawText,
        double? number,
        string error)
    {
        Kind = kind;
        JsonTypeName = jsonTypeName;
        RawText = rawText;
        Number = number;
        Error = error;
    }

    internal static AnimationImportValue Missing()
    {
        return new AnimationImportValue(AnimationImportValueKind.Missing, "missing", null, null, null);
    }

    internal static AnimationImportValue FromNumber(double? value)
    {
        if (!value.HasValue)
            return Missing();

        double number = value.Value;
        return new AnimationImportValue(
            AnimationImportValueKind.Number,
            "number",
            number.ToString("R", CultureInfo.InvariantCulture),
            number,
            null);
    }

    internal static AnimationImportValue FromToken(JToken token)
    {
        if (token == null || token.Type == JTokenType.Undefined)
            return Missing();

        switch (token.Type)
        {
            case JTokenType.Null:
                return new AnimationImportValue(AnimationImportValueKind.Null, "null", "null", null, null);
            case JTokenType.Integer:
            case JTokenType.Float:
                string rawNumber = token.ToString(Formatting.None);
                try
                {
                    double number = Convert.ToDouble(((JValue)token).Value, CultureInfo.InvariantCulture);
                    return new AnimationImportValue(AnimationImportValueKind.Number, "number", rawNumber, number, null);
                }
                catch (OverflowException exception)
                {
                    return InvalidNumber(rawNumber, exception.Message);
                }
                catch (InvalidCastException exception)
                {
                    return InvalidNumber(rawNumber, exception.Message);
                }
                catch (FormatException exception)
                {
                    return InvalidNumber(rawNumber, exception.Message);
                }
            case JTokenType.String:
                string rawString = token.ToString(Formatting.None);
                string text = ((JValue)token).Value as string;
                if (text != null && double.TryParse(
                    text,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double parsedNumber)
                    && !double.IsNaN(parsedNumber)
                    && !double.IsInfinity(parsedNumber))
                {
                    // JSON.NET historically converted numeric strings when binding these
                    // properties to int/float. Accept only an invariant, finite numeric value;
                    // keep its quoted source text and let the policy name zero, negative,
                    // fractional, out-of-range, or float-unrepresentable values specifically.
                    return new AnimationImportValue(
                        AnimationImportValueKind.Number, "number", rawString, parsedNumber, null);
                }
                return new AnimationImportValue(
                    AnimationImportValueKind.String, "string", rawString, null, null);
            case JTokenType.Boolean:
                return new AnimationImportValue(
                    AnimationImportValueKind.Boolean, "boolean", token.ToString(Formatting.None), null, null);
            case JTokenType.Object:
                return new AnimationImportValue(
                    AnimationImportValueKind.Object, "object", token.ToString(Formatting.None), null, null);
            case JTokenType.Array:
                return new AnimationImportValue(
                    AnimationImportValueKind.Array, "array", token.ToString(Formatting.None), null, null);
            default:
                return new AnimationImportValue(
                    AnimationImportValueKind.Other,
                    token.Type.ToString().ToLowerInvariant(),
                    token.ToString(Formatting.None),
                    null,
                    null);
        }
    }

    private static AnimationImportValue InvalidNumber(string rawNumber, string error)
    {
        return new AnimationImportValue(
            AnimationImportValueKind.InvalidNumber,
            "number",
            rawNumber,
            null,
            error);
    }
}

/// <summary>
/// Raw fixed-grid settings before validation. Values retain the original JSON token kind,
/// actual value, and syntax failure so the import policy can report the concrete bad setting.
/// </summary>
internal sealed class AnimationImportSettings
{
    internal AnimationImportValue WidthValue { get; }

    internal AnimationImportValue HeightValue { get; }

    internal AnimationImportValue SecondsPerFrameValue { get; }

    internal AnimationImportValue TopLevelValue { get; }

    internal double? Width => WidthValue.Number;

    internal double? Height => HeightValue.Number;

    internal double? SecondsPerFrame => SecondsPerFrameValue.Number;

    /// <summary>
    /// Whether the settings were read from a JSON object.
    /// </summary>
    internal bool IsStructured { get; }

    /// <summary>
    /// The parser failure for syntactically malformed settings JSON, or null when readable.
    /// </summary>
    internal string UnreadableReason { get; }

    internal JsonException ParseException { get; }

    internal AnimationImportSettings(double? width, double? height, double? secondsPerFrame)
        : this(
            AnimationImportValue.FromNumber(width),
            AnimationImportValue.FromNumber(height),
            AnimationImportValue.FromNumber(secondsPerFrame),
            AnimationImportValue.Missing(),
            true,
            null,
            null)
    { }

    private AnimationImportSettings(
        AnimationImportValue widthValue,
        AnimationImportValue heightValue,
        AnimationImportValue secondsPerFrameValue,
        AnimationImportValue topLevelValue,
        bool isStructured,
        string unreadableReason,
        JsonException parseException)
    {
        WidthValue = widthValue;
        HeightValue = heightValue;
        SecondsPerFrameValue = secondsPerFrameValue;
        TopLevelValue = topLevelValue;
        IsStructured = isStructured;
        UnreadableReason = unreadableReason;
        ParseException = parseException;
    }

    internal static AnimationImportSettings FromObject(JObject value)
    {
        return new AnimationImportSettings(
            AnimationImportValue.FromToken(value.GetValue("Width", StringComparison.OrdinalIgnoreCase)),
            AnimationImportValue.FromToken(value.GetValue("Height", StringComparison.OrdinalIgnoreCase)),
            AnimationImportValue.FromToken(value.GetValue("SecondsPerFrame", StringComparison.OrdinalIgnoreCase)),
            AnimationImportValue.Missing(),
            true,
            null,
            null);
    }

    internal static AnimationImportSettings FromNonObject(JToken value)
    {
        return new AnimationImportSettings(
            AnimationImportValue.Missing(),
            AnimationImportValue.Missing(),
            AnimationImportValue.Missing(),
            AnimationImportValue.FromToken(value),
            false,
            null,
            null);
    }

    internal static AnimationImportSettings FromUnreadable(JsonException exception)
    {
        return new AnimationImportSettings(
            AnimationImportValue.Missing(),
            AnimationImportValue.Missing(),
            AnimationImportValue.Missing(),
            AnimationImportValue.Missing(),
            false,
            exception.Message,
            exception);
    }
}
