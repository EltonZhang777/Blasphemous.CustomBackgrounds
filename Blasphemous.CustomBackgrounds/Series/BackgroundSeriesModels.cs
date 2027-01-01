using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Blasphemous.CustomBackgrounds.Series;

/// <summary>
/// The seven independent places where a managed background can be displayed.
/// </summary>
public enum DisplayPosition
{
    /// <summary>The title screen, including its four native selectable originals.</summary>
    MainMenu,

    /// <summary>The regular loading screen.</summary>
    Loading,

    /// <summary>The regular death screen.</summary>
    Death,

    /// <summary>The victory message screen.</summary>
    Victory,

    /// <summary>The arcade introduction screen.</summary>
    ArcadeIntro,

    /// <summary>The arcade loading screen.</summary>
    ArcadeLoading,

    /// <summary>The arcade death screen.</summary>
    ArcadeDeath
}

/// <summary>
/// Selects how a series builds its eligible candidate pool.
/// </summary>
public enum SeriesCandidateSource
{
    /// <summary>All originals followed by all eligible registered backgrounds.</summary>
    All,

    /// <summary>Originals only.</summary>
    VanillaOnly,

    /// <summary>Eligible registered backgrounds only.</summary>
    ModOnly,

    /// <summary>Only the authors' explicit, ordered candidate references.</summary>
    Explicit
}

/// <summary>
/// Selects the next candidate from a series' eligible pool.
/// </summary>
public enum SeriesSelectionRule
{
    /// <summary>Choose a random eligible candidate, avoiding an immediate repeat when possible.</summary>
    Random,

    /// <summary>Reserved for a later ticket; rejected by this runtime.</summary>
    Sequential
}

/// <summary>
/// Selects when a series chooses and advances its displayed candidate.
/// </summary>
public enum SeriesPresentationRule
{
    /// <summary>Draw once when the position appears and keep the result until it leaves.</summary>
    OncePerDisplay,

    /// <summary>Reserved for a later ticket; rejected by this runtime.</summary>
    TimedRotation
}

/// <summary>
/// Identifies who owns a series definition. Ownership never changes by configuration.
/// </summary>
public enum BackgroundSeriesOwnership
{
    /// <summary>A reserved, read-only definition shipped with the mod.</summary>
    BuiltIn,

    /// <summary>A process-local definition supplied by a registered mod.</summary>
    Registered,

    /// <summary>A definition read from the player's configuration document.</summary>
    Player
}

/// <summary>
/// Reserved stable original-background candidate identifiers.
/// </summary>
public static class BackgroundCandidateIds
{
    /// <summary>The first native main-menu original.</summary>
    public const string VanillaMainMenu0 = "vanilla.main-menu.0";

    /// <summary>The second native main-menu original.</summary>
    public const string VanillaMainMenu1 = "vanilla.main-menu.1";

    /// <summary>The third native main-menu original.</summary>
    public const string VanillaMainMenu2 = "vanilla.main-menu.2";

    /// <summary>The fourth native main-menu original.</summary>
    public const string VanillaMainMenu3 = "vanilla.main-menu.3";

    /// <summary>The single original loading background.</summary>
    public const string VanillaLoading = "vanilla.loading";

    /// <summary>The single original death background.</summary>
    public const string VanillaDeath = "vanilla.death";

    /// <summary>The single original victory background.</summary>
    public const string VanillaVictory = "vanilla.victory";

    /// <summary>The single original arcade introduction background.</summary>
    public const string VanillaArcadeIntro = "vanilla.arcade-intro";

    /// <summary>The single original arcade loading background.</summary>
    public const string VanillaArcadeLoading = "vanilla.arcade-loading";

    /// <summary>The single original arcade death background.</summary>
    public const string VanillaArcadeDeath = "vanilla.arcade-death";

    internal static string[] GetOriginals(DisplayPosition position)
    {
        switch (position)
        {
            case DisplayPosition.MainMenu:
                return
                [
                    VanillaMainMenu0,
                    VanillaMainMenu1,
                    VanillaMainMenu2,
                    VanillaMainMenu3
                ];
            case DisplayPosition.Loading:
                return [VanillaLoading];
            case DisplayPosition.Death:
                return [VanillaDeath];
            case DisplayPosition.Victory:
                return [VanillaVictory];
            case DisplayPosition.ArcadeIntro:
                return [VanillaArcadeIntro];
            case DisplayPosition.ArcadeLoading:
                return [VanillaArcadeLoading];
            case DisplayPosition.ArcadeDeath:
                return [VanillaArcadeDeath];
            default:
                throw new ArgumentOutOfRangeException(nameof(position));
        }
    }

    internal static bool IsOriginal(string id)
    {
        foreach (string original in GetOriginals(DisplayPosition.MainMenu))
        {
            if (string.Equals(id, original, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return string.Equals(id, VanillaLoading, StringComparison.Ordinal)
            || string.Equals(id, VanillaDeath, StringComparison.Ordinal)
            || string.Equals(id, VanillaVictory, StringComparison.Ordinal)
            || string.Equals(id, VanillaArcadeIntro, StringComparison.Ordinal)
            || string.Equals(id, VanillaArcadeLoading, StringComparison.Ordinal)
            || string.Equals(id, VanillaArcadeDeath, StringComparison.Ordinal);
    }
}

/// <summary>
/// The immutable built-in series definitions and their reserved identifiers and names.
/// </summary>
public static class BuiltInBackgroundSeries
{
    /// <summary>The stable identifier of the random vanilla series.</summary>
    public const string RandomVanillaId = "builtin.random-vanilla";

    /// <summary>The stable identifier of the random mod series.</summary>
    public const string RandomModId = "builtin.random-mod";

    /// <summary>The stable identifier of the random vanilla-and-mod series.</summary>
    public const string RandomAllId = "builtin.random-all";

    /// <summary>The display name of the random vanilla series.</summary>
    public const string RandomVanillaName = "Random Vanilla Backgrounds";

    /// <summary>The display name of the random mod series.</summary>
    public const string RandomModName = "Random Mod Backgrounds";

    /// <summary>The display name of the random vanilla-and-mod series.</summary>
    public const string RandomAllName = "Random Backgrounds";

    /// <summary>The three reserved definitions in their fixed selector order.</summary>
    public static IList<BackgroundSeriesDefinition> All { get; } = new ReadOnlyCollection<BackgroundSeriesDefinition>(
    [
        Create(RandomVanillaId, RandomVanillaName, SeriesCandidateSource.VanillaOnly),
        Create(RandomModId, RandomModName, SeriesCandidateSource.ModOnly),
        Create(RandomAllId, RandomAllName, SeriesCandidateSource.All)
    ]);

    private static BackgroundSeriesDefinition Create(string id, string name, SeriesCandidateSource source)
    {
        return new BackgroundSeriesDefinition(
            id,
            name,
            source,
            [],
            SeriesSelectionRule.Random,
            SeriesPresentationRule.OncePerDisplay,
            null,
            BackgroundSeriesOwnership.BuiltIn,
            null);
    }
}

/// <summary>
/// An immutable background-series definition. Runtime progress is never stored here.
/// </summary>
public sealed class BackgroundSeriesDefinition
{
    private readonly ReadOnlyCollection<string> _explicitCandidates;

    /// <summary>Creates an immutable definition value. Eligibility is resolved by the runtime.</summary>
    public BackgroundSeriesDefinition(
        string id,
        string name,
        SeriesCandidateSource candidateSource,
        IEnumerable<string> explicitCandidates,
        SeriesSelectionRule selectionRule = SeriesSelectionRule.Random,
        SeriesPresentationRule presentationRule = SeriesPresentationRule.OncePerDisplay,
        double? rotationIntervalSeconds = null,
        BackgroundSeriesOwnership ownership = BackgroundSeriesOwnership.Registered,
        string ownerModId = null)
    {
        Id = id;
        Name = name;
        CandidateSource = candidateSource;
        string[] copiedCandidates = explicitCandidates == null
            ? new string[0]
            : new List<string>(explicitCandidates).ToArray();
        _explicitCandidates = new ReadOnlyCollection<string>(copiedCandidates);
        SelectionRule = selectionRule;
        PresentationRule = presentationRule;
        RotationIntervalSeconds = rotationIntervalSeconds;
        Ownership = ownership;
        OwnerModId = ownerModId;
    }

    /// <summary>The stable, case-sensitive identity of the series.</summary>
    public string Id { get; }

    /// <summary>The human-readable selector label. It is not the current candidate.</summary>
    public string Name { get; }

    /// <summary>How the eligible pool is assembled.</summary>
    public SeriesCandidateSource CandidateSource { get; }

    /// <summary>The authored ordered explicit references, or an empty list for automatic sources.</summary>
    public IList<string> ExplicitCandidates => _explicitCandidates;

    /// <summary>The selection rule.</summary>
    public SeriesSelectionRule SelectionRule { get; }

    /// <summary>The presentation rule.</summary>
    public SeriesPresentationRule PresentationRule { get; }

    /// <summary>The optional rotation interval in seconds; null for once-per-display definitions.</summary>
    public double? RotationIntervalSeconds { get; }

    /// <summary>The ownership kind.</summary>
    public BackgroundSeriesOwnership Ownership { get; }

    /// <summary>The optional registering mod identifier.</summary>
    public string OwnerModId { get; }

}

/// <summary>
/// A live catalog fact for one registered mod background, in registration order.
/// </summary>
public sealed class BackgroundSeriesCatalogEntry
{
    /// <summary>Creates a catalog fact.</summary>
    public BackgroundSeriesCatalogEntry(string id, DisplayPosition position, bool isAssetLoaded, bool isUnlocked)
    {
        Id = id;
        Position = position;
        IsAssetLoaded = isAssetLoaded;
        IsUnlocked = isUnlocked;
    }

    /// <summary>The existing background name, also used as the candidate identifier.</summary>
    public string Id { get; }

    /// <summary>The background's concrete role/position.</summary>
    public DisplayPosition Position { get; }

    /// <summary>Whether the registration has a valid loaded visual asset.</summary>
    public bool IsAssetLoaded { get; }

    /// <summary>Whether the player has currently unlocked the background.</summary>
    public bool IsUnlocked { get; }
}

/// <summary>
/// One available series offered by a selector. The label is the series name, never a candidate.
/// </summary>
public sealed class BackgroundSeriesEntry
{
    internal BackgroundSeriesEntry(BackgroundSeriesDefinition definition)
    {
        Id = definition.Id;
        DisplayName = definition.Name;
    }

    /// <summary>The stable series identifier to pass to <see cref="BackgroundSeriesRuntime.TrySetSeries"/>.</summary>
    public string Id { get; }

    /// <summary>The series display name used as the selector label.</summary>
    public string DisplayName { get; }

    /// <summary>An alias of <see cref="DisplayName"/> for label rendering.</summary>
    public string Label => DisplayName;
}

/// <summary>
/// An immutable snapshot of one position's selection and presentation state.
/// </summary>
public sealed class BackgroundSeriesState
{
    internal BackgroundSeriesState(
        DisplayPosition position,
        string effectiveSeriesId,
        bool usable,
        bool active,
        string displayedCandidateId,
        bool displayedCandidateIsOriginal = false)
    {
        Position = position;
        EffectiveSeriesId = effectiveSeriesId;
        Usable = usable;
        Active = active;
        DisplayedCandidateId = displayedCandidateId;
        DisplayedCandidateIsOriginal = active && displayedCandidateIsOriginal;
    }

    /// <summary>The queried position.</summary>
    public DisplayPosition Position { get; }

    /// <summary>The effective remembered series identifier, or null for ordinary mode.</summary>
    public string EffectiveSeriesId { get; }

    /// <summary>Whether the effective definition currently resolves to a non-empty eligible pool.</summary>
    public bool Usable { get; }

    /// <summary>Whether this position currently has a managed candidate displayed.</summary>
    public bool Active { get; }

    /// <summary>The managed candidate identifier, or null when no managed visual is displayed.</summary>
    public string DisplayedCandidateId { get; }

    /// <summary>
    /// Whether the displayed managed candidate is a game original rather than a registered mod asset.
    /// Always false while no managed candidate is active.
    /// </summary>
    public bool DisplayedCandidateIsOriginal { get; }
}

/// <summary>
/// The direct presentation operations implemented in this ticket.
/// </summary>
public enum BackgroundSeriesDisplayAction
{
    /// <summary>Show a candidate directly as the position's managed visual, replacing transient state.</summary>
    ShowDirect,

    /// <summary>Remove every managed layer and restore ordinary visuals.</summary>
    RestoreOrdinary
}

/// <summary>
/// An immutable, ordered presentation instruction carrying the position's session version.
/// </summary>
public sealed class BackgroundSeriesDisplayInstruction
{
    internal BackgroundSeriesDisplayInstruction(
        BackgroundSeriesDisplayAction action,
        DisplayPosition position,
        string candidateId,
        bool isOriginal,
        long sessionVersion)
    {
        Action = action;
        Position = position;
        CandidateId = candidateId;
        IsOriginal = isOriginal;
        SessionVersion = sessionVersion;
    }

    /// <summary>The operation to apply.</summary>
    public BackgroundSeriesDisplayAction Action { get; }

    /// <summary>The position whose managed visuals are affected.</summary>
    public DisplayPosition Position { get; }

    /// <summary>The candidate to display for <see cref="BackgroundSeriesDisplayAction.ShowDirect"/>; otherwise null.</summary>
    public string CandidateId { get; }

    /// <summary>Whether the candidate is one of the game's original visuals.</summary>
    public bool IsOriginal { get; }

    /// <summary>The monotonically increasing per-position version used to reject stale work.</summary>
    public long SessionVersion { get; }
}

/// <summary>The serialized mode names used by the persistent handoff.</summary>
public static class BackgroundSeriesSaveModes
{
    /// <summary>No series is effective; the ordinary selection is in charge.</summary>
    public const string Ordinary = "ordinary";

    /// <summary>A series identity is effective, whether or not it is currently usable.</summary>
    public const string Series = "series";
}

/// <summary>The serialized main-menu series handoff, kept separate from legacy ordinary fields.</summary>
public sealed class BackgroundSeriesMainMenuSaveData
{
    /// <summary>Either <see cref="BackgroundSeriesSaveModes.Ordinary"/> or <see cref="BackgroundSeriesSaveModes.Series"/>.</summary>
    public string Mode { get; set; } = BackgroundSeriesSaveModes.Ordinary;

    /// <summary>The stable series identifier when <see cref="Mode"/> is a series; otherwise empty.</summary>
    public string SeriesId { get; set; } = "";
}

/// <summary>One non-menu position's newest effective identity and last raw configured identity.</summary>
public sealed class BackgroundSeriesPositionSaveData
{
    /// <summary>The effective series identifier, or empty when ordinary.</summary>
    public string EffectiveSeriesId { get; set; } = "";

    /// <summary>The raw configured identifier observed at the last reconciliation.</summary>
    public string LastConfiguredSeriesId { get; set; } = "";
}

/// <summary>
/// The persistent handoff owned by <see cref="IBackgroundSeriesStore"/>. Main-menu ordinary
/// persistence deliberately remains in the pre-existing legacy fields instead.
/// </summary>
public sealed class BackgroundSeriesSaveData
{
    /// <summary>The main-menu mode and stable series identity.</summary>
    public BackgroundSeriesMainMenuSaveData MainMenu { get; set; } = new();

    /// <summary>
    /// All six non-menu positions keyed by their documented configuration names. Values exist
    /// even while ordinary so future adapters can hand off without redefining storage.
    /// </summary>
    public Dictionary<string, BackgroundSeriesPositionSaveData> Positions { get; set; } = new(StringComparer.Ordinal);
}
