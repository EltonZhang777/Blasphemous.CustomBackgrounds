using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Series;

/// <summary>
/// Code-owner registry for immutable registered series. It accepts entries before its owner
/// seals it after the supported mod registration phase and keeps rejected candidates out of the
/// runtime snapshot.
/// </summary>
internal sealed class BackgroundSeriesRegistry
{
    private readonly object _gate = new();
    private readonly List<BackgroundSeriesDefinition> _definitions = new();
    private readonly IBackgroundSeriesDiagnostics _diagnostics;
    private bool _sealed;

    internal BackgroundSeriesRegistry(IBackgroundSeriesDiagnostics diagnostics)
    {
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
    }

    /// <summary>
    /// Validates and binds a registered definition to the calling mod. Built-in identities are
    /// reserved and the first accepted registration keeps its identity on later collisions.
    /// </summary>
    internal bool TryRegister(BackgroundSeriesDefinition definition, string ownerModId)
    {
        string rejection = BackgroundSeriesDefinitionValidator.Validate(
            definition,
            BackgroundSeriesOwnership.Registered);
        if (rejection == null && BackgroundSeriesConfigurationParser.IsBlank(ownerModId))
        {
            rejection = "the registering mod has no stable id";
        }

        if (rejection == null
            && definition.OwnerModId != null
            && !string.Equals(definition.OwnerModId, ownerModId, StringComparison.Ordinal))
        {
            rejection = $"series '{definition.Id}' names a different registering mod";
        }

        lock (_gate)
        {
            if (rejection == null && _sealed)
            {
                rejection = $"series '{definition.Id}' arrived after the registration phase closed";
            }

            if (rejection == null)
            {
                foreach (BackgroundSeriesDefinition builtIn in BuiltInBackgroundSeries.All)
                {
                    if (string.Equals(builtIn.Id, definition.Id, StringComparison.Ordinal))
                    {
                        rejection = $"series identifier '{definition.Id}' is reserved by a built-in definition";
                        break;
                    }
                }
            }

            if (rejection == null && ContainsId(definition.Id))
            {
                rejection = $"series identifier '{definition.Id}' is already registered; the later definition was rejected";
            }

            if (rejection != null)
            {
                _diagnostics.Warn($"Background series registration rejected: {rejection}.");
                return false;
            }

            _definitions.Add(new BackgroundSeriesDefinition(
                definition.Id,
                definition.Name,
                definition.CandidateSource,
                definition.ExplicitCandidates,
                definition.SelectionRule,
                definition.PresentationRule,
                null,
                BackgroundSeriesOwnership.Registered,
                ownerModId));
            return true;
        }
    }

    /// <summary>Returns a copy of the accepted definitions in registration order.</summary>
    internal BackgroundSeriesDefinition[] Snapshot()
    {
        lock (_gate)
        {
            return _definitions.ToArray();
        }
    }

    /// <summary>
    /// Closes registration and returns the definitions for one runtime lifetime. Later calls
    /// return the same accepted definitions; they cannot add, replace, or remove one.
    /// </summary>
    internal BackgroundSeriesDefinition[] SealAndSnapshot()
    {
        lock (_gate)
        {
            _sealed = true;
            return _definitions.ToArray();
        }
    }

    private bool ContainsId(string id)
    {
        foreach (BackgroundSeriesDefinition existing in _definitions)
        {
            if (string.Equals(existing.Id, id, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
