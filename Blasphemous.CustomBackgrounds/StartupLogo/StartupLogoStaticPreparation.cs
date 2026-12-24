using Blasphemous.CustomBackgrounds.StartupLogo.Core;
using System;
using System.IO;
using System.Threading;

namespace Blasphemous.CustomBackgrounds.StartupLogo;

/// <summary>Completed background validation result. Bytes exist only for a structurally valid PNG within budget.</summary>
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
/// One bounded background read plus pure PNG and Animated geometry validation for the selected candidate.
/// This worker never touches Unity objects. Its result crosses to the main thread through the lock, and
/// cancellation discards any retained bytes. The background thread never keeps the process alive.
/// </summary>
internal sealed class StartupLogoMediaPreparation
{
    internal const long MaximumEncodedBytes = 64L * 1024 * 1024;

    private readonly object _gate = new();
    private readonly StartupLogoAnimationImport _animationImport;
    private byte[] _bytes;
    private PngHeader _header;
    private StartupLogoAnimationPlan _animationPlan;
    private string _failureReason;
    private bool _completed;
    private bool _cancelled;

    internal StartupLogoMediaPreparation(string fullPath, StartupLogoAnimationImport animationImport)
    {
        _animationImport = animationImport;
        Thread worker = new(() => Run(fullPath));
        worker.IsBackground = true;
        worker.Name = "StartupLogoMediaPreparation";
        worker.Start();
    }

    /// <summary>Takes either a validated byte sequence awaiting main-thread decode or a worker failure.</summary>
    internal bool TryTake(out StartupLogoMediaLoadResult result)
    {
        lock (_gate)
        {
            if (_cancelled || !_completed)
            {
                result = null;
                return false;
            }

            result = new StartupLogoMediaLoadResult(_bytes, _header, _animationPlan, _failureReason);
            _bytes = null;
            _header = null;
            _animationPlan = null;
            _failureReason = null;
            _completed = false;
            return true;
        }
    }

    /// <summary>Ends this attempt without waiting for the background thread. Late completion is discarded.</summary>
    internal void Cancel()
    {
        lock (_gate)
        {
            _cancelled = true;
            _completed = false;
            _bytes = null;
            _header = null;
            _animationPlan = null;
            _failureReason = null;
        }
    }

    private void Run(string fullPath)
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
                else if (_animationImport != null
                    && !StartupLogoAnimationPlan.TryCreate(
                        header.Width,
                        header.Height,
                        _animationImport,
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
            failureReason = "the selected PNG file could not be prepared in the background: " + Describe(exception);
        }

        lock (_gate)
        {
            if (_cancelled)
            {
                return;
            }

            _bytes = loaded;
            _header = header;
            _animationPlan = plan;
            _failureReason = failureReason;
            _completed = true;
        }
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
