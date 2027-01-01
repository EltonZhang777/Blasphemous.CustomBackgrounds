using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Stable categories for startup logo diagnostics.</summary>
public enum StartupLogoDiagnosticCode
{
    /// <summary>The adapter could not obtain or parse a declaration.</summary>
    InvalidRegistration,
    /// <summary>The candidate identifier was absent, not a string or blank after trimming.</summary>
    MissingOrInvalidName,
    /// <summary>The candidate did not name a usable media file.</summary>
    MissingOrInvalidFileName,
    /// <summary>The sprite mode was absent or was not exactly Static or Animated.</summary>
    MissingOrUnsupportedSpriteType,
    /// <summary>The fit rule was absent or unsupported.</summary>
    MissingOrUnsupportedFitType,
    /// <summary>The static import object was absent or violated the shared import conventions.</summary>
    InvalidSpriteImportInfo,
    /// <summary>The animation import object was absent or invalid for the Animated contract.</summary>
    InvalidAnimationImportInfo,
    /// <summary>A known legacy menu property was present and ignored by the startup page.</summary>
    LegacyMenuFieldIgnored,
    /// <summary>A later declaration attempted to reuse an identifier already owned by the first accepted candidate.</summary>
    DuplicateRegistration,
    /// <summary>The optional player configuration could not be read or parsed.</summary>
    MalformedConfiguration,
    /// <summary>A nonblank player selection did not match an accepted candidate.</summary>
    SelectionUnresolved,
    /// <summary>Legacy code retained for API compatibility; supported Animated candidates no longer emit it.</summary>
    AnimatedNotSupported,
    /// <summary>The selected candidate's media could not be completely decoded and validated.</summary>
    PreparationFailed,
    /// <summary>The selected candidate was not ready at the first native presentation boundary.</summary>
    NotReadyAtFirstLanding,
    /// <summary>The required native Landing structure was missing, unsafe or reported an invalid alpha.</summary>
    UnstableNativeStructure,
    /// <summary>The native page was kept after presenting the custom layer failed.</summary>
    ActivationFailed,
    /// <summary>Cleaning up owned startup logo resources encountered a problem.</summary>
    CleanupFailure,
}

/// <summary>Diagnostic severity. Warnings identify inert metadata, errors explain a native fallback or rejection.</summary>
public enum StartupLogoDiagnosticSeverity
{
    /// <summary>The declaration is usable; the warning describes inert authoring metadata.</summary>
    Warning,
    /// <summary>The candidate or configuration is unusable and explains a rejection or native fallback.</summary>
    Error,
}

/// <summary>
/// A structured, log-ready diagnostic. Messages never contain media bytes or private native state.
/// </summary>
public sealed class StartupLogoDiagnostic
{
    /// <summary>Creates an immutable diagnostic record.</summary>
    public StartupLogoDiagnostic(
        StartupLogoDiagnosticCode code,
        StartupLogoDiagnosticSeverity severity,
        string message,
        string candidateId = null,
        string declaringModId = null)
    {
        Code = code;
        Severity = severity;
        Message = message ?? throw new ArgumentNullException(nameof(message));
        CandidateId = candidateId;
        DeclaringModId = declaringModId;
    }

    /// <summary>Machine-readable category.</summary>
    public StartupLogoDiagnosticCode Code { get; }

    /// <summary>Warning or error.</summary>
    public StartupLogoDiagnosticSeverity Severity { get; }

    /// <summary>Actionable text for authors and players.</summary>
    public string Message { get; }

    /// <summary>Best available identifier, possibly raw when it was invalid.</summary>
    public string CandidateId { get; }

    /// <summary>Identifier of the mod that declared the candidate, when applicable.</summary>
    public string DeclaringModId { get; }
}
