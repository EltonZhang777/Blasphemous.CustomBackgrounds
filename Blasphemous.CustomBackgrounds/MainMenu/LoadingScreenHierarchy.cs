using System;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Resolves the regular loading-screen container that hosts both the native background Image and
/// mod loading layers. This must stay active while a mod layer is shown, so native suppression
/// targets only its Image. Concealing or destroying the container itself still ends the appearance.
/// </summary>
internal static class LoadingScreenHierarchy
{
    internal const string ControllerRelativePath = "Content/UI_LOADING";
    internal const string ScenePath = "Game UI/Content/UI_LOADING";

    internal static TNode ResolveContainer<TNode>(
        Func<string, TNode> findUnderController,
        Func<string, TNode> findInScene)
        where TNode : class
    {
        if (findUnderController == null)
        {
            throw new ArgumentNullException(nameof(findUnderController));
        }

        if (findInScene == null)
        {
            throw new ArgumentNullException(nameof(findInScene));
        }

        return findUnderController(ControllerRelativePath)
            ?? findInScene(ScenePath);
    }
}
