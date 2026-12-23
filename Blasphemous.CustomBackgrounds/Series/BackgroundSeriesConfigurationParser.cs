using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Blasphemous.CustomBackgrounds.Series;

internal sealed class BackgroundSeriesConfiguration
{
    internal BackgroundSeriesConfiguration()
    {
        FadeDurationSeconds = BackgroundSeriesConfigurationParser.DefaultFadeDurationSeconds;
        PlayerDefinitions = new List<BackgroundSeriesDefinition>();
        ConfiguredSelections = new Dictionary<DisplayPosition, string>();
        foreach (DisplayPosition position in Enum.GetValues(typeof(DisplayPosition)))
        {
            if (position != DisplayPosition.MainMenu)
            {
                ConfiguredSelections[position] = "";
            }
        }
    }

    internal double FadeDurationSeconds { get; set; }

    internal List<BackgroundSeriesDefinition> PlayerDefinitions { get; }

    internal Dictionary<DisplayPosition, string> ConfiguredSelections { get; }
}

/// <summary>
/// Tolerant tokenized player-config reader. One bad entry never discards its siblings.
/// </summary>
internal static class BackgroundSeriesConfigurationParser
{
    internal const double DefaultFadeDurationSeconds = 0.5;

    internal static BackgroundSeriesConfiguration Parse(string json, IBackgroundSeriesDiagnostics diagnostics)
    {
        BackgroundSeriesConfiguration result = new();
        if (IsBlank(json))
        {
            diagnostics.Warn("Background series configuration is absent; using defaults.");
            diagnostics.Warn("Background series fadeDuration is missing; using the default.");
            return result;
        }

        JObject root;
        try
        {
            JToken parsed = JToken.Parse(json);
            root = parsed as JObject;
        }
        catch (Exception exception)
        {
            diagnostics.Error($"Background series configuration is not valid JSON: {exception.Message}");
            return result;
        }

        if (root == null)
        {
            diagnostics.Error("Background series configuration root must be an object; using defaults.");
            return result;
        }

        ReadFadeDuration(root, diagnostics, result);
        ReadSeries(root, diagnostics, result);
        ReadSelections(root, diagnostics, result);
        return result;
    }

    internal static bool IsBlank(string value)
    {
        return value == null || value.Trim().Length == 0;
    }

    private static void ReadFadeDuration(
        JObject root,
        IBackgroundSeriesDiagnostics diagnostics,
        BackgroundSeriesConfiguration result)
    {
        JToken token = root["fadeDuration"];
        double value;
        if (token == null || token.Type == JTokenType.Null)
        {
            diagnostics.Warn("Background series fadeDuration is missing; using the default.");
            return;
        }

        if (!TryReadFiniteNumber(token, out value) || value <= 0)
        {
            diagnostics.Warn("Background series fadeDuration is invalid; using the default.");
            return;
        }

        result.FadeDurationSeconds = value;
    }

    private static void ReadSeries(
        JObject root,
        IBackgroundSeriesDiagnostics diagnostics,
        BackgroundSeriesConfiguration result)
    {
        JToken token = root["series"];
        if (token == null || token.Type == JTokenType.Null)
        {
            return;
        }

        JArray entries = token as JArray;
        if (entries == null)
        {
            diagnostics.Error("Background series 'series' must be an array; ignoring it.");
            return;
        }

        foreach (JToken entry in entries)
        {
            ReadDefinition(entry, diagnostics, result);
        }
    }

    private static void ReadDefinition(
        JToken token,
        IBackgroundSeriesDiagnostics diagnostics,
        BackgroundSeriesConfiguration result)
    {
        JObject entry = token as JObject;
        if (entry == null)
        {
            diagnostics.Warn("Background series entry is not an object; skipping it.");
            return;
        }

        string id;
        if (!TryReadIdentifier(entry["id"], out id))
        {
            diagnostics.Warn("Background series entry has a missing or invalid id; skipping it.");
            return;
        }

        string name;
        if (!TryReadString(entry["name"], out name))
        {
            diagnostics.Warn($"Background series '{id}' has a missing or invalid name; skipping it.");
            return;
        }

        SeriesCandidateSource candidateSource;
        if (!TryReadEnum(entry["candidates"], out candidateSource))
        {
            diagnostics.Warn($"Background series '{id}' has a missing or invalid candidate source; skipping it.");
            return;
        }

        List<string> explicitCandidates = new();
        JToken explicitToken = entry["explicitCandidates"];
        if (explicitToken != null && explicitToken.Type != JTokenType.Null)
        {
            JArray explicitArray = explicitToken as JArray;
            if (explicitArray == null)
            {
                diagnostics.Warn($"Background series '{id}' has a non-array explicitCandidates; skipping it.");
                return;
            }

            foreach (JToken candidateToken in explicitArray)
            {
                string candidateId;
                if (candidateToken.Type != JTokenType.String
                    || !TryReadString(candidateToken, out candidateId))
                {
                    diagnostics.Warn($"Background series '{id}' contains an invalid explicit candidate; omitting it.");
                    continue;
                }

                explicitCandidates.Add(candidateId);
            }
        }

        SeriesSelectionRule selectionRule;
        if (!TryReadOptionalEnum(entry["selection"], SeriesSelectionRule.Random, out selectionRule))
        {
            diagnostics.Warn($"Background series '{id}' has an invalid selection rule; skipping it.");
            return;
        }

        SeriesPresentationRule presentationRule;
        if (!TryReadOptionalEnum(entry["presentation"], SeriesPresentationRule.OncePerDisplay, out presentationRule))
        {
            diagnostics.Warn($"Background series '{id}' has an invalid presentation rule; skipping it.");
            return;
        }

        double? rotationInterval = null;
        JToken intervalToken = entry["intervalSeconds"];
        bool hasInterval = intervalToken != null && intervalToken.Type != JTokenType.Null;
        double interval = 0;
        bool validInterval = hasInterval && TryReadFiniteNumber(intervalToken, out interval) && interval > 0;
        if (presentationRule == SeriesPresentationRule.TimedRotation)
        {
            if (!validInterval)
            {
                diagnostics.Warn($"Background series '{id}' is timed but has no positive finite intervalSeconds; skipping it.");
                return;
            }

            rotationInterval = interval;
        }
        else if (hasInterval && !validInterval)
        {
            diagnostics.Warn($"Background series '{id}' has a non-positive or non-numeric intervalSeconds; ignoring it for once-per-display.");
        }

        result.PlayerDefinitions.Add(new BackgroundSeriesDefinition(
            id,
            name,
            candidateSource,
            explicitCandidates,
            selectionRule,
            presentationRule,
            rotationInterval,
            BackgroundSeriesOwnership.Player,
            null));
    }

    private static void ReadSelections(
        JObject root,
        IBackgroundSeriesDiagnostics diagnostics,
        BackgroundSeriesConfiguration result)
    {
        JToken token = root["selections"];
        if (token == null || token.Type == JTokenType.Null)
        {
            return;
        }

        JObject selections = token as JObject;
        if (selections == null)
        {
            diagnostics.Error("Background series 'selections' must be an object; treating selections as ordinary.");
            return;
        }

        foreach (JProperty property in selections.Properties())
        {
            DisplayPosition position;
            if (!TryMapPosition(property.Name, out position) || position == DisplayPosition.MainMenu)
            {
                diagnostics.Warn($"Background series selection key '{property.Name}' is not a configurable non-menu position; ignoring it.");
                continue;
            }

            JToken value = property.Value;
            if (value == null || value.Type == JTokenType.Null)
            {
                result.ConfiguredSelections[position] = "";
                continue;
            }

            if (value.Type != JTokenType.String)
            {
                diagnostics.Warn($"Background series selection '{property.Name}' is not a string or null; treating it as ordinary.");
                result.ConfiguredSelections[position] = "";
                continue;
            }

            string raw = ((string)value)?.Trim();
            result.ConfiguredSelections[position] = IsBlank(raw) ? "" : raw;
        }
    }

    private static bool TryReadIdentifier(JToken token, out string value)
    {
        value = null;
        string candidate;
        if (!TryReadString(token, out candidate) || IsBlank(candidate) || candidate.Trim().Length != candidate.Length)
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static bool TryReadString(JToken token, out string value)
    {
        value = null;
        if (token == null || token.Type != JTokenType.String)
        {
            return false;
        }

        string candidate = (string)token;
        if (IsBlank(candidate))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static bool TryReadFiniteNumber(JToken token, out double value)
    {
        value = 0;
        if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float))
        {
            return false;
        }

        try
        {
            JValue jValue = (JValue)token;
            value = Convert.ToDouble(jValue.Value, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return false;
        }

        return !double.IsNaN(value) && !double.IsInfinity(value);
    }

    private static bool TryReadEnum<T>(JToken token, out T value) where T : struct
    {
        value = default(T);
        if (token == null || token.Type != JTokenType.String)
        {
            return false;
        }

        string text = (string)token;
        foreach (string candidate in Enum.GetNames(typeof(T)))
        {
            if (string.Equals(candidate, text, StringComparison.OrdinalIgnoreCase))
            {
                value = (T)Enum.Parse(typeof(T), candidate);
                return true;
            }
        }

        return false;
    }

    private static bool TryReadOptionalEnum<T>(JToken token, T defaultValue, out T value) where T : struct
    {
        if (token == null || token.Type == JTokenType.Null)
        {
            value = defaultValue;
            return true;
        }

        return TryReadEnum(token, out value);
    }

    internal static bool TryMapPosition(string key, out DisplayPosition position)
    {
        position = default(DisplayPosition);
        if (IsBlank(key))
        {
            return false;
        }

        if (string.Equals(key, "loading", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.Loading;
            return true;
        }

        if (string.Equals(key, "death", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.Death;
            return true;
        }

        if (string.Equals(key, "victory", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.Victory;
            return true;
        }

        if (string.Equals(key, "arcadeIntro", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.ArcadeIntro;
            return true;
        }

        if (string.Equals(key, "arcadeLoading", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.ArcadeLoading;
            return true;
        }

        if (string.Equals(key, "arcadeDeath", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.ArcadeDeath;
            return true;
        }

        if (string.Equals(key, "mainMenu", StringComparison.OrdinalIgnoreCase))
        {
            position = DisplayPosition.MainMenu;
            return true;
        }

        return false;
    }
}
