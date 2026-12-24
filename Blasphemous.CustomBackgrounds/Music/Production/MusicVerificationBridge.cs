using Blasphemous.CustomBackgrounds.Components.Backgrounds;
using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.CustomBackgrounds.Music.Core;
using Blasphemous.ModdingAPI;
using Blasphemous.ModdingAPI.Files;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace Blasphemous.CustomBackgrounds.Music.Production;

internal sealed class MusicVerificationActionResponse
{
    public string RequestId { get; set; }
    public string Action { get; set; }
    public bool Success { get; set; }
    public string Reason { get; set; }
    public string Fixture { get; set; }
    public string BackgroundId { get; set; }
    public MusicCoordinatorSnapshot Coordinator { get; set; }
    public MusicProductionDiagnostics Production { get; set; }
}

// Verification-only companion seam. The main plugin never installs it. Fixtures are ordinary
// BackgroundRegister entries in the companion's own data directory. Their JSON explicitly selects
// a Display position through "fixtureType" (main-menu, loading, death, victory, arcade-intro,
// arcade-loading or arcade-death); omitted preserves legacy main-menu fixtures. Fixture
// registration never emits real display activity: only observed game lifecycle hooks do that.
internal static class MusicVerificationBridge
{
    private const int QueueCapacity = 4096;
    private static readonly object Gate = new object();
    private static readonly Queue<MusicObservation> Observations = new Queue<MusicObservation>();
    private static readonly Dictionary<string, string> Fixtures = new Dictionary<string, string>(StringComparer.Ordinal);
    private static bool _installed;

    internal static void Publish(MusicObservation observation)
    {
        if (observation == null)
        {
            return;
        }

        lock (Gate)
        {
            if (!_installed)
            {
                return;
            }

            if (Observations.Count >= QueueCapacity)
            {
                Observations.Dequeue();
            }

            Observations.Enqueue(observation);
        }
    }

    // Records the normalized real-display boundary before its coordinator effects. These are
    // observations of game lifecycle hooks only; no command can call this method.
    internal static void PublishDisplayBoundary(DisplayActivityDelta delta, string[] activeOrderAfterBoundary)
    {
        if (delta == null || delta.IsEmpty)
        {
            return;
        }

        foreach (string id in delta.BecameActive)
        {
            Publish(new MusicObservation
            {
                Kind = "display_became_active",
                BackgroundId = id,
                Source = "display-bridge",
                Stage = "display",
                State = "active",
                Success = true,
                Reason = delta.Position,
                DisplayPosition = delta.Position,
                DisplayGroup = delta.Group,
                DisplayBecameActive = (string[])delta.BecameActive.Clone(),
                DisplayNoLongerActive = (string[])delta.NoLongerActive.Clone(),
                ActiveBackgroundOrder = (string[])activeOrderAfterBoundary.Clone(),
            });
        }

        foreach (string id in delta.NoLongerActive)
        {
            Publish(new MusicObservation
            {
                Kind = "display_no_longer_active",
                BackgroundId = id,
                Source = "display-bridge",
                Stage = "display",
                State = "inactive",
                Success = true,
                Reason = delta.Position,
                DisplayPosition = delta.Position,
                DisplayGroup = delta.Group,
                DisplayBecameActive = (string[])delta.BecameActive.Clone(),
                DisplayNoLongerActive = (string[])delta.NoLongerActive.Clone(),
                ActiveBackgroundOrder = (string[])activeOrderAfterBoundary.Clone(),
            });
        }
    }

    internal static string[] DrainObservations()
    {
        MusicObservation[] drained;
        lock (Gate)
        {
            drained = Observations.ToArray();
            Observations.Clear();
        }

        string[] serialized = new string[drained.Length];
        for (int i = 0; i < drained.Length; i++)
        {
            serialized[i] = JsonConvert.SerializeObject(drained[i]);
        }

        return serialized;
    }

    internal static void Install(FileHandler companionFileHandler, ModServiceProvider provider)
    {
        if (provider == null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        if (companionFileHandler == null)
        {
            throw new ArgumentNullException(nameof(companionFileHandler));
        }

        lock (Gate)
        {
            if (_installed)
            {
                return;
            }

            _installed = true;
            Observations.Clear();
            Fixtures.Clear();
        }

        GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
        if (runtime == null)
        {
            lock (Gate)
            {
                _installed = false;
            }

            throw new InvalidOperationException("production music runtime is not initialized yet.");
        }

        string dataDirectory = companionFileHandler.GetDataPath();
        string[] paths;
        try
        {
            paths = Directory.GetFiles(dataDirectory, "music_fixture_*.json", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            lock (Gate)
            {
                _installed = false;
                Observations.Clear();
                Fixtures.Clear();
            }

            throw;
        }
        Array.Sort(paths, StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string fileName = Path.GetFileName(path);
            try
            {
                BaseBackground background = CreateCompanionFixture(companionFileHandler, fileName, path);
                if (BackgroundRegister.Exists(background.info.name))
                {
                    throw new InvalidOperationException("fixture name '" + background.info.name + "' is already registered by another background.");
                }

                provider.RegisterBackground(background);
                if (background.musicRegistration == null)
                {
                    throw new InvalidOperationException("fixture registration did not reach the production music runtime.");
                }

                lock (Gate)
                {
                    Fixtures[background.info.name] = background.musicRegistration.BackgroundId;
                }
            }
            catch (Exception ex)
            {
                string reason = "verification fixture '" + fileName + "' was rejected: " + ex.Message;
                ModLog.Error("Background music companion fixture failed: " + reason);
                Publish(new MusicObservation
                {
                    Kind = "fixture_rejected",
                    BackgroundId = "companion/" + fileName,
                    Source = "companion-install",
                    Stage = "fixture",
                    Reason = reason,
                    Success = false,
                    State = "rejected",
                });
            }
        }
    }

    // Companion data explicitly selects a real BackgroundRegister type. Omitted type preserves
    // the original #36 MainMenuBackground fixtures. A fixture is never a bridge activity signal:
    // only the actual game lifecycle hooks can report display became/no-longer-active boundaries.
    private static BaseBackground CreateCompanionFixture(FileHandler fileHandler, string fileName, string fullPath)
    {
        JObject json;
        try
        {
            json = JObject.Parse(File.ReadAllText(fullPath));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("fixture metadata is not readable JSON: " + ex.Message, ex);
        }

        string declared = ReadOptionalFixtureString(json, "fixtureType");
        if (declared == null)
        {
            declared = ReadOptionalFixtureString(json, "displayType");
        }

        string kind = Normalize(declared);
        if (string.IsNullOrEmpty(kind))
        {
            return new MainMenuBackground(fileHandler, fileName);
        }

        switch (kind.Replace("-", string.Empty).Replace("_", string.Empty).Replace(" ", string.Empty))
        {
            case "mainmenu":
                return new MainMenuBackground(fileHandler, fileName);
            case "loading":
                return new LoadingBackground(fileHandler, fileName);
            case "death":
                return new DeathBackground(fileHandler, fileName);
            case "victory":
                return new VictoryBackground(fileHandler, fileName);
            case "arcadeintro":
                return new ArcadeIntroBackground(fileHandler, fileName);
            case "arcadeloading":
                return new ArcadeLoadingBackground(fileHandler, fileName);
            case "arcadedeath":
                return new ArcadeDeathBackground(fileHandler, fileName);
            default:
                throw new InvalidOperationException(
                    "unsupported companion fixtureType '" + declared + "'; expected main-menu, loading, death, victory, arcade-intro, arcade-loading, or arcade-death.");
        }
    }

    private static string ReadOptionalFixtureString(JObject json, string propertyName)
    {
        JToken token;
        if (!json.TryGetValue(propertyName, StringComparison.Ordinal, out token) || token == null || token.Type == JTokenType.Null)
        {
            return null;
        }

        if (token.Type != JTokenType.String)
        {
            throw new InvalidOperationException("companion fixture property '" + propertyName + "' must be a string.");
        }

        return (string)token;
    }

    internal static void Uninstall()
    {
        lock (Gate)
        {
            _installed = false;
            Observations.Clear();
            Fixtures.Clear();
        }
    }

    internal static string ExecuteCommand(string commandJson)
    {
        string requestId = null;
        string action = null;
        try
        {
            JObject request = JObject.Parse((commandJson ?? string.Empty).Trim());
            requestId = ReadString(request, "requestId");
            action = Normalize(ReadString(request, "action"));
            GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
            if (runtime == null)
            {
                return Fail(requestId, action, "production music runtime is not installed.", null, null);
            }

            string fixtureName;
            string backgroundId;
            string resolutionError;
            switch (action)
            {
                case "start":
                    if (!TryResolveFixture(request, out fixtureName, out backgroundId, out resolutionError))
                    {
                        return Fail(requestId, action, resolutionError, fixtureName, null);
                    }

                    string startError;
                    bool started = runtime.TryControlledStart(backgroundId, out startError);
                    return Respond(requestId, action, started, startError, fixtureName, backgroundId, runtime);

                case "stop":
                    if (ReadString(request, "fixture") == null)
                    {
                        string allError;
                        bool allStopped = runtime.TryControlledStop(null, out allError);
                        return Respond(requestId, action, allStopped, allError, null, null, runtime);
                    }

                    if (!TryResolveFixture(request, out fixtureName, out backgroundId, out resolutionError))
                    {
                        return Fail(requestId, action, resolutionError, fixtureName, null);
                    }

                    string stopError;
                    bool stopped = runtime.TryControlledStop(backgroundId, out stopError);
                    return Respond(requestId, action, stopped, stopError, fixtureName, backgroundId, runtime);

                case "replace":
                    if (!TryResolveFixture(request, out fixtureName, out backgroundId, out resolutionError))
                    {
                        return Fail(requestId, action, resolutionError, fixtureName, null);
                    }

                    string replaceError;
                    bool replaced = runtime.TryControlledReplace(backgroundId, out replaceError);
                    return Respond(requestId, action, replaced, replaceError, fixtureName, backgroundId, runtime);

                case "fault":
                    if (ReadString(request, "fixture") != null
                        && !TryResolveFixture(request, out fixtureName, out backgroundId, out resolutionError))
                    {
                        return Fail(requestId, action, resolutionError, fixtureName, null);
                    }

                    TryResolveFixture(request, out fixtureName, out backgroundId, out resolutionError);
                    string kind = Normalize(ReadString(request, "kind"));
                    string injectionError;
                    if (kind == "premature_stop")
                    {
                        injectionError = runtime.TryInjectPrematureStop();
                    }
                    else if (kind == "health_error")
                    {
                        injectionError = runtime.TryInjectHealthError();
                    }
                    else if (kind == "fail_next_start")
                    {
                        injectionError = runtime.ScheduleNextStartFailure(Normalize(ReadString(request, "stage")));
                    }
                    else
                    {
                        injectionError = "unsupported verification fault kind '" + (kind ?? string.Empty)
                            + "'; expected premature_stop, health_error, or fail_next_start.";
                    }

                    return Respond(requestId, action, injectionError == null, injectionError, fixtureName, backgroundId, runtime);

                case "diagnostics":
                    return Respond(requestId, action, true, null, null, null, runtime);

                default:
                    return Fail(requestId, action, "unsupported verification action '" + (action ?? string.Empty) + "'.", null, null);
            }
        }
        catch (Exception ex)
        {
            return Fail(requestId, action, ex.GetType().Name + ": " + ex.Message, null, null);
        }
    }

    private static bool TryResolveFixture(JObject request, out string fixtureName, out string backgroundId, out string error)
    {
        fixtureName = ReadString(request, "fixture");
        backgroundId = null;
        error = null;
        if (string.IsNullOrEmpty(fixtureName))
        {
            error = "a fixture name is required for this action.";
            return false;
        }

        lock (Gate)
        {
            if (!Fixtures.TryGetValue(fixtureName, out backgroundId))
            {
                error = "fixture '" + fixtureName + "' is not registered from the companion data directory.";
                return false;
            }
        }

        return true;
    }

    private static string Respond(
        string requestId,
        string action,
        bool success,
        string reason,
        string fixture,
        string backgroundId,
        GameMusicRuntime runtime)
    {
        return JsonConvert.SerializeObject(new MusicVerificationActionResponse
        {
            RequestId = requestId,
            Action = action,
            Success = success,
            Reason = reason,
            Fixture = fixture,
            BackgroundId = backgroundId,
            Coordinator = runtime.CoordinatorSnapshot(),
            Production = runtime.Diagnostics(),
        });
    }

    private static string Fail(string requestId, string action, string reason, string fixture, string backgroundId)
    {
        GameMusicRuntime runtime = Main.CustomBackgrounds?.Music;
        return JsonConvert.SerializeObject(new MusicVerificationActionResponse
        {
            RequestId = requestId,
            Action = action,
            Success = false,
            Reason = reason,
            Fixture = fixture,
            BackgroundId = backgroundId,
            Coordinator = runtime == null ? null : runtime.CoordinatorSnapshot(),
            Production = runtime == null ? null : runtime.Diagnostics(),
        });
    }

    private static string ReadString(JObject request, string propertyName)
    {
        JToken token;
        if (!request.TryGetValue(propertyName, StringComparison.Ordinal, out token) || token == null)
        {
            return null;
        }

        return token.Type == JTokenType.String ? (string)token : null;
    }

    private static string Normalize(string value)
    {
        return value == null ? null : value.Trim().ToLowerInvariant();
    }
}
