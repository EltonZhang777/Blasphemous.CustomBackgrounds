using BepInEx.Logging;
using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.CustomBackgrounds.Music.Production;
using Blasphemous.ModdingAPI;
using Newtonsoft.Json.Linq;
using System;
using System.IO;

namespace Blasphemous.CustomBackgrounds.TestMod;

internal sealed class TestMod : BlasMod
{
    private readonly ManualLogSource _log = Logger.CreateLogSource(ModInfo.ModId);
    private ModServiceProvider? _provider;
    private bool _installed;
    private string? _lastInstallError;
    private string? _lastCommandRaw;

    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }

    protected override void OnRegisterServices(ModServiceProvider provider)
    {
        _provider = provider;
        TryInstall();
    }

    protected override void OnUpdate()
    {
        TryInstall();
        if (!_installed)
        {
            return;
        }

        DrainObservations();
        PollCommand();
        DrainObservations();
    }

    protected override void OnDispose()
    {
        if (_installed)
        {
            MusicVerificationBridge.Uninstall();
            _installed = false;
        }
    }

    private void TryInstall()
    {
        if (_installed || _provider == null)
        {
            return;
        }

        try
        {
            MusicVerificationBridge.Install(FileHandler, _provider);
            _installed = true;
            _lastInstallError = null;
        }
        catch (Exception ex)
        {
            string error = ex.GetType().Name + ": " + ex.Message;
            if (!string.Equals(error, _lastInstallError, StringComparison.Ordinal))
            {
                _lastInstallError = error;
                _log.LogWarning("MUSIC_VERIFICATION_INSTALL_ERROR " + error);
            }
        }
    }

    private void DrainObservations()
    {
        foreach (string observation in MusicVerificationBridge.DrainObservations())
        {
            _log.LogInfo("MUSIC_OBSERVATION " + observation);
        }
    }

    private void PollCommand()
    {
        string path = Path.Combine(FileHandler.GetDataPath(), "music-verification-command.json");
        if (!File.Exists(path))
        {
            return;
        }

        string raw;
        try
        {
            raw = File.ReadAllText(path).Trim();
            if (raw.Length == 0 || string.Equals(raw, _lastCommandRaw, StringComparison.Ordinal))
            {
                return;
            }

            // Ignore a partially-written file until its complete JSON can be parsed.
            JObject.Parse(raw);
        }
        catch (IOException)
        {
            return;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return;
        }

        _lastCommandRaw = raw;
        string response = MusicVerificationBridge.ExecuteCommand(raw);
        _log.LogInfo("MUSIC_VERIFICATION_ACTION " + response);
    }
}
