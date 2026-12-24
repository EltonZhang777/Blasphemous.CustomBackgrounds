using Blasphemous.CustomBackgrounds.Gif;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// UNPROVEN DEVELOPMENT / MEASUREMENT CEILINGS for the #48 single-frame GIF tracer.
/// These are deliberately not production limits and must not be described as approved
/// release budgets. The bounded-allocation and approved-limit work replaces the single
/// <see cref="CreateDevelopmentLimits"/> seam; there is no runtime feature flag or second decoder.
/// </summary>
internal static class GifImportCeilings
{
    // Chosen only so development fixtures cannot request unbounded canvas/decode storage.
    // Final values and complete caller-copy accounting are explicitly owned by #51/#52.
    private const int UnapprovedDevelopmentMaxCanvasWidth = 4096;
    private const int UnapprovedDevelopmentMaxCanvasHeight = 4096;
    private const int UnapprovedDevelopmentMaxFrameCount = 1;
    private const long UnapprovedDevelopmentMaxEncodedInputBytes = 16L * 1024L * 1024L;
    private const long UnapprovedDevelopmentMaxDecodedMemoryBytes = 128L * 1024L * 1024L;

    internal static GifDecodeLimits CreateDevelopmentLimits()
    {
        return new GifDecodeLimits(
            UnapprovedDevelopmentMaxCanvasWidth,
            UnapprovedDevelopmentMaxCanvasHeight,
            UnapprovedDevelopmentMaxFrameCount,
            UnapprovedDevelopmentMaxEncodedInputBytes,
            UnapprovedDevelopmentMaxDecodedMemoryBytes);
    }
}
