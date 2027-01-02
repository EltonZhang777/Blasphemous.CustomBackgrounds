using Blasphemous.CustomBackgrounds.Series;
using Blasphemous.ModdingAPI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Read-only real-game observation harness. It reads the main mod's public series queries and
/// reports availability, selection, presentation and post-launch restoration for every position.
/// It never supplies choices, time, randomness, presentation, or expected results.
/// </summary>
internal sealed class MainMenuSeriesObserver
{
    private const float VictorySteadyCaptureDelaySeconds = 0.75f;
    private const float DeathSteadyCaptureDelaySeconds = 2.5f;
    private string? _lastAvailability;
    private string? _lastLoadingAvailability;
    private string? _lastState;
    private string? _lastLoadingState;
    private string? _lastDeathAvailability;
    private string? _lastVictoryAvailability;
    private string? _lastDeathState;
    private string? _lastVictoryState;
    private bool _lastLoadingActive;
    private bool _lastDeathActive;
    private bool _lastVictoryActive;
    private PendingScreenCapture? _pendingDeathCapture;
    private PendingScreenCapture? _pendingVictoryCapture;
    private bool _scenarioDeclared;
    private int _captureSequence;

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

        string availability = DescribeAvailability(entries);
        if (!string.Equals(availability, _lastAvailability, System.StringComparison.Ordinal))
        {
            _lastAvailability = availability;
            ModLog.Info("[SERIES_OBSERVED] available position=MainMenu " + availability);
            if (!_scenarioDeclared)
            {
                _scenarioDeclared = true;
                SeriesScenarioMarkers.EmitExpected();
            }
        }

        ObserveState(product, DisplayPosition.MainMenu, "selection", ref _lastState);
        ObserveLoading(product);
        ObserveScreen(
            product,
            DisplayPosition.Death,
            "death",
            ref _lastDeathAvailability,
            ref _lastDeathState,
            ref _lastDeathActive,
            ref _pendingDeathCapture);
        ObserveScreen(
            product,
            DisplayPosition.Victory,
            "victory",
            ref _lastVictoryAvailability,
            ref _lastVictoryState,
            ref _lastVictoryActive,
            ref _pendingVictoryCapture);
        CapturePendingScreenFrame(product, DisplayPosition.Death, ref _pendingDeathCapture);
        CapturePendingScreenFrame(product, DisplayPosition.Victory, ref _pendingVictoryCapture);
    }

    private void ObserveLoading(
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds product)
    {
        IList<BackgroundSeriesEntry> entries =
            product.GetAvailableBackgroundSeriesEntries(DisplayPosition.Loading);
        string availability = DescribeAvailability(entries);
        if (!string.Equals(availability, _lastLoadingAvailability, System.StringComparison.Ordinal))
        {
            _lastLoadingAvailability = availability;
            ModLog.Info("[SERIES_OBSERVED] loading.available " + availability);
        }

        BackgroundSeriesState state = product.GetBackgroundSeriesState(DisplayPosition.Loading);
        string selection = DescribeState(state);
        if (!string.Equals(selection, _lastLoadingState, StringComparison.Ordinal))
        {
            string previous = _lastLoadingState ?? "<initial-ordinary>";
            _lastLoadingState = selection;
            ModLog.Info("[SERIES_OBSERVED] loading.selection " + selection + " | previous=" + previous);
            if (state.Active || _lastLoadingActive)
            {
                CaptureLoadingFrame(state);
            }
        }

        _lastLoadingActive = state.Active;
    }

    private void CaptureLoadingFrame(BackgroundSeriesState state)
    {
        string? directory = Environment.GetEnvironmentVariable("CB_SERIES_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
            string effective = FileToken(state.EffectiveSeriesId ?? "ordinary");
            string displayed = FileToken(state.DisplayedCandidateId ?? "none");
            string fileName = _captureSequence.ToString("D3")
                + "-loading-effective-" + effective
                + "-displayed-" + displayed
                + "-active-" + state.Active
                + "-original-" + state.DisplayedCandidateIsOriginal
                + ".png";
            _captureSequence++;
            string path = Path.Combine(directory, fileName);
            ModLog.Info("[SERIES_CAPTURE] requested file=" + path + " " + DescribeState(state));
            ScreenCapture.CaptureScreenshot(path);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CAPTURE] failed error=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private void ObserveScreen(
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds product,
        DisplayPosition position,
        string prefix,
        ref string? lastAvailability,
        ref string? lastState,
        ref bool lastActive,
        ref PendingScreenCapture? pendingCapture)
    {
        IList<BackgroundSeriesEntry> entries = product.GetAvailableBackgroundSeriesEntries(position);
        string availability = DescribeAvailability(entries);
        if (!string.Equals(availability, lastAvailability, StringComparison.Ordinal))
        {
            lastAvailability = availability;
            ModLog.Info("[SERIES_OBSERVED] " + prefix + ".available " + availability);
        }

        BackgroundSeriesState state = product.GetBackgroundSeriesState(position);
        string selection = DescribeState(state);
        if (!string.Equals(selection, lastState, StringComparison.Ordinal))
        {
            string previous = lastState ?? "<initial-ordinary>";
            lastState = selection;
            ModLog.Info("[SERIES_OBSERVED] " + prefix + ".selection " + selection + " | previous=" + previous);
            if (state.Active || lastActive)
            {
                CaptureScreenFrame(prefix, state, state.Active ? "onset" : "hidden");
            }

            if (state.Active)
            {
                ScheduleSteadyCapture(prefix, selection, ref pendingCapture);
            }
            else
            {
                pendingCapture = null;
            }
        }

        lastActive = state.Active;
    }

    private static void ScheduleSteadyCapture(
        string screen,
        string selection,
        ref PendingScreenCapture? pendingCapture)
    {
        pendingCapture = null;
        if (CaptureDirectory() == null)
        {
            return;
        }

        float delaySeconds = string.Equals(screen, "death", StringComparison.Ordinal)
            ? DeathSteadyCaptureDelaySeconds
            : VictorySteadyCaptureDelaySeconds;
        PendingScreenCapture request = new()
        {
            Screen = screen,
            Selection = selection,
            DueAt = Time.realtimeSinceStartup + delaySeconds,
        };
        pendingCapture = request;
        ModLog.Info("[SERIES_CAPTURE] steady scheduled screen=" + screen
            + " delaySeconds=" + delaySeconds + " " + selection);
    }

    private void CapturePendingScreenFrame(
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds product,
        DisplayPosition position,
        ref PendingScreenCapture? pendingCapture)
    {
        PendingScreenCapture? request = pendingCapture;
        if (request == null || Time.realtimeSinceStartup < request.DueAt)
        {
            return;
        }

        pendingCapture = null;
        BackgroundSeriesState state = product.GetBackgroundSeriesState(position);
        string current = DescribeState(state);
        if (!state.Active || !string.Equals(current, request.Selection, StringComparison.Ordinal))
        {
            ModLog.Info("[SERIES_CAPTURE] steady skipped screen=" + request.Screen
                + " reason=state-changed " + current);
            return;
        }

        CaptureScreenFrame(request.Screen, state, "steady");
    }

    private void CaptureScreenFrame(string screen, BackgroundSeriesState state, string phase)
    {
        string? directory = CaptureDirectory();
        if (directory == null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
            string effective = FileToken(state.EffectiveSeriesId ?? "ordinary");
            string displayed = FileToken(state.DisplayedCandidateId ?? "none");
            string fileName = _captureSequence.ToString("D3")
                + "-" + phase
                + "-" + screen
                + "-effective-" + effective
                + "-displayed-" + displayed
                + "-active-" + state.Active
                + "-original-" + state.DisplayedCandidateIsOriginal
                + ".png";
            _captureSequence++;
            string path = Path.Combine(directory, fileName);
            ModLog.Info("[SERIES_CAPTURE] requested phase=" + phase + " file=" + path + " " + DescribeState(state));
            ScreenCapture.CaptureScreenshot(path);
        }
        catch (Exception exception)
        {
            ModLog.Error("[SERIES_CAPTURE] failed error=" + exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static string? CaptureDirectory()
    {
        string? directory = Environment.GetEnvironmentVariable("CB_SERIES_CAPTURE_DIR");
        return string.IsNullOrEmpty(directory) ? null : directory;
    }

    private sealed class PendingScreenCapture
    {
        internal string Screen { get; set; } = string.Empty;
        internal string Selection { get; set; } = string.Empty;
        internal float DueAt { get; set; }
    }

    private static string FileToken(string value)
    {
        StringBuilder builder = new();
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            builder.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), character) >= 0 ? '_' : character);
        }

        return builder.ToString();
    }

    private static void ObserveState(
        global::Blasphemous.CustomBackgrounds.CustomBackgrounds product,
        DisplayPosition position,
        string prefix,
        ref string? lastState)
    {
        string selection = DescribeState(product.GetBackgroundSeriesState(position));
        if (!string.Equals(selection, lastState, System.StringComparison.Ordinal))
        {
            string previous = lastState ?? "<initial-ordinary>";
            lastState = selection;
            ModLog.Info("[SERIES_OBSERVED] " + prefix + " " + selection + " | previous=" + previous);
        }
    }

    internal static string DescribeAvailability(IList<BackgroundSeriesEntry> entries)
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

    internal static string DescribeState(BackgroundSeriesState state)
    {
        return "position=" + state.Position
            + " effective=" + (state.EffectiveSeriesId ?? "<ordinary>")
            + " usable=" + state.Usable
            + " active=" + state.Active
            + " displayed=" + (state.DisplayedCandidateId ?? "<none>")
            + " original=" + state.DisplayedCandidateIsOriginal;
    }
}
