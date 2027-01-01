using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>Completed media validation result. Bytes exist only for a structurally valid PNG within budget.</summary>
internal sealed class StartupLogoMediaLoadResult
{
    internal StartupLogoMediaLoadResult(
        byte[] bytes,
        PngHeader header,
        StartupLogoAnimationPlan animationPlan,
        string failureReason)
    {
        Bytes = bytes;
        Header = header;
        AnimationPlan = animationPlan;
        FailureReason = failureReason;
    }

    internal byte[] Bytes { get; }

    internal PngHeader Header { get; }

    internal StartupLogoAnimationPlan AnimationPlan { get; }

    internal string FailureReason { get; }

    internal bool Succeeded => FailureReason == null;
}

/// <summary>
/// One bounded read plus pure PNG and Animated geometry validation for the selected candidate. Preparation
/// finishes inline on the main thread before its owner is armed for the first Landing admission. It never
/// touches Unity objects, so texture decoding and Sprite creation remain exclusive to that admission.
/// Cancellation discards any retained bytes.
/// </summary>
internal sealed class StartupLogoMediaPreparation
{
    internal const long MaximumEncodedBytes = 64L * 1024 * 1024;

    private readonly object _gate = new();
    private StartupLogoMediaLoadResult _result;

    internal StartupLogoMediaPreparation(string fullPath, StartupLogoAnimationImport animationImport)
    {
        _result = Prepare(fullPath, animationImport);
    }

    /// <summary>
    /// Takes either a validated byte sequence awaiting main-thread decode or a preparation failure. Since
    /// preparation finishes before construction returns, the first take after construction always succeeds.
    /// </summary>
    internal bool TryTake(out StartupLogoMediaLoadResult result)
    {
        lock (_gate)
        {
            result = _result;
            _result = null;
            return result != null;
        }
    }

    /// <summary>
    /// Produces the inline completion trace only while a completed result exists and its read plus
    /// structural validation succeeded. Failed preparations keep their concrete failure for admission.
    /// </summary>
    internal bool TryGetInlinePreparationSuccessTrace(
        string startupLogoName,
        StartupLogoPreparationAction action,
        out string trace)
    {
        lock (_gate)
        {
            if (_result == null || !_result.Succeeded)
            {
                trace = null;
                return false;
            }

            trace = "[InlinePreparationComplete] Startup logo '" + startupLogoName
                + "' was read and structurally validated during mod initialization (" + action
                + "); main-thread decoding is still pending.";
            return true;
        }
    }

    /// <summary>Ends this attempt and discards any retained bytes and failure result.</summary>
    internal void Cancel()
    {
        lock (_gate)
        {
            _result = null;
        }
    }

    private static StartupLogoMediaLoadResult Prepare(string fullPath, StartupLogoAnimationImport animationImport)
    {
        byte[] loaded = null;
        PngHeader header = null;
        StartupLogoAnimationPlan plan = null;
        string failureReason = null;
        try
        {
            if (ReadBounded(fullPath, out loaded, out failureReason))
            {
                if (!PngStructureValidator.Validate(loaded, out header, out failureReason))
                {
                    loaded = null;
                    header = null;
                }
                else if (animationImport != null
                    && !StartupLogoAnimationPlan.TryCreate(
                        header.Width,
                        header.Height,
                        animationImport,
                        out plan,
                        out failureReason))
                {
                    loaded = null;
                    header = null;
                    failureReason = "the selected Animated spritesheet is not usable: " + failureReason;
                }
            }
        }
        catch (Exception exception)
        {
            loaded = null;
            header = null;
            plan = null;
            failureReason = "the selected PNG file could not be prepared: " + Describe(exception);
        }

        return new StartupLogoMediaLoadResult(loaded, header, plan, failureReason);
    }

    private static bool ReadBounded(string fullPath, out byte[] bytes, out string failureReason)
    {
        bytes = null;
        failureReason = null;
        if (string.IsNullOrEmpty(fullPath))
        {
            failureReason = "the selected PNG file path was unavailable";
            return false;
        }

        try
        {
            using (FileStream stream = new(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long length = stream.Length;
                if (length <= 0)
                {
                    failureReason = "the selected PNG file is empty";
                    return false;
                }

                if (length > MaximumEncodedBytes)
                {
                    failureReason = "the selected PNG file exceeds the encoded size budget";
                    return false;
                }

                byte[] buffer = new byte[(int)length];
                int offset = 0;
                while (offset < buffer.Length)
                {
                    int read = stream.Read(buffer, offset, buffer.Length - offset);
                    if (read <= 0)
                    {
                        break;
                    }

                    offset += read;
                }

                if (offset != buffer.Length || stream.ReadByte() != -1)
                {
                    failureReason = "the selected PNG file changed while it was being read";
                    return false;
                }

                bytes = buffer;
                return true;
            }
        }
        catch (FileNotFoundException)
        {
            failureReason = "the selected PNG file does not exist in the declaring mod's data folder";
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            failureReason = "the selected PNG file does not exist in the declaring mod's data folder";
            return false;
        }
        catch (Exception exception)
        {
            failureReason = "the selected PNG file is not readable: " + Describe(exception);
            return false;
        }
    }

    private static string Describe(Exception exception)
    {
        return exception == null ? "unknown failure" : exception.GetType().Name + ": " + exception.Message;
    }
}
