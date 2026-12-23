using Blasphemous.ModdingAPI;

namespace Blasphemous.CustomBackgrounds.TestMod;

internal sealed class TestMod : BlasMod
{
    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }
}
