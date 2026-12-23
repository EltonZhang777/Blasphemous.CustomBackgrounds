using Blasphemous.CustomBackgrounds.Components.Animations;
using Blasphemous.CustomBackgrounds.Extensions;
using Blasphemous.CustomBackgrounds.Patches;
using Blasphemous.ModdingAPI;
using Blasphemous.ModdingAPI.Files;
using Framework.Managers;
using Gameplay.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.Components.Backgrounds;

/// <summary>
/// Abstract class of background visual elements.
/// </summary>
public abstract class BaseBackground
{
    /// <summary>
    /// The mod that registered the background.
    /// </summary>
    public string parentModId;

    protected GameObject gameObj;
    protected Vector2 spriteSize;
    protected readonly AnimationInfo animationInfo;
    protected readonly Sprite sprite;
    protected static readonly float UI_WIDTH = 640f;
    protected static readonly float UI_HEIGHT = 360f;
    internal bool isUnlocked = false;
    internal readonly BaseBackgroundInfo info;

    /// <summary>
    /// Whether a pop-up should be shown when unlocking this background
    /// </summary>
    protected abstract bool ShouldShowPopup { get; }

    /// <summary>
    /// Accessor of <see cref="gameObj"/> that auto-initializes it when it's null (newly-initialized GameObj is disabled by default)
    /// </summary>
    protected internal GameObject GameObj
    {
        get
        {
            if (gameObj == null)
            {
                InitializeGameObject();
            }
            return gameObj;
        }
        set
        {
            gameObj = value;
        }
    }
    internal string LocalizedName
    {
        get
        {
            string currentLanguage = Core.Localization.GetCurrentLanguageCode();

            // The language exists and localization string is not null
            if (info.localization.ContainsKey(currentLanguage) && !string.IsNullOrEmpty(info.localization[currentLanguage]))
            {
                return info.localization[currentLanguage];
            }

            // The language doesn't exist
            ModLog.Warn($"Localization string of {currentLanguage} for {info.name} doesn't exist!");
            if (info.localization.ContainsKey("en"))
            {
                // use English if it exists
                return info.localization["en"];
            }
            else if (info.localization.Count > 0)
            {
                // use first language with a non-null localization string if it exists
                return info.localization.Values.First(x => !string.IsNullOrEmpty(x));
            }

            ModLog.Error($"Failed to localize background `{info.name}` to any language!");
            return "#LOC_ERROR";
        }
    }
    internal string ColoredLocalizedName => Main.ColorString(LocalizedName, info.textColor);

    /// <summary>
    /// Basic constructor for custom background object
    /// </summary>
    /// <param name="fileHandler">The registering mod's FileHandler</param>
    /// <param name="backgroundInfo">Deserialized info object</param>
    internal BaseBackground(
        FileHandler fileHandler,
        BaseBackgroundInfo backgroundInfo)
    {
        this.info = backgroundInfo;
        switch (backgroundInfo.spriteType)
        {
            case BaseBackgroundInfo.SpriteType.Static:
                if (!Main.TryImportSprite(fileHandler, info.fileName, backgroundInfo.spriteImportInfo, out sprite))
                {
                    throw new ArgumentException($"Failed loading static background `{backgroundInfo.name}`!");
                }
                spriteSize = sprite.rect.size;
                break;
            case BaseBackgroundInfo.SpriteType.Animated:
                try
                {
                    AnimationImportPlan importPlan = Main.ImportAnimation(
                        fileHandler,
                        info.fileName,
                        backgroundInfo.animationImportInfo,
                        backgroundInfo.name,
                        out animationInfo);
                    spriteSize = new Vector2(importPlan.FrameWidth.Value, importPlan.FrameHeight.Value);
                }
                catch (AnimationImportException exception)
                {
                    ModLog.Error(exception.Message);
                    throw;
                }
                break;
        }

        if (backgroundInfo.acquisitionType == BaseBackgroundInfo.AcquisitionType.OnFlag)
        {
            if (string.IsNullOrEmpty(backgroundInfo.acquisitionFlag))
            {
                throw new ArgumentException($"Failed initializing background `{backgroundInfo.name}`: no flag designated for flag-acquired background!");
            }
            else
            {
                Main.CustomBackgrounds.EventHandler.OnFlagChange += OnFlagChange;
            }
        }
    }

    /// <summary>
    /// Recommended constructor for custom background object. Handles JSON deserialization on its own.
    /// </summary>
    /// <param name="fileHandler">The registering mod's FileHandler</param>
    /// <param name="backgroundInfoJsonFileLocation">JSON file location of `backgroundInfo`</param>
    public BaseBackground(
        FileHandler fileHandler,
        string backgroundInfoJsonFileLocation)
        : this(fileHandler, LoadBackgroundInfo(fileHandler, backgroundInfoJsonFileLocation))
    { }

    private static BaseBackgroundInfo LoadBackgroundInfo(FileHandler fileHandler, string jsonFileLocation)
    {
        if (fileHandler == null || string.IsNullOrEmpty(jsonFileLocation))
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidBackgroundConfiguration,
                null,
                jsonFileLocation,
                null,
                $"Custom background, file `{jsonFileLocation}`: configuration error: the background could not be read as background JSON because no readable configuration file location was supplied; nothing was constructed or registered.");
        }

        string rawJson;
        bool fileFound;
        try
        {
            fileFound = fileHandler.LoadDataAsText(jsonFileLocation, out rawJson);
        }
        catch (Exception exception)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidBackgroundConfiguration,
                null,
                jsonFileLocation,
                null,
                $"Custom background, file `{jsonFileLocation}`: configuration error: the background could not be read as background JSON ({exception.GetType().Name}): {exception.Message}; nothing was constructed or registered.",
                exception);
        }

        if (!fileFound || rawJson == null)
        {
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidBackgroundConfiguration,
                null,
                jsonFileLocation,
                null,
                $"Custom background, file `{jsonFileLocation}`: configuration error: the background could not be read as background JSON because the configuration file is missing or unreadable; nothing was constructed or registered.");
        }

        try
        {
            // Validate the complete document before constructing any DTO. The converter can
            // recover a malformed settings subtree as an unreadable sentinel for contextual
            // diagnostics, but the production loading boundary must never accept an invalid
            // whole document merely because that recovery left the outer reader usable.
            JToken root = JToken.Parse(rawJson);
            if (root == null || root.Type != JTokenType.Object)
            {
                throw new JsonSerializationException(
                    "The background configuration root must be a JSON object describing the background.");
            }

            // Deserialize the original text with the same Json.NET entry point used by the
            // existing public animationImportInfo surface, after validating the whole document.
            BaseBackgroundInfo info = JsonConvert.DeserializeObject<BaseBackgroundInfo>(rawJson);
            if (info == null)
            {
                throw new JsonSerializationException(
                    "The background configuration JSON did not produce a background description.");
            }
            return info;
        }
        catch (JsonException exception)
        {
            string backgroundName = TryExtractBackgroundName(rawJson);
            string subject = string.IsNullOrEmpty(backgroundName)
                ? "Custom background"
                : $"Custom background `{backgroundName}`";
            throw new AnimationImportException(
                AnimationImportFailureKind.InvalidBackgroundConfiguration,
                backgroundName,
                jsonFileLocation,
                null,
                $"{subject}, file `{jsonFileLocation}`: configuration error: the background could not be read as background JSON ({exception.GetType().Name}): {exception.Message} Nothing was constructed or registered.",
                exception);
        }
    }

    private static string TryExtractBackgroundName(string rawJson)
    {
        string backgroundName = null;
        try
        {
            using (JsonTextReader reader = new JsonTextReader(new StringReader(rawJson)))
            {
                bool expectingNameValue = false;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonToken.Comment)
                        continue;

                    if (expectingNameValue)
                    {
                        if (reader.Depth == 1 && reader.TokenType == JsonToken.String)
                            backgroundName = reader.Value as string;
                        expectingNameValue = false;
                    }

                    if (reader.Depth == 1
                        && reader.TokenType == JsonToken.PropertyName
                        && string.Equals(reader.Value as string, "name", StringComparison.Ordinal))
                    {
                        expectingNameValue = true;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Keep only a name read before the syntax failure. Fields after the failure are
            // untrusted and may belong to an unrelated or unfinished part of the document.
        }
        return backgroundName;
    }

    /// <summary>
    /// Initialize the GameObject, then set it to inactive.
    /// </summary>
    internal virtual void InitializeGameObject()
    {
        gameObj = new GameObject($"Background[{info.name}]");
        gameObj.layer = LayerMask.NameToLayer("UI");

        // set RectTransform
        RectTransform rectTransform = gameObj.AddComponent<RectTransform>();
        rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
        rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
        rectTransform.pivot = new Vector2(0.5f, 0.5f);

        // set Image component
        Image image = gameObj.AddComponent<Image>();
        image.raycastTarget = true;
        image.type = Image.Type.Simple;

        // add sprite/animation to Image
        switch (info.spriteType)
        {
            case BaseBackgroundInfo.SpriteType.Static:
                image.sprite = sprite;
                break;
            case BaseBackgroundInfo.SpriteType.Animated:
                ModImageAnimator anim = gameObj.AddComponent<ModImageAnimator>();
                anim.Animation = animationInfo;
                break;
            default:
                throw new NotImplementedException();
        }

        // configure RectTransform to assigned FitType
        switch (info.fitType)
        {
            case BaseBackgroundInfo.FitType.FitScreenRatio:
                image.preserveAspect = false;
                rectTransform.sizeDelta = new Vector2(UI_WIDTH, UI_HEIGHT);
                break;
            case BaseBackgroundInfo.FitType.KeepRatioFillScreen:
                image.preserveAspect = true;
                rectTransform.sizeDelta = (spriteSize.x / spriteSize.y) > (UI_WIDTH / UI_HEIGHT)
                    ? spriteSize / (spriteSize.y / UI_HEIGHT)
                    : spriteSize / (spriteSize.x / UI_WIDTH);
                break;
            case BaseBackgroundInfo.FitType.KeepRatioFitScreen:
                image.preserveAspect = true;
                rectTransform.sizeDelta = (spriteSize.x / spriteSize.y) > (UI_WIDTH / UI_HEIGHT)
                    ? spriteSize / (spriteSize.x / UI_WIDTH)
                    : spriteSize / (spriteSize.y / UI_HEIGHT);
                break;
            case BaseBackgroundInfo.FitType.KeepOriginalResolution:
                image.preserveAspect = true;
                rectTransform.sizeDelta = spriteSize;
                break;
            default:
                throw new NotImplementedException();
        }
        rectTransform.localPosition = Vector3.zero;

        // finalize initialization
        gameObj.SetActive(false);
    }

    /// <summary>
    /// Set background unlocked state. If unlocking from locked state, trigger a pop-up window.
    /// </summary>
    public virtual void SetUnlocked(bool unlocked, bool showPopUp = true)
    {
        if ((isUnlocked == false) && (unlocked == true))
        {
            if (showPopUp && ShouldShowPopup)
                ShowUnlockPopUp();
        }
        isUnlocked = unlocked;
    }

    /// <summary>
    /// Display the pop-up of unlock information
    /// </summary>
    protected internal virtual void ShowUnlockPopUp()
    {
        PatchController.unlockPopupBackgroundName = info.name;
        UIController.instance.ShowUnlockPopup(PatchController.VANILLA_POPUP_ID);
        PatchController.unlockPopupBackgroundName = "";
    }

    /// <summary>
    /// Properly layer the background's GameObject on Blsphemous UI.
    /// </summary>
    protected internal abstract void SetGameObjectLayer();

    /// <summary>
    /// Activate/Deactivate the background object.
    /// </summary>
    protected internal virtual void SetActive(bool active)
    {
        if (active == true)
        {
            GameObj.SetActive(true);
            SetGameObjectLayer();
        }
        else
        {
            gameObj?.SetActive(false);
        }
    }

    /// <summary>
    /// Unlock the background when the corresponding flag is set to true
    /// </summary>
    protected virtual void OnFlagChange(string flagId)
    {
        if (flagId != info.acquisitionFlag)
            return;
        if (Core.Events.GetFlag(flagId) == false)
            return;

        SetUnlocked(true);
    }
}
