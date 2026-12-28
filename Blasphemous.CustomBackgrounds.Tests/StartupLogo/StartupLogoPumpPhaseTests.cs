using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.Reflection;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests.StartupLogo;

public sealed class StartupLogoPumpPhaseTests
{
    [Fact]
    public void PersistentPump_UsesLateUpdateOnly_SoItObservesAfterNativeAnimatorEvaluation()
    {
        Assembly production = typeof(StartupLogoCoordinator).Assembly;
        Type pump = production.GetType(
            "Blasphemous.CustomBackgrounds.StartupLogo.StartupLogoPreparationPump",
            throwOnError: false);

        Assert.NotNull(pump);
        const BindingFlags declaredInstance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        MethodInfo lateUpdate = pump!.GetMethod("LateUpdate", declaredInstance, null, Type.EmptyTypes, null);

        Assert.NotNull(lateUpdate);
        Assert.Equal(pump, lateUpdate!.DeclaringType);
        Assert.False(lateUpdate.IsStatic);
        // Pre-Animator Update reads the previous evaluated CanvasGroup alpha and reintroduces a one-frame lag.
        Assert.Null(pump.GetMethod("Update", declaredInstance, null, Type.EmptyTypes, null));
    }
}
