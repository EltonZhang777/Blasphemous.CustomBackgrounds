using UnityEngine;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>
/// Persistent lightweight main-thread dispatcher. It performs no policy of its own. Each frame the runtime
/// observes the native Landing and prompt alpha while active, including the transition after native
/// deactivation when the owned custom layer itself no longer receives Unity Update calls. It also checks
/// coordinator readiness before decoding a completed background validation on this thread.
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
