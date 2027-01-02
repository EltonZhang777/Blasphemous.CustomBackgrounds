using Blasphemous.ModdingAPI;

namespace Blasphemous.CustomBackgrounds.TestMod;

internal sealed class TestMod : BlasMod
{
    private readonly MainMenuSeriesObserver _seriesObserver = new();
    private readonly SeriesApiControls _apiControls = new();
    private readonly SeriesScenarioControls _scenarioControls = new();

    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }

    protected override void OnRegisterServices(ModServiceProvider provider)
    {
        MainMenuSeriesFixtures.Register(provider, FileHandler);
    }

    protected override void OnUpdate()
    {
        _apiControls.Poll();
        _scenarioControls.Poll();
        _seriesObserver.Observe();
    }
}
