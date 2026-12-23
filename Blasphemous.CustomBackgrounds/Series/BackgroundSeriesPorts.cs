namespace Blasphemous.CustomBackgrounds.Series;

/// <summary>Monotonic unscaled time input. This ticket does not run timers, but owns the seam.</summary>
public interface IBackgroundSeriesClock
{
    /// <summary>The current unscaled monotonic time in seconds.</summary>
    double NowSeconds { get; }
}

/// <summary>Random source called only for an actual draw from an ordered eligible pool.</summary>
public interface IBackgroundSeriesRandom
{
    /// <summary>Returns an index in <c>[0, exclusiveUpperBound)</c>.</summary>
    int Next(int exclusiveUpperBound);
}

/// <summary>Output port for ordered, position-owned presentation instructions.</summary>
public interface IBackgroundSeriesDisplay
{
    /// <summary>Applies one immutable instruction. Direct show replaces prior transient managed state.</summary>
    void Apply(BackgroundSeriesDisplayInstruction instruction);
}

/// <summary>Live eligibility facts for registered mod backgrounds, in registration order.</summary>
public interface IBackgroundSeriesCatalog
{
    /// <summary>Returns a fresh registration-order enumeration each time it is called.</summary>
    System.Collections.Generic.IEnumerable<BackgroundSeriesCatalogEntry> GetRegisteredBackgrounds();
}

/// <summary>Non-fatal warnings and errors emitted while parsing or resolving series.</summary>
public interface IBackgroundSeriesDiagnostics
{
    /// <summary>Reports a rejected entry or fallback.</summary>
    void Warn(string message);

    /// <summary>Reports an infrastructure or whole-document failure.</summary>
    void Error(string message);
}

/// <summary>Persistent handoff used by the runtime instead of touching game or config files.</summary>
public interface IBackgroundSeriesStore
{
    /// <summary>Loads the previously saved handoff. Missing data is represented by a default snapshot.</summary>
    BackgroundSeriesSaveData Load();

    /// <summary>Persists a complete snapshot. The runtime passes a detached copy.</summary>
    void Save(BackgroundSeriesSaveData state);
}
