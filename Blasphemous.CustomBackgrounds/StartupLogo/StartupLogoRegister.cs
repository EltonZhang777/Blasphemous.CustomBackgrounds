using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using Blasphemous.ModdingAPI;
using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Dedicated public authoring surface for the Startup Logo Page. It is independent of BackgroundRegister.
/// </summary>
public static class StartupLogoRegister
{
    /// <summary>
    /// Loads a metadata JSON file from the registering mod's data folder and registers its startup logo declaration.
    /// </summary>
    public static StartupLogoRegistrationResult RegisterStartupLogo(
        this ModServiceProvider provider,
        string metadataFileName)
    {
        if (provider == null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        StartupLogoRuntime runtime = StartupLogoRuntime.Instance;
        BlasMod declaringMod = provider.RegisteringMod;
        string declaringModId = declaringMod == null ? null : declaringMod.Id;
        if (declaringMod == null || declaringMod.FileHandler == null)
        {
            return runtime.RejectRegistration(
                metadataFileName,
                "the registering mod or its file handler was unavailable",
                declaringModId);
        }

        if (string.IsNullOrEmpty(metadataFileName))
        {
            return runtime.RejectRegistration(metadataFileName, "the metadata file name was empty", declaringModId);
        }

        string json;
        try
        {
            if (!declaringMod.FileHandler.LoadDataAsText(metadataFileName, out json))
            {
                return runtime.RejectRegistration(
                    metadataFileName,
                    "the metadata file could not be read from the declaring mod's data folder",
                    declaringModId);
            }
        }
        catch (Exception exception)
        {
            return runtime.RejectRegistration(metadataFileName, exception.Message, declaringModId);
        }

        StartupLogoDeclaration declaration;
        string failureReason;
        if (!StartupLogoDeclarationReader.TryRead(json, out declaration, out failureReason))
        {
            return runtime.RejectRegistration(metadataFileName, failureReason, declaringModId);
        }

        return runtime.Register(declaringMod, declaration);
    }

    /// <summary>
    /// Registers a programmatically constructed declaration. Known legacy fields can only be observed through JSON metadata.
    /// </summary>
    public static StartupLogoRegistrationResult RegisterStartupLogo(
        this ModServiceProvider provider,
        StartupLogoDeclaration declaration)
    {
        if (provider == null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        BlasMod declaringMod = provider.RegisteringMod;
        return StartupLogoRuntime.Instance.Register(declaringMod, declaration);
    }
}
