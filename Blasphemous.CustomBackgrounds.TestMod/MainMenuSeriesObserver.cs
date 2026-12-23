using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using System.Collections.Generic;
using System.Text;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Read-only real-game observation harness. It reads the main mod's public main-menu series
/// queries and reports availability, selection, presentation and post-launch restoration.
/// It never supplies choices, time, randomness, presentation, or expected results.
/// </summary>
internal sealed class MainMenuSeriesObserver
{
    private string? _lastAvailability;
    private string? _lastState;
    private bool _scenarioDeclared;

    internal void Observe()
    {
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds? product =
            global::Blasphemous.CustomBackgrounds.Main.CustomBackgrounds;
        if (product == null)
        {
            return;
        }

        IList<BackgroundSeriesEntry> entries = product.GetAvailableMainMenuSeriesEntries();
        if (entries.Count == 0)
        {
            // The main mod creates its series runtime after all mods have initialized.
            return;
        }

        BackgroundSeriesState state = product.MainMenuSeriesState;

        string availability = DescribeAvailability(entries);
        if (!string.Equals(availability, _lastAvailability, System.StringComparison.Ordinal))
        {
            _lastAvailability = availability;
            ModLog.Info("[SERIES_OBSERVED] available " + availability);
            if (!_scenarioDeclared)
            {
                _scenarioDeclared = true;
                SeriesScenarioMarkers.EmitExpected();
            }
        }

        string selection = DescribeState(state);
        if (!string.Equals(selection, _lastState, System.StringComparison.Ordinal))
        {
            string previous = _lastState ?? "<initial-ordinary>";
            _lastState = selection;
            ModLog.Info("[SERIES_OBSERVED] selection " + selection + " | previous=" + previous);
        }
    }

    private static string DescribeAvailability(IList<BackgroundSeriesEntry> entries)
    {
        StringBuilder builder = new();
        builder.Append("count=").Append(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            BackgroundSeriesEntry entry = entries[i];
            builder.Append(" | ").Append(i).Append(':').Append(entry.Id).Append(":label=").Append(entry.Label);
        }

        return builder.ToString();
    }

    private static string DescribeState(BackgroundSeriesState state)
    {
        return "position=" + state.Position
            + " effective=" + (state.EffectiveSeriesId ?? "<ordinary>")
            + " usable=" + state.Usable
            + " active=" + state.Active
            + " displayed=" + (state.DisplayedCandidateId ?? "<none>");
    }
}
