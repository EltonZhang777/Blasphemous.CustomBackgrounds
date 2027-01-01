namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>Main-thread Unity work permitted by the one-time first-Landing admission.</summary>
internal enum StartupLogoMainThreadWork
{
    None,
    DecodeStatic,
    DecodeAnimated,
}

/// <summary>
/// One-way admission for Unity media construction during the first Landing.Start. The adapter decides when to
/// invoke it: at the Start prefix if the runtime is already initialized, otherwise at that same Start's postfix
/// after inline ModdingAPI initialization. In both cases it runs before any Update or render. Successful
/// admission permits the adapter to decode once and create the complete Sprite set on the main thread. It does
/// not itself report readiness; only a finished decode followed by the coordinator's report can do that. Every
/// later admission attempt, including one after cleanup or disposal, returns None.
/// </summary>
internal sealed class StartupLogoMainThreadAdmission
{
    private bool _boundaryClosed;
    private bool _decodeAdmitted;

    /// <summary>True once the single first-Landing admission opportunity has been consumed or revoked.</summary>
    internal bool IsBoundaryClosed => _boundaryClosed;

    /// <summary>True when this attempt admitted exactly one Static or Animated media construction.</summary>
    internal bool WasDecodeAdmitted => _decodeAdmitted;

    /// <summary>
    /// Consumes the one opportunity within the first Landing.Start. A validated preparation result must already
    /// be available to the main thread without waiting; its bytes are not Unity resources. The returned work
    /// describes what may be decoded and created synchronously before this Start returns to Unity.
    /// </summary>
    internal StartupLogoMainThreadWork AdmitForFirstLanding(
        StartupLogoPreparationAction preparationAction,
        bool validatedReadAvailable)
    {
        if (_boundaryClosed)
        {
            return StartupLogoMainThreadWork.None;
        }

        _boundaryClosed = true;
        if (_decodeAdmitted || !validatedReadAvailable)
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

    /// <summary>Revokes admission when the runtime is disposed or has no preparation to admit.</summary>
    internal void CloseAdmission()
    {
        _boundaryClosed = true;
    }
}
