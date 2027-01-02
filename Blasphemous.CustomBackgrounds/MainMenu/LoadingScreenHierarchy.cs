using System;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Resolves the enclosing regular loading-screen container. UIController.loadWidget is only the
/// native background layer and is toggled during ordinary and managed presentation; observing
/// that layer as if it were the screen lifetime would mistake our own layer changes for a hide.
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
