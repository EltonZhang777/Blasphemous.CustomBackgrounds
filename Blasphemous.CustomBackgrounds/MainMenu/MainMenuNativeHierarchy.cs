using System;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Resolves the original main-menu background layers relative to the Transform that owns
/// NewMainMenu. The component lives on UI_MAINMENU; both original layers are children of its
/// direct "Menu" child, not children of the component's own Transform.
/// </summary>
internal static class MainMenuNativeHierarchy
{
    internal const string MenuChildName = "Menu";
    internal const string StaticBackgroundName = "StaticBackground";
    internal const string AnimatedBackgroundRootName = "AnimatedBackgroundRoot";

    /// <summary>
    /// Resolves both original layers before changing either one. Lookup failures and native
    /// activation failures propagate so callers cannot mistake a partial restore for success.
    /// </summary>
    internal static void SetBackgroundLayersActive<TNode>(
        TNode menuOwner,
        Func<TNode, string, TNode> findDirectChild,
        Action<TNode, bool> setActive,
        bool active)
        where TNode : class
    {
        if (menuOwner == null)
        {
            throw new ArgumentNullException(nameof(menuOwner));
        }

        if (findDirectChild == null)
        {
            throw new ArgumentNullException(nameof(findDirectChild));
        }

        if (setActive == null)
        {
            throw new ArgumentNullException(nameof(setActive));
        }

        TNode menu = FindRequired(
            menuOwner,
            findDirectChild,
            MenuChildName,
            MenuChildName);
        TNode staticBackground = FindRequired(
            menu,
            findDirectChild,
            StaticBackgroundName,
            $"{MenuChildName}/{StaticBackgroundName}");
        TNode animatedBackgroundRoot = FindRequired(
            menu,
            findDirectChild,
            AnimatedBackgroundRootName,
            $"{MenuChildName}/{AnimatedBackgroundRootName}");

        setActive(staticBackground, active);
        setActive(animatedBackgroundRoot, active);
    }

    private static TNode FindRequired<TNode>(
        TNode parent,
        Func<TNode, string, TNode> findDirectChild,
        string childName,
        string relativePath)
        where TNode : class
    {
        TNode child = findDirectChild(parent, childName);
        if (child == null)
        {
            throw new InvalidOperationException(
                $"The native main menu (NewMainMenu) is missing its '{relativePath}' child beneath its own Transform.");
        }

        return child;
    }
}
