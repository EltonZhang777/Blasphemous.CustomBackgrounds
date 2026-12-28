using UnityEngine;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Persistent lightweight main-thread dispatcher. It performs no policy of its own. Each frame in
/// LateUpdate, after Unity has evaluated the native Animators and before rendering, the runtime observes
/// the actual native prompt alpha, including while a live native Landing is disabled and the owned custom
/// layer itself no longer receives Unity callbacks, and advances an already activated Animated presentation.
/// Only destruction, missing targets, activation failure, or teardown release the session. It never admits
/// prepared results or creates textures/sprites; media admission happens only within the first Landing.Start,
/// never from LateUpdate.
/// </summary>
internal sealed class StartupLogoPreparationPump : MonoBehaviour
{
    private StartupLogoRuntime _runtime;

    internal void Configure(StartupLogoRuntime runtime)
    {
        _runtime = runtime;
    }

    private void LateUpdate()
    {
        if (_runtime != null)
        {
            _runtime.PumpFrame();
        }
    }
}
