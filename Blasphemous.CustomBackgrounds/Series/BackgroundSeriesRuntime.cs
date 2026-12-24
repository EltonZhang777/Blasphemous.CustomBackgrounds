using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Series;

/// <summary>Detailed outcome of repairing presentation overwritten by native UI.</summary>
internal enum BackgroundSeriesReapplyResult
{
    /// <summary>There is no visible, active managed candidate to re-emit.</summary>
    NotDisplayed,

    /// <summary>The same visible candidate was re-emitted with a newer session version.</summary>
    Replayed,

    /// <summary>The display failed; lifetime and progress were dropped and ordinary was restored.</summary>
    ReplayFailed
}

/// <summary>
/// Owns background-series definitions, candidate eligibility, random selection, per-position
/// progress, presentation handoff and persistence. It has no Unity or game-loop dependency.
/// </summary>
public sealed class BackgroundSeriesRuntime
{
    private sealed class PositionState
    {
        internal string EffectiveId;
        internal string LastConfiguredRaw = "";
        internal bool LifetimeActive;
        internal bool IsVisible;
        internal string PreviousCandidateId;
        internal string DisplayedCandidateId;
        internal bool DisplayedCandidateIsOriginal;
        internal long SessionVersion;
    }

    private sealed class Candidate
    {
        internal Candidate(string id, bool isOriginal)
        {
            Id = id;
            IsOriginal = isOriginal;
        }

        internal string Id { get; }

        internal bool IsOriginal { get; }
    }

    private enum DrawOutcome
    {
        Presented,
        Unavailable,
        RandomFailed,
        DisplayFailed
    }

    private static PositionState CopyState(PositionState source)
    {
        return new PositionState
        {
            EffectiveId = source.EffectiveId,
            LastConfiguredRaw = source.LastConfiguredRaw,
            LifetimeActive = source.LifetimeActive,
            IsVisible = source.IsVisible,
            PreviousCandidateId = source.PreviousCandidateId,
            DisplayedCandidateId = source.DisplayedCandidateId,
            DisplayedCandidateIsOriginal = source.DisplayedCandidateIsOriginal,
            SessionVersion = source.SessionVersion
        };
    }

    private static void RestoreState(PositionState target, PositionState source)
    {
        target.EffectiveId = source.EffectiveId;
        target.LastConfiguredRaw = source.LastConfiguredRaw;
        target.LifetimeActive = source.LifetimeActive;
        target.IsVisible = source.IsVisible;
        target.PreviousCandidateId = source.PreviousCandidateId;
        target.DisplayedCandidateId = source.DisplayedCandidateId;
        target.DisplayedCandidateIsOriginal = source.DisplayedCandidateIsOriginal;
        target.SessionVersion = source.SessionVersion;
    }

    private readonly IBackgroundSeriesClock _clock;
    private readonly IBackgroundSeriesRandom _random;
    private readonly IBackgroundSeriesDisplay _display;
    private readonly IBackgroundSeriesCatalog _catalog;
    private readonly IBackgroundSeriesDiagnostics _diagnostics;
    private readonly IBackgroundSeriesStore _store;
    private readonly Dictionary<string, BackgroundSeriesDefinition> _definitions;
    private readonly List<BackgroundSeriesDefinition> _orderedDefinitions;
    private readonly Dictionary<DisplayPosition, PositionState> _positions;
    private readonly HashSet<string> _emittedResolutionWarnings = new(StringComparer.Ordinal);
    private readonly double _fadeDurationSeconds;

    /// <summary>
    /// Creates a fresh runtime. Progress is never restored; only effective identities are loaded.
    /// The reconciled persistence snapshot is saved through the store during construction.
    /// </summary>
    public BackgroundSeriesRuntime(
        IEnumerable<BackgroundSeriesDefinition> registeredDefinitions,
        string configJson,
        IBackgroundSeriesClock clock,
        IBackgroundSeriesRandom random,
        IBackgroundSeriesDisplay display,
        IBackgroundSeriesCatalog catalog,
        IBackgroundSeriesDiagnostics diagnostics,
        IBackgroundSeriesStore store)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _random = random ?? throw new ArgumentNullException(nameof(random));
        _display = display ?? throw new ArgumentNullException(nameof(display));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _store = store ?? throw new ArgumentNullException(nameof(store));

        _definitions = new Dictionary<string, BackgroundSeriesDefinition>(StringComparer.Ordinal);
        _orderedDefinitions = new List<BackgroundSeriesDefinition>();
        _positions = new Dictionary<DisplayPosition, PositionState>();
        foreach (DisplayPosition position in Enum.GetValues(typeof(DisplayPosition)))
        {
            _positions[position] = new PositionState();
        }

        BackgroundSeriesConfiguration configuration = BackgroundSeriesConfigurationParser.Parse(configJson, diagnostics);
        _fadeDurationSeconds = configuration.FadeDurationSeconds;
        BuildDefinitions(registeredDefinitions, configuration.PlayerDefinitions);
        LoadSelections(configuration.ConfiguredSelections);
        TrySave(CaptureSave());
    }

    /// <summary>The validated global fade duration in seconds. No fade is executed in this ticket.</summary>
    public double FadeDurationSeconds => _fadeDurationSeconds;

    /// <summary>The unscaled clock supplied for the timing seam.</summary>
    public double CurrentTimeSeconds => _clock.NowSeconds;

    /// <summary>Returns the valid, known definition for an identifier, or null.</summary>
    public BackgroundSeriesDefinition GetDefinition(string seriesId)
    {
        if (seriesId == null)
        {
            return null;
        }

        BackgroundSeriesDefinition definition;
        return _definitions.TryGetValue(seriesId, out definition) ? definition : null;
    }

    /// <summary>
    /// Returns only series with a currently non-empty eligible pool, in deterministic order:
    /// built-ins, registered definitions in registration order, then player definitions in config order.
    /// </summary>
    public IList<BackgroundSeriesEntry> GetAvailableSeriesEntries(DisplayPosition position)
    {
        EnsurePosition(position);
        List<BackgroundSeriesEntry> entries = new();
        foreach (BackgroundSeriesDefinition definition in _orderedDefinitions)
        {
            if (ResolvePool(definition, position).Count > 0)
            {
                entries.Add(new BackgroundSeriesEntry(definition));
            }
        }

        return entries;
    }

    /// <summary>Returns the immutable public snapshot for one position.</summary>
    public BackgroundSeriesState GetState(DisplayPosition position)
    {
        EnsurePosition(position);
        PositionState state = _positions[position];
        if (state.EffectiveId == null)
        {
            return new BackgroundSeriesState(position, null, false, false, null);
        }

        bool usable = IsUsable(state.EffectiveId, position);
        return new BackgroundSeriesState(
            position,
            state.EffectiveId,
            usable,
            state.DisplayedCandidateId != null,
            state.DisplayedCandidateId);
    }

    /// <summary>
    /// Explicitly selects a usable series. Success persists the stable identity before presentation.
    /// Reasserting the same effective lifetime is idempotent only while hidden/armed or while its
    /// candidate is still presented. A random failure rolls back to the previous state. A display
    /// failure may have changed visuals, so it clears the armed lifetime, keeps any previously
    /// remembered identity, restores ordinary visuals and requires an explicit retry.
    /// </summary>
    public bool TrySetSeries(DisplayPosition position, string seriesId)
    {
        EnsurePosition(position);
        if (BackgroundSeriesConfigurationParser.IsBlank(seriesId))
        {
            _diagnostics.Warn($"Cannot select an empty background series at {position}.");
            return false;
        }

        BackgroundSeriesDefinition definition = GetDefinition(seriesId);
        if (definition == null)
        {
            _diagnostics.Warn($"Background series '{seriesId}' is not defined; selection at {position} was rejected.");
            return false;
        }

        if (ResolvePool(definition, position).Count == 0)
        {
            _diagnostics.Warn($"Background series '{seriesId}' has no eligible candidates at {position}; selection was rejected.");
            return false;
        }

        PositionState state = _positions[position];
        bool sameActiveLifetime = string.Equals(state.EffectiveId, seriesId, StringComparison.Ordinal)
            && state.LifetimeActive;
        if (sameActiveLifetime && (!state.IsVisible || state.DisplayedCandidateId != null))
        {
            return true;
        }

        PositionState previousState = CopyState(state);
        BackgroundSeriesSaveData previousSnapshot = CaptureSave();
        BackgroundSeriesSaveData snapshot = CaptureSave();
        if (position == DisplayPosition.MainMenu)
        {
            snapshot.MainMenu.Mode = BackgroundSeriesSaveModes.Series;
            snapshot.MainMenu.SeriesId = seriesId;
        }
        else
        {
            snapshot.Positions[PositionKey(position)].EffectiveSeriesId = seriesId;
        }

        if (!TrySave(snapshot))
        {
            return false;
        }

        state.EffectiveId = seriesId;
        state.LifetimeActive = true;
        if (!sameActiveLifetime)
        {
            state.PreviousCandidateId = null;
        }

        if (!state.IsVisible)
        {
            return true;
        }

        DrawOutcome outcome = DrawAndPresent(position, state, definition);
        if (outcome != DrawOutcome.Presented)
        {
            if (outcome == DrawOutcome.DisplayFailed)
            {
                // Apply may have removed the old layer before throwing. Never claim that old
                // presentation survived: retain only the prior remembered identity and restore
                // ordinary visuals unconditionally with a version newer than the failed attempt.
                state.EffectiveId = previousState.EffectiveId;
                state.LifetimeActive = false;
                state.PreviousCandidateId = null;
                state.DisplayedCandidateId = null;
                state.DisplayedCandidateIsOriginal = false;
                RestoreOrdinaryPresentation(position, state, true);
            }
            else
            {
                RestoreState(state, previousState);
            }

            if (!TrySave(previousSnapshot))
            {
                _diagnostics.Error($"Failed to roll back persisted background series selection at {position} after presentation failure.");
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// Ends series selection, clears progress and persists ordinary as the newest effective choice.
    /// Persistence happens before the in-memory transition: a failed write leaves the active series
    /// and its presentation untouched so callers can roll back an ordinary navigation as one unit.
    /// A visible managed visual is restored directly after success; clearing an already ordinary
    /// position still persists ordinary, as required for explicit selector/API handoff, but causes
    /// no visual change.
    /// </summary>
    /// <returns>True when the ordinary snapshot was persisted (and, if selected, cleared).</returns>
    public bool ClearSeries(DisplayPosition position)
    {
        EnsurePosition(position);
        PositionState state = _positions[position];
        bool hadSelection = state.EffectiveId != null
            || state.LifetimeActive
            || state.PreviousCandidateId != null
            || state.DisplayedCandidateId != null;

        BackgroundSeriesSaveData snapshot = CaptureSave();
        if (position == DisplayPosition.MainMenu)
        {
            snapshot.MainMenu.Mode = BackgroundSeriesSaveModes.Ordinary;
            snapshot.MainMenu.SeriesId = "";
        }
        else
        {
            snapshot.Positions[PositionKey(position)].EffectiveSeriesId = "";
        }

        if (!TrySave(snapshot))
        {
            return false;
        }

        if (!hadSelection)
        {
            return true;
        }

        state.EffectiveId = null;
        state.LifetimeActive = false;
        state.PreviousCandidateId = null;
        RestoreManaged(position, state);
        return true;
    }

    /// <summary>An ordinary manual selector choice. It ends series ownership without touching legacy save fields.</summary>
    /// <returns>The persistence result of <see cref="ClearSeries"/>.</returns>
    public bool SelectOrdinaryFromSelector(DisplayPosition position)
    {
        return ClearSeries(position);
    }

    /// <summary>
    /// Marks a position as appearing. The first appearance with an armed, usable selection draws once
    /// and shows directly. Repeating show while already displayed is idempotent.
    /// </summary>
    public bool OnPositionShown(DisplayPosition position)
    {
        EnsurePosition(position);
        PositionState state = _positions[position];
        if (state.IsVisible && state.DisplayedCandidateId != null)
        {
            return true;
        }

        state.IsVisible = true;
        if (state.EffectiveId == null || !state.LifetimeActive)
        {
            return false;
        }

        BackgroundSeriesDefinition definition = GetDefinition(state.EffectiveId);
        if (definition == null)
        {
            CancelLifetime(position, state);
            return false;
        }

        if (ResolvePool(definition, position).Count == 0)
        {
            CancelLifetime(position, state);
            _diagnostics.Warn($"Background series '{state.EffectiveId}' is unavailable at {position}; falling back to ordinary.");
            return false;
        }

        DrawOutcome outcome = DrawAndPresent(position, state, definition);
        if (outcome == DrawOutcome.Presented)
        {
            return true;
        }

        if (outcome == DrawOutcome.DisplayFailed)
        {
            // The attempted direct presentation is untrusted and may have changed visuals even
            // without a previously displayed candidate. Forget progress and armed lifetime, but
            // remember the effective identity; only an explicit reselection may attempt again.
            state.LifetimeActive = false;
            state.PreviousCandidateId = null;
            state.DisplayedCandidateId = null;
            state.DisplayedCandidateIsOriginal = false;
            RestoreOrdinaryPresentation(position, state, true);
            return false;
        }

        if (ResolvePool(definition, position).Count == 0)
        {
            CancelLifetime(position, state);
            _diagnostics.Warn($"Background series '{state.EffectiveId}' became unavailable at {position} while drawing; falling back to ordinary.");
        }

        return false;
    }

    /// <summary>
    /// Marks a position as hidden, leaving or destroyed. Managed presentation is restored to ordinary
    /// immediately. A still-usable effective selection retains its anti-repeat memory for the next show.
    /// </summary>
    public void OnPositionHidden(DisplayPosition position)
    {
        EnsurePosition(position);
        PositionState state = _positions[position];
        if (!state.IsVisible && state.DisplayedCandidateId == null)
        {
            return;
        }

        state.IsVisible = false;
        if (state.EffectiveId != null && state.LifetimeActive)
        {
            BackgroundSeriesDefinition definition = GetDefinition(state.EffectiveId);
            if (definition == null || ResolvePool(definition, position).Count == 0)
            {
                state.LifetimeActive = false;
                state.PreviousCandidateId = null;
            }
        }

        RestoreManaged(position, state);
    }

    /// <summary>
    /// Re-emits the already displayed candidate without drawing again. This is only for repairing
    /// presentation overwritten by native UI (for example its Back handler): it does not consult
    /// random, change progress or anti-repeat memory, or persist anything. If the display port
    /// fails, the presentation is untrusted: progress and the armed lifetime are dropped, the
    /// remembered identity is retained, and ordinary visuals are restored without an automatic retry.
    /// </summary>
    public bool ReapplyCurrentPresentation(DisplayPosition position)
    {
        return ReapplyCurrentPresentationDetailed(position) == BackgroundSeriesReapplyResult.Replayed;
    }

    internal BackgroundSeriesReapplyResult ReapplyCurrentPresentationDetailed(DisplayPosition position)
    {
        EnsurePosition(position);
        PositionState state = _positions[position];
        if (!state.IsVisible
            || !state.LifetimeActive
            || state.DisplayedCandidateId == null)
        {
            return BackgroundSeriesReapplyResult.NotDisplayed;
        }

        string candidateId = state.DisplayedCandidateId;
        bool isOriginal = state.DisplayedCandidateIsOriginal;
        long nextVersion = state.SessionVersion + 1;
        BackgroundSeriesDisplayInstruction instruction = new(
            BackgroundSeriesDisplayAction.ShowDirect,
            position,
            candidateId,
            isOriginal,
            nextVersion);
        try
        {
            _display.Apply(instruction);
        }
        catch (Exception exception)
        {
            // Reserve the failed version even though the armed lifetime is gone, so any recovery
            // instruction (and a later explicit retry) is strictly newer than the failed repaint.
            state.SessionVersion = nextVersion;
            state.LifetimeActive = false;
            state.PreviousCandidateId = null;
            state.DisplayedCandidateId = null;
            state.DisplayedCandidateIsOriginal = false;
            _diagnostics.Error($"Display port failed to reapply the current presentation at {position}: {exception.Message}");
            RestoreOrdinaryPresentation(position, state, true);
            return BackgroundSeriesReapplyResult.ReplayFailed;
        }

        state.SessionVersion = nextVersion;
        return BackgroundSeriesReapplyResult.Replayed;
    }

    /// <summary>
    /// Advances runtime observation through the injected clock. Once-per-display work is unchanged;
    /// this checks for an effective lifetime that has lost its entire candidate pool.
    /// </summary>
    public void Tick()
    {
        foreach (KeyValuePair<DisplayPosition, PositionState> pair in _positions)
        {
            PositionState state = pair.Value;
            if (state.EffectiveId == null || !state.LifetimeActive)
            {
                continue;
            }

            BackgroundSeriesDefinition definition = GetDefinition(state.EffectiveId);
            if (definition == null || ResolvePool(definition, pair.Key).Count == 0)
            {
                CancelLifetime(pair.Key, state);
                _diagnostics.Warn($"Background series '{state.EffectiveId}' lost all eligible candidates at {pair.Key}; falling back to ordinary.");
            }
        }
    }

    /// <summary>Restores every visible managed presentation, used when the runtime's owner is disposing.</summary>
    public void Shutdown()
    {
        foreach (DisplayPosition position in Enum.GetValues(typeof(DisplayPosition)))
        {
            OnPositionHidden(position);
        }
    }

    private void BuildDefinitions(
        IEnumerable<BackgroundSeriesDefinition> registeredDefinitions,
        IEnumerable<BackgroundSeriesDefinition> playerDefinitions)
    {
        foreach (BackgroundSeriesDefinition builtIn in BuiltInBackgroundSeries.All)
        {
            _definitions.Add(builtIn.Id, builtIn);
            _orderedDefinitions.Add(builtIn);
        }

        AddDefinitions(registeredDefinitions, BackgroundSeriesOwnership.Registered);
        AddDefinitions(playerDefinitions, BackgroundSeriesOwnership.Player);
    }

    private void AddDefinitions(IEnumerable<BackgroundSeriesDefinition> definitions, BackgroundSeriesOwnership expectedOwnership)
    {
        if (definitions == null)
        {
            return;
        }

        foreach (BackgroundSeriesDefinition definition in definitions)
        {
            string reason = ValidateDefinition(definition, expectedOwnership);
            if (reason != null)
            {
                _diagnostics.Warn($"Background series definition was rejected: {reason}");
                continue;
            }

            if (_definitions.ContainsKey(definition.Id))
            {
                _diagnostics.Warn($"Background series identifier '{definition.Id}' is already owned; the later definition was rejected.");
                continue;
            }

            _definitions.Add(definition.Id, definition);
            _orderedDefinitions.Add(definition);
        }
    }

    private static string ValidateDefinition(BackgroundSeriesDefinition definition, BackgroundSeriesOwnership expectedOwnership)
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

        return null;
    }

    private void LoadSelections(Dictionary<DisplayPosition, string> configuredSelections)
    {
        BackgroundSeriesSaveData saved = null;
        try
        {
            saved = _store.Load();
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Failed to load background series persistence: {exception.Message}");
        }

        PositionState main = _positions[DisplayPosition.MainMenu];
        BackgroundSeriesMainMenuSaveData savedMain = saved?.MainMenu;
        string savedMode = savedMain?.Mode;
        if (string.Equals(savedMode, BackgroundSeriesSaveModes.Series, StringComparison.OrdinalIgnoreCase))
        {
            string id = savedMain.SeriesId;
            if (!BackgroundSeriesConfigurationParser.IsBlank(id))
            {
                main.EffectiveId = id;
                main.LifetimeActive = IsUsable(id, DisplayPosition.MainMenu);
                if (!main.LifetimeActive)
                {
                    _diagnostics.Warn($"Remembered main-menu series '{id}' is unavailable; ordinary visuals remain in charge.");
                }
            }
            else
            {
                _diagnostics.Warn("Remembered main-menu series has no stable id; falling back to ordinary.");
            }
        }
        else if (!BackgroundSeriesConfigurationParser.IsBlank(savedMode)
            && !string.Equals(savedMode, BackgroundSeriesSaveModes.Ordinary, StringComparison.OrdinalIgnoreCase))
        {
            _diagnostics.Warn($"Remembered main-menu series mode '{savedMode}' is invalid; falling back to ordinary.");
        }

        foreach (DisplayPosition position in Enum.GetValues(typeof(DisplayPosition)))
        {
            if (position == DisplayPosition.MainMenu)
            {
                continue;
            }

            PositionState state = _positions[position];
            string raw;
            if (!configuredSelections.TryGetValue(position, out raw))
            {
                raw = "";
            }

            string key = PositionKey(position);
            BackgroundSeriesPositionSaveData savedPosition = FindPosition(saved, key);
            string effective;
            if (savedPosition == null)
            {
                effective = raw;
            }
            else
            {
                string previousRaw = savedPosition.LastConfiguredSeriesId ?? "";
                effective = string.Equals(previousRaw, raw, StringComparison.Ordinal)
                    ? savedPosition.EffectiveSeriesId ?? ""
                    : raw;
            }

            state.LastConfiguredRaw = raw;
            state.EffectiveId = BackgroundSeriesConfigurationParser.IsBlank(effective) ? null : effective;
            if (state.EffectiveId != null)
            {
                state.LifetimeActive = IsUsable(state.EffectiveId, position);
                if (!state.LifetimeActive)
                {
                    _diagnostics.Warn($"Remembered {key} series '{state.EffectiveId}' is unavailable; ordinary visuals remain in charge.");
                }
            }
        }
    }

    private static BackgroundSeriesPositionSaveData FindPosition(BackgroundSeriesSaveData saved, string key)
    {
        if (saved == null || saved.Positions == null)
        {
            return null;
        }

        BackgroundSeriesPositionSaveData exact;
        if (saved.Positions.TryGetValue(key, out exact))
        {
            return exact;
        }

        foreach (KeyValuePair<string, BackgroundSeriesPositionSaveData> pair in saved.Positions)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Value;
            }
        }

        return null;
    }

    private bool IsUsable(string seriesId, DisplayPosition position)
    {
        BackgroundSeriesDefinition definition = GetDefinition(seriesId);
        return definition != null && ResolvePool(definition, position).Count > 0;
    }

    private List<Candidate> ResolvePool(BackgroundSeriesDefinition definition, DisplayPosition position)
    {
        List<Candidate> pool = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        string[] originals = BackgroundCandidateIds.GetOriginals(position);
        List<BackgroundSeriesCatalogEntry> catalog = ReadCatalog();

        if (definition.CandidateSource == SeriesCandidateSource.Explicit)
        {
            foreach (string raw in definition.ExplicitCandidates)
            {
                if (BackgroundSeriesConfigurationParser.IsBlank(raw))
                {
                    WarnDuringResolution(position, definition.Id, $"Series '{definition.Id}' at {position} has an empty explicit candidate reference; omitted.");
                    continue;
                }

                if (BackgroundCandidateIds.IsOriginal(raw))
                {
                    if (position == DisplayPosition.MainMenu && Array.IndexOf(originals, raw) >= 0)
                    {
                        if (seen.Add(raw))
                        {
                            pool.Add(new Candidate(raw, true));
                        }
                        else
                        {
                            WarnDuringResolution(position, definition.Id, $"Series '{definition.Id}' at {position} repeats original '{raw}'; later duplicate omitted.");
                        }
                    }
                    else
                    {
                        WarnDuringResolution(position, definition.Id, $"Series '{definition.Id}' at {position} cannot use original '{raw}' in an explicit list; omitted.");
                    }

                    continue;
                }

                bool sameIdSeen = false;
                bool wrongPositionSeen = false;
                bool ineligibleSeen = false;
                foreach (BackgroundSeriesCatalogEntry entry in catalog)
                {
                    if (!string.Equals(entry.Id, raw, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    sameIdSeen = true;
                    if (entry.Position != position)
                    {
                        wrongPositionSeen = true;
                        continue;
                    }

                    if (!entry.IsAssetLoaded || !entry.IsUnlocked)
                    {
                        ineligibleSeen = true;
                        continue;
                    }

                    if (!seen.Add(raw))
                    {
                        WarnDuringResolution(position, definition.Id, $"Series '{definition.Id}' at {position} repeats candidate '{raw}'; later duplicate omitted.");
                    }
                    else
                    {
                        pool.Add(new Candidate(raw, false));
                    }

                    sameIdSeen = false;
                    wrongPositionSeen = false;
                    ineligibleSeen = false;
                    break;
                }

                if (sameIdSeen)
                {
                    string reason = wrongPositionSeen
                        ? "targets a different display position"
                        : ineligibleSeen
                            ? "is locked or has no valid loaded asset"
                            : "is not eligible";
                    WarnDuringResolution(position, definition.Id, $"Series '{definition.Id}' at {position}: explicit candidate '{raw}' {reason}; omitted.");
                }
            }

            return pool;
        }

        if (definition.CandidateSource == SeriesCandidateSource.All
            || definition.CandidateSource == SeriesCandidateSource.VanillaOnly)
        {
            foreach (string original in originals)
            {
                if (seen.Add(original))
                {
                    pool.Add(new Candidate(original, true));
                }
            }
        }

        if (definition.CandidateSource == SeriesCandidateSource.All
            || definition.CandidateSource == SeriesCandidateSource.ModOnly)
        {
            foreach (BackgroundSeriesCatalogEntry entry in catalog)
            {
                if (BackgroundSeriesConfigurationParser.IsBlank(entry.Id)
                    || entry.Position != position
                    || !entry.IsAssetLoaded
                    || !entry.IsUnlocked
                    || BackgroundCandidateIds.IsOriginal(entry.Id))
                {
                    continue;
                }

                if (seen.Add(entry.Id))
                {
                    pool.Add(new Candidate(entry.Id, false));
                }
            }
        }

        return pool;
    }

    private List<BackgroundSeriesCatalogEntry> ReadCatalog()
    {
        List<BackgroundSeriesCatalogEntry> entries = new();
        try
        {
            IEnumerable<BackgroundSeriesCatalogEntry> source = _catalog.GetRegisteredBackgrounds();
            if (source == null)
            {
                return entries;
            }

            foreach (BackgroundSeriesCatalogEntry entry in source)
            {
                if (entry != null)
                {
                    entries.Add(entry);
                }
            }
        }
        catch (Exception exception)
        {
            string message = $"Failed to read registered backgrounds: {exception.Message}";
            if (_emittedResolutionWarnings.Add("catalog\0" + message))
            {
                _diagnostics.Error(message);
            }
        }

        return entries;
    }

    private void WarnDuringResolution(DisplayPosition position, string definitionId, string message)
    {
        if (_emittedResolutionWarnings.Add(position + "\0" + definitionId + "\0" + message))
        {
            _diagnostics.Warn(message);
        }
    }

    private DrawOutcome DrawAndPresent(
        DisplayPosition position,
        PositionState state,
        BackgroundSeriesDefinition definition)
    {
        List<Candidate> pool = ResolvePool(definition, position);
        if (pool.Count == 0)
        {
            return DrawOutcome.Unavailable;
        }

        Candidate selected;
        if (pool.Count == 1)
        {
            selected = pool[0];
        }
        else
        {
            List<Candidate> drawPool = pool;
            if (state.PreviousCandidateId != null)
            {
                int previousIndex = pool.FindIndex(candidate => string.Equals(candidate.Id, state.PreviousCandidateId, StringComparison.Ordinal));
                if (previousIndex >= 0)
                {
                    drawPool = new List<Candidate>(pool);
                    drawPool.RemoveAt(previousIndex);
                }
            }

            int index;
            try
            {
                index = _random.Next(drawPool.Count);
            }
            catch (Exception exception)
            {
                _diagnostics.Error($"Random source failed while drawing series '{definition.Id}' at {position}: {exception.Message}");
                return DrawOutcome.RandomFailed;
            }

            if (index < 0 || index >= drawPool.Count)
            {
                _diagnostics.Error($"Random source returned index {index} outside [0, {drawPool.Count}) for series '{definition.Id}' at {position}.");
                return DrawOutcome.RandomFailed;
            }

            selected = drawPool[index];
        }

        long nextVersion = state.SessionVersion + 1;
        BackgroundSeriesDisplayInstruction instruction = new(
            BackgroundSeriesDisplayAction.ShowDirect,
            position,
            selected.Id,
            selected.IsOriginal,
            nextVersion);
        try
        {
            _display.Apply(instruction);
        }
        catch (Exception exception)
        {
            // Reserve a version for the failed attempt so any recovery instruction is strictly newer.
            state.SessionVersion = nextVersion;
            _diagnostics.Error($"Display port failed to show '{selected.Id}' at {position}: {exception.Message}");
            return DrawOutcome.DisplayFailed;
        }

        state.SessionVersion = nextVersion;
        state.PreviousCandidateId = selected.Id;
        state.DisplayedCandidateId = selected.Id;
        state.DisplayedCandidateIsOriginal = selected.IsOriginal;
        return DrawOutcome.Presented;
    }

    private void CancelLifetime(DisplayPosition position, PositionState state)
    {
        state.LifetimeActive = false;
        state.PreviousCandidateId = null;
        RestoreManaged(position, state);
    }

    private void RestoreManaged(DisplayPosition position, PositionState state)
    {
        RestoreOrdinaryPresentation(position, state, false);
    }

    private void RestoreOrdinaryPresentation(DisplayPosition position, PositionState state, bool force)
    {
        if (!force && state.DisplayedCandidateId == null)
        {
            return;
        }

        long nextVersion = state.SessionVersion + 1;
        state.DisplayedCandidateId = null;
        state.DisplayedCandidateIsOriginal = false;
        state.SessionVersion = nextVersion;
        try
        {
            _display.Apply(new BackgroundSeriesDisplayInstruction(
                BackgroundSeriesDisplayAction.RestoreOrdinary,
                position,
                null,
                false,
                nextVersion));
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Display port failed to restore ordinary visuals at {position}: {exception.Message}");
        }
    }

    private BackgroundSeriesSaveData CaptureSave()
    {
        BackgroundSeriesSaveData snapshot = new();
        PositionState main = _positions[DisplayPosition.MainMenu];
        snapshot.MainMenu.Mode = main.EffectiveId == null
            ? BackgroundSeriesSaveModes.Ordinary
            : BackgroundSeriesSaveModes.Series;
        snapshot.MainMenu.SeriesId = main.EffectiveId ?? "";

        foreach (DisplayPosition position in Enum.GetValues(typeof(DisplayPosition)))
        {
            if (position == DisplayPosition.MainMenu)
            {
                continue;
            }

            PositionState state = _positions[position];
            snapshot.Positions[PositionKey(position)] = new BackgroundSeriesPositionSaveData
            {
                EffectiveSeriesId = state.EffectiveId ?? "",
                LastConfiguredSeriesId = state.LastConfiguredRaw ?? ""
            };
        }

        return snapshot;
    }

    private bool TrySave(BackgroundSeriesSaveData snapshot)
    {
        try
        {
            _store.Save(snapshot);
            return true;
        }
        catch (Exception exception)
        {
            _diagnostics.Error($"Failed to save background series persistence: {exception.Message}");
            return false;
        }
    }

    private static string PositionKey(DisplayPosition position)
    {
        switch (position)
        {
            case DisplayPosition.Loading:
                return "loading";
            case DisplayPosition.Death:
                return "death";
            case DisplayPosition.Victory:
                return "victory";
            case DisplayPosition.ArcadeIntro:
                return "arcadeIntro";
            case DisplayPosition.ArcadeLoading:
                return "arcadeLoading";
            case DisplayPosition.ArcadeDeath:
                return "arcadeDeath";
            default:
                throw new ArgumentOutOfRangeException(nameof(position));
        }
    }

    private static void EnsurePosition(DisplayPosition position)
    {
        if (!Enum.IsDefined(typeof(DisplayPosition), position))
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }
    }
}
