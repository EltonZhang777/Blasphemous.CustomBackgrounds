using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// A concrete, author-facing animated background import failure.
/// </summary>
public sealed class AnimationImportException : Exception
{
    /// <summary>
    /// The category of the import failure.
    /// </summary>
    public AnimationImportFailureKind FailureKind { get; }

    /// <summary>
    /// The affected background name when it is known.
    /// </summary>
    public string BackgroundName { get; }

    /// <summary>
    /// The affected source file name.
    /// </summary>
    public string FileName { get; }

    /// <summary>
    /// The concrete configuration setting involved, when applicable.
    /// </summary>
    public string SettingName { get; }

    /// <summary>
    /// Creates an import failure with its structured diagnostic context.
    /// </summary>
    public AnimationImportException(
        AnimationImportFailureKind failureKind,
        string backgroundName,
        string fileName,
        string settingName,
        string message)
        : this(failureKind, backgroundName, fileName, settingName, message, null)
    { }

    /// <summary>
    /// Creates an import failure with its structured diagnostic context and underlying cause.
    /// </summary>
    public AnimationImportException(
        AnimationImportFailureKind failureKind,
        string backgroundName,
        string fileName,
        string settingName,
        string message,
        Exception innerException)
        : base(message, innerException)
    {
        FailureKind = failureKind;
        BackgroundName = backgroundName;
        FileName = fileName;
        SettingName = settingName;
    }
}
