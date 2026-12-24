namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Main-thread Unity work permitted by the one-time pre-Landing admission.</summary>
internal enum StartupLogoMainThreadWork
{
    None,
    DecodeStatic,
    DecodeAnimated,
}

/// <summary>
/// One-way admission for Unity media construction. It opens with candidate preparation and closes before the
/// original native Landing.Start body runs, whether or not validated bytes are available at that instant.
/// Successful admission permits the adapter to decode once and create the complete Sprite set on the main
/// thread. It does not itself report readiness; only a finished decode followed by the coordinator's report
/// can do that. Every later admission attempt, including one after cleanup or disposal, returns None.
/// </summary>
internal sealed class StartupLogoMainThreadAdmission
{
    private bool _boundaryClosed;
    private bool _decodeAdmitted;

    /// <summary>True once the single pre-LandingStart admission opportunity has been consumed or revoked.</summary>
    internal bool IsBoundaryClosed => _boundaryClosed;

    /// <summary>True when this attempt admitted exactly one Static or Animated media construction.</summary>
    internal bool WasDecodeAdmitted => _decodeAdmitted;

    /// <summary>
    /// Consumes the one opportunity before the original native Landing.Start body. A validated worker result
    /// must already be available to the main thread without waiting; its bytes are not yet Unity resources.
    /// The returned work describes what may be decoded and created synchronously before returning to native.
    /// </summary>
    internal StartupLogoMainThreadWork AdmitBeforeLandingStart(
        StartupLogoPreparationAction preparationAction,
        bool completedValidatedReadAvailable)
    {
        if (_boundaryClosed)
        {
            return StartupLogoMainThreadWork.None;
        }

        _boundaryClosed = true;
        if (_decodeAdmitted || !completedValidatedReadAvailable)
        {
            return StartupLogoMainThreadWork.None;
        }

        StartupLogoMainThreadWork work;
        switch (preparationAction)
        {
            case StartupLogoPreparationAction.PrepareStatic:
                work = StartupLogoMainThreadWork.DecodeStatic;
                break;
            case StartupLogoPreparationAction.PrepareAnimated:
                work = StartupLogoMainThreadWork.DecodeAnimated;
                break;
            default:
                work = StartupLogoMainThreadWork.None;
                break;
        }

        if (work != StartupLogoMainThreadWork.None)
        {
            _decodeAdmitted = true;
        }

        return work;
    }

    /// <summary>Revokes admission before native start when pending work is abandoned or ownership ends.</summary>
    internal void CloseBeforeLandingStart()
    {
        _boundaryClosed = true;
    }
}
