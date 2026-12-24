using UnityEngine;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Persistent lightweight main-thread dispatcher. It performs no policy of its own. Each frame while a
/// custom presentation is owned, the runtime observes the actual native prompt alpha, including while a
/// live native Landing is disabled and the owned custom layer itself no longer receives Unity Update calls,
/// and advances an already activated Animated presentation. Only destruction, missing targets, activation
/// failure, or teardown release the session. It never admits background results or creates textures/sprites;
/// media admission happens before the native Landing.Start body, never from Update.
/// </summary>
internal sealed class StartupLogoPreparationPump : MonoBehaviour
{
    private StartupLogoRuntime _runtime;

    internal void Configure(StartupLogoRuntime runtime)
    {
        _runtime = runtime;
    }

    private void Update()
    {
        if (_runtime != null)
        {
            _runtime.PumpFrame();
        }
    }
}
