using Blasphemous.CustomBackgrounds.Series;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Blasphemous.CustomBackgrounds.Tests;

internal sealed class RecordingDisplay : IBackgroundSeriesDisplay
{
    public List<BackgroundSeriesDisplayInstruction> Instructions { get; } = new();

    public Dictionary<DisplayPosition, string> Outstanding { get; } = new();

    public Exception? FailBeforeApply { get; set; }

    public void Apply(BackgroundSeriesDisplayInstruction instruction)
    {
        if (FailBeforeApply != null)
        {
            throw FailBeforeApply;
        }

        Instructions.Add(instruction);
        if (instruction.Action == BackgroundSeriesDisplayAction.ShowDirect)
        {
            Outstanding[instruction.Position] = instruction.CandidateId;
        }
        else
        {
            Outstanding.Remove(instruction.Position);
        }
    }
}

internal sealed class ControlledRandom : IBackgroundSeriesRandom
{
    private Queue<int> _results = new();

    public List<int> Bounds { get; } = new();

    public void Configure(params int[] results)
    {
        _results = new Queue<int>(results);
        Bounds.Clear();
    }

    public int Next(int exclusiveUpperBound)
    {
        Bounds.Add(exclusiveUpperBound);
        if (_results.Count == 0)
        {
            throw new InvalidOperationException("The test did not provide a controlled random result.");
        }

        return _results.Dequeue();
    }
}

internal sealed class PartiallyMutatingDisplay : IBackgroundSeriesDisplay
{
    public List<BackgroundSeriesDisplayInstruction> Instructions { get; } = new();

    public Dictionary<DisplayPosition, string> Outstanding { get; } = new();

    public Exception? RemoveLayersThenThrow { get; set; }

    public void Apply(BackgroundSeriesDisplayInstruction instruction)
    {
        Instructions.Add(instruction);
        if (instruction.Action == BackgroundSeriesDisplayAction.RestoreOrdinary)
        {
            Outstanding.Remove(instruction.Position);
            return;
        }

        if (RemoveLayersThenThrow != null)
        {
            // Adversarial display: the replacement removes the old visible layer before failing.
            Outstanding.Remove(instruction.Position);
            throw RemoveLayersThenThrow;
        }

        Outstanding[instruction.Position] = instruction.CandidateId;
    }
}

internal sealed class FixedClock : IBackgroundSeriesClock
{
    public double NowSeconds { get; set; }
}

internal sealed class RecordingDiagnostics : IBackgroundSeriesDiagnostics
{
    public List<string> Warnings { get; } = new();

    public List<string> Errors { get; } = new();

    public void Warn(string message)
    {
        Warnings.Add(message);
    }

    public void Error(string message)
    {
        Errors.Add(message);
    }
}

internal sealed class MutableCatalog : IBackgroundSeriesCatalog
{
    private readonly List<BackgroundSeriesCatalogEntry> _entries = new();

    public MutableCatalog(params BackgroundSeriesCatalogEntry[] entries)
    {
        _entries.AddRange(entries);
    }

    public IEnumerable<BackgroundSeriesCatalogEntry> GetRegisteredBackgrounds()
    {
        return _entries.ToList();
    }

    public MutableCatalog Add(string id, DisplayPosition position, bool unlocked = true, bool loaded = true)
    {
        _entries.Add(new BackgroundSeriesCatalogEntry(id, position, loaded, unlocked));
        return this;
    }

    public MutableCatalog Remove(string id)
    {
        _entries.RemoveAll(entry => entry.Id == id);
        return this;
    }

    public MutableCatalog SetUnlocked(string id, bool unlocked)
    {
        for (int index = 0; index < _entries.Count; index++)
        {
            BackgroundSeriesCatalogEntry entry = _entries[index];
            if (entry.Id == id)
            {
                _entries[index] = new BackgroundSeriesCatalogEntry(entry.Id, entry.Position, entry.IsAssetLoaded, unlocked);
            }
        }

        return this;
    }

    public MutableCatalog SetLoaded(string id, bool loaded)
    {
        for (int index = 0; index < _entries.Count; index++)
        {
            BackgroundSeriesCatalogEntry entry = _entries[index];
            if (entry.Id == id)
            {
                _entries[index] = new BackgroundSeriesCatalogEntry(entry.Id, entry.Position, loaded, entry.IsUnlocked);
            }
        }

        return this;
    }
}

internal sealed class InMemoryStore : IBackgroundSeriesStore
{
    public InMemoryStore(BackgroundSeriesSaveData? initial = null)
    {
        Saved = initial ?? new BackgroundSeriesSaveData();
    }

    public BackgroundSeriesSaveData Saved { get; private set; }

    public int SaveCount { get; private set; }

    public int SaveAttempts { get; private set; }

    public bool FailLoad { get; set; }

    public bool FailSave { get; set; }

    public int? FailSaveAttempt { get; set; }

    public BackgroundSeriesSaveData Load()
    {
        if (FailLoad)
        {
            throw new InvalidOperationException("controlled load failure");
        }

        return Clone(Saved);
    }

    public void Save(BackgroundSeriesSaveData state)
    {
        SaveAttempts++;
        if (FailSave || FailSaveAttempt == SaveAttempts)
        {
            throw new InvalidOperationException("controlled save failure");
        }

        SaveCount++;
        Saved = Clone(state);
    }

    public static string Json(BackgroundSeriesSaveData state)
    {
        return JsonConvert.SerializeObject(state, Formatting.Indented);
    }

    private static BackgroundSeriesSaveData Clone(BackgroundSeriesSaveData state)
    {
        string json = JsonConvert.SerializeObject(state);
        return JsonConvert.DeserializeObject<BackgroundSeriesSaveData>(json)!;
    }
}

internal sealed class RuntimeHarness
{
    public RuntimeHarness(
        string config = "{}",
        IEnumerable<BackgroundSeriesDefinition>? registered = null,
        BackgroundSeriesSaveData? saved = null,
        double now = 0,
        MutableCatalog? catalog = null,
        IBackgroundSeriesDisplay? displayPort = null)
    {
        Display = new RecordingDisplay();
        Diagnostics = new RecordingDiagnostics();
        Store = new InMemoryStore(saved);
        Clock = new FixedClock { NowSeconds = now };
        Catalog = catalog ?? new MutableCatalog();
        Random = new ControlledRandom();
        Runtime = new BackgroundSeriesRuntime(
            registered ?? Array.Empty<BackgroundSeriesDefinition>(),
            config,
            Clock,
            Random,
            displayPort ?? Display,
            Catalog,
            Diagnostics,
            Store);
    }

    public RecordingDisplay Display { get; }

    public RecordingDiagnostics Diagnostics { get; }

    public InMemoryStore Store { get; }

    public FixedClock Clock { get; }

    public MutableCatalog Catalog { get; }

    public ControlledRandom Random { get; }

    public BackgroundSeriesRuntime Runtime { get; }

    public RuntimeHarness WithRandom(params int[] results)
    {
        Random.Configure(results);
        return this;
    }
}
