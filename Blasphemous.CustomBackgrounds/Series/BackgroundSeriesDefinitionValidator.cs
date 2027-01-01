using System;

namespace Blasphemous.CustomBackgrounds.Series;

/// <summary>
/// Shared structural validation for code-registered and runtime-supplied series definitions.
/// Candidate eligibility is resolved later against the live catalog and position.
/// </summary>
internal static class BackgroundSeriesDefinitionValidator
{
    internal static string Validate(
        BackgroundSeriesDefinition definition,
        BackgroundSeriesOwnership expectedOwnership)
    {
        if (definition == null)
        {
            return "the definition is null";
        }

        if (BackgroundSeriesConfigurationParser.IsBlank(definition.Id)
            || definition.Id.Trim().Length != definition.Id.Length)
        {
            return "a non-empty stable id without surrounding whitespace is required";
        }

        if (BackgroundSeriesConfigurationParser.IsBlank(definition.Name))
        {
            return $"series '{definition.Id}' requires a display name";
        }

        if (definition.Ownership != expectedOwnership)
        {
            return $"series '{definition.Id}' has an unexpected ownership kind";
        }

        if (!Enum.IsDefined(typeof(SeriesCandidateSource), definition.CandidateSource))
        {
            return $"series '{definition.Id}' has an unknown candidate source";
        }

        if (!Enum.IsDefined(typeof(SeriesSelectionRule), definition.SelectionRule)
            || definition.SelectionRule != SeriesSelectionRule.Random)
        {
            return $"series '{definition.Id}' uses a selection rule that is not supported in this release (only Random is supported)";
        }

        if (!Enum.IsDefined(typeof(SeriesPresentationRule), definition.PresentationRule)
            || definition.PresentationRule != SeriesPresentationRule.OncePerDisplay)
        {
            return $"series '{definition.Id}' uses a presentation rule that is not supported in this release (only OncePerDisplay is supported)";
        }

        if (definition.RotationIntervalSeconds.HasValue)
        {
            return $"series '{definition.Id}' supplies a rotation interval but uses OncePerDisplay";
        }

        return null;
    }
}
