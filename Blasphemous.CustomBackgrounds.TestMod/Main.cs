using BepInEx;

namespace Blasphemous.CustomBackgrounds.TestMod;

[BepInPlugin(ModInfo.ModId, ModInfo.ModName, ModInfo.ModVersion)]
[BepInDependency("Blasphemous.ModdingAPI", "3.0.1")]
internal sealed class Main : BaseUnityPlugin
{
    private TestMod? _mod;

    private void Start()
    {
        _mod = new TestMod();
        Logger.LogInfo($"[{ModInfo.ModId}] STARTUP_READY");
        UnityEngine.GameObject probeObject = new("StartupLogoStaticProbe");
        UnityEngine.Object.DontDestroyOnLoad(probeObject);
        StartupLogoStaticProbe probe = probeObject.AddComponent<StartupLogoStaticProbe>();
        probe.Initialize(_mod.ProbeScenario);
    }
}
