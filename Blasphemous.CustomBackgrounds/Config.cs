using Newtonsoft.Json.Linq;

namespace Blasphemous.CustomBackgrounds;

/// <summary>
/// Master config for CustomBackgrounds mod
/// </summary>
public class Config
{
    /// <summary>
    /// Global automatic fade duration in seconds. Parsed tolerantly from the configured token;
    /// the runtime defaults missing or invalid values to 0.5.
    /// </summary>
    public JToken fadeDuration;

    /// <summary>
    /// Player-defined background series entries. Kept as a raw token so one malformed entry
    /// cannot prevent the rest of the configuration from loading.
    /// </summary>
    public JToken series;

    /// <summary>
    /// Configured non-menu selections, keyed by <c>loading</c>, <c>death</c>, <c>victory</c>,
    /// <c>arcadeIntro</c>, <c>arcadeLoading</c> and <c>arcadeDeath</c>.
    /// </summary>
    public JToken selections;
}
