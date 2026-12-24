using Blasphemous.ModdingAPI.Files;
using System;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Components.Backgrounds;

/// <summary>
/// Custom main menu background object
/// </summary>
public class MainMenuBackground : BaseBackground
{
    /// <inheritdoc/>
    protected override bool ShouldShowPopup => true;

    /// <inheritdoc/>
    public MainMenuBackground(
        FileHandler fileHandler,
        BaseBackgroundInfo backgroundInfo)
        : base(fileHandler, backgroundInfo)
    { }

    /// <inheritdoc/>
    public MainMenuBackground(
        FileHandler fileHandler,
        string backgroundInfoJsonFileLocation)
        : base(fileHandler, backgroundInfoJsonFileLocation)
    { }

    /// <inheritdoc/>
    protected internal override void SetGameObjectLayer()
    {
        Transform targetTransform = GameObject.Find("Game UI/Content/UI_MAINMENU/Menu")?.transform;
        if (targetTransform == null)
        {
            throw new InvalidOperationException("Cannot layer a mod main menu background without the live Menu transform.");
        }

        gameObj.transform.SetParent(targetTransform, false);
        Transform staticBackground = targetTransform.Find("StaticBackground");
        if (staticBackground == null)
        {
            throw new InvalidOperationException("Cannot layer a mod main menu background because the Menu transform has no StaticBackground child.");
        }

        int index = staticBackground.GetSiblingIndex();
        gameObj.transform.SetSiblingIndex(info.blocksVanillaCounterpart
            ? index + 1
            : index - 1);
    }
}
