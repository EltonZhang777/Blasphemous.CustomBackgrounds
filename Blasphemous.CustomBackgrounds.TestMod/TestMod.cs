using Blasphemous.CustomBackgrounds.StartupLogo;
using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Blasphemous.ModdingAPI;

namespace Blasphemous.CustomBackgrounds.TestMod;

/// <summary>
/// Registers real static and Animated verification assets through the public author API. Background completion
/// timing is deliberately not controlled: valid-but-not-ready has no delayed fixture or production hook. Its
/// readiness rules are deterministic xUnit coverage only; the companion does not claim to observe that timing case.
/// </summary>
internal sealed class TestMod : BlasMod
{
    private static readonly string[] ProbeMetadataFiles =
    {
        "static-transparent.json",
        "static-partial-alpha.json",
        "static-letterbox-fit-screen.json",
        "static-letterbox-keep-fit.json",
        "static-letterbox-keep-fill.json",
        "static-letterbox-original.json",
        "static-missing.json",
        "static-corrupt.json",
        "static-bad-crc.json",
        "static-decoder-reject.json",
        "static-decoder-false.json",
        "static-decoder-invalid-zlib-header.json",
        "animated-cycle.json",
        "animated-original-resolution.json",
        "animated-keep-ratio-fill.json",
        "animated-fit-screen-ratio.json",
        "animated-partial-alpha.json",
        "animated-corrupt.json",
        "animated-incomplete.json",
        "animated-zero-frames.json",
        "animated-invalid-duration.json",
    };

    internal string ProbeScenario { get; } = ReadScenario();

    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }

    protected override void OnRegisterServices(ModServiceProvider provider)
    {
        foreach (string metadataFile in ProbeMetadataFiles)
        {
            LogRegistration(metadataFile, provider.RegisterStartupLogo(metadataFile));
        }
    }

    private void LogRegistration(string metadataFile, StartupLogoRegistrationResult result)
    {
        string owner = result.Metadata == null ? "(none)" : result.Metadata.Name;
        ModLog.Info(
            "[StartupLogoProbe] event=REGISTRATION scenario=" + ProbeScenario
            + " file=" + metadataFile + " accepted=" + result.Accepted + " owner=" + owner
            + " diagnostics=" + result.Diagnostics.Count,
            this);
        foreach (StartupLogoDiagnostic diagnostic in result.Diagnostics)
        {
            ModLog.Info(
                "[StartupLogoProbe] event=AUTHOR_DIAGNOSTIC scenario=" + ProbeScenario
                + " code=" + diagnostic.Code + " candidate=" + (diagnostic.CandidateId ?? "(none)")
                + " declaringMod=" + (diagnostic.DeclaringModId ?? "(none)")
                + " severity=" + diagnostic.Severity + " message=" + diagnostic.Message,
                this);
        }
    }

    private static string ReadScenario()
    {
        string configured = System.Environment.GetEnvironmentVariable("STARTUP_LOGO_PROBE_SCENARIO");
        return configured == null || configured.Trim().Length == 0 ? "unspecified" : configured.Trim();
    }
}
