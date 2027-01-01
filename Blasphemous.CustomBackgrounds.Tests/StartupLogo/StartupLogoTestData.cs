using Blasphemous.CustomBackgrounds.StartupLogo.Core;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

internal static class StartupLogoTestData
{
    internal static StartupLogoDeclaration Static(string name = "Hero", string fileName = "hero.png")
    {
        return new StartupLogoDeclaration
        {
            Name = name,
            FileName = fileName,
            SpriteType = "Static",
            FitType = "KeepRatioFitScreen",
            SpriteImportInfo = new StartupLogoSpriteImportDeclaration { IsPresent = true },
        };
    }

    internal static StartupLogoDeclaration Animated(string name = "Spinner", string fileName = "spinner.png")
    {
        return new StartupLogoDeclaration
        {
            Name = name,
            FileName = fileName,
            SpriteType = "Animated",
            FitType = "KeepOriginalResolution",
            AnimationImportInfo = new StartupLogoAnimationImportDeclaration
            {
                IsPresent = true,
                Width = 32,
                Height = 32,
                SecondsPerFrame = 0.1,
            },
        };
    }

    internal static StartupLogoCoordinator ReadyCoordinator(string selection, out StartupLogoRegistrationResult registration)
    {
        StartupLogoCoordinator coordinator = new();
        coordinator.LoadSelection(StartupLogoSelection.FromConfiguration(selection));
        registration = coordinator.Register(Static(), "author.mod");
        coordinator.BeginPreparation();
        coordinator.ReportPreparationSucceeded();
        return coordinator;
    }

    internal static StartupLogoNativeObservation Native(float alpha = 0.4f)
    {
        return new StartupLogoNativeObservation { IsUsable = true, PressAKeyAlpha = alpha };
    }
}
