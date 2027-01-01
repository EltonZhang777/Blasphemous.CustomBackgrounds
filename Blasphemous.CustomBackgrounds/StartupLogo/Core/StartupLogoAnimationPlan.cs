using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>One frame rectangle in a fixed spritesheet, using Unity's bottom-left origin and pixel units.</summary>
public sealed class StartupLogoAnimationFrameRect
{
    internal StartupLogoAnimationFrameRect(int x, int y, int width, int height)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>Left pixel coordinate of the frame in the spritesheet.</summary>
    public int X { get; }

    /// <summary>Bottom pixel coordinate of the frame in the spritesheet.</summary>
    public int Y { get; }

    /// <summary>Frame width in pixels.</summary>
    public int Width { get; }

    /// <summary>Frame height in pixels.</summary>
    public int Height { get; }
}

/// <summary>
/// Pure geometry and timing contract for one Animated startup logo. Frames are equal-sized cells read
/// row-major from the top-left. A sheet must tile exactly, contain at least one frame and stay within
/// <see cref="MaximumFrameCount"/> so a tiny frame size cannot request unbounded Unity Sprite objects.
/// </summary>
public sealed class StartupLogoAnimationPlan
{
    /// <summary>Maximum Unity Sprites created for one startup logo, regardless of decoded sheet size.</summary>
    public const int MaximumFrameCount = 1024;

    private StartupLogoAnimationPlan(
        int sheetWidth,
        int sheetHeight,
        int frameWidth,
        int frameHeight,
        int columns,
        int rows,
        float secondsPerFrame)
    {
        SheetWidth = sheetWidth;
        SheetHeight = sheetHeight;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        Columns = columns;
        Rows = rows;
        FrameCount = columns * rows;
        SecondsPerFrame = secondsPerFrame;
    }

    /// <summary>Decoded spritesheet width in pixels.</summary>
    public int SheetWidth { get; }

    /// <summary>Decoded spritesheet height in pixels.</summary>
    public int SheetHeight { get; }

    /// <summary>Configured width of every frame in pixels.</summary>
    public int FrameWidth { get; }

    /// <summary>Configured height of every frame in pixels.</summary>
    public int FrameHeight { get; }

    /// <summary>Number of complete frame columns.</summary>
    public int Columns { get; }

    /// <summary>Number of complete frame rows.</summary>
    public int Rows { get; }

    /// <summary>Total number of frames to create and play.</summary>
    public int FrameCount { get; }

    /// <summary>Display duration of every frame in seconds.</summary>
    public float SecondsPerFrame { get; }

    /// <summary>
    /// Validates that a decoded sheet tiles into complete configured frames within the Sprite budget.
    /// Invalid shapes and invalid or missing import values produce a reason and no plan.
    /// </summary>
    public static bool TryCreate(
        int sheetWidth,
        int sheetHeight,
        StartupLogoAnimationImport import,
        out StartupLogoAnimationPlan plan,
        out string reason)
    {
        plan = null;
        if (import == null)
        {
            reason = "the Animated import settings were unavailable";
            return false;
        }

        double seconds = import.SecondsPerFrame;
        if (import.Width <= 0
            || import.Height <= 0
            || double.IsNaN(seconds)
            || double.IsInfinity(seconds)
            || seconds <= 0d)
        {
            reason = "animated frame Width and Height must be positive integers and SecondsPerFrame must be positive and finite";
            return false;
        }

        if (sheetWidth <= 0 || sheetHeight <= 0)
        {
            reason = "spritesheet dimensions must be positive";
            return false;
        }

        if (sheetWidth < import.Width
            || sheetHeight < import.Height
            || sheetWidth % import.Width != 0
            || sheetHeight % import.Height != 0)
        {
            reason = $"spritesheet {sheetWidth}x{sheetHeight} cannot be partitioned into complete frames of {import.Width}x{import.Height}; no partial frames are allowed";
            return false;
        }

        int columns = sheetWidth / import.Width;
        int rows = sheetHeight / import.Height;
        long frameCount = (long)columns * rows;
        if (frameCount > MaximumFrameCount)
        {
            reason = $"spritesheet would create {frameCount} frames, exceeding the maximum of {MaximumFrameCount} Unity sprites per startup logo";
            return false;
        }

        plan = new StartupLogoAnimationPlan(
            sheetWidth,
            sheetHeight,
            import.Width,
            import.Height,
            columns,
            rows,
            import.SecondsPerFrame);
        reason = null;
        return true;
    }

    /// <summary>Returns the bottom-left-origin pixel rectangle for a zero-based, top-left, row-major frame index.</summary>
    public StartupLogoAnimationFrameRect GetFrameRect(int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex), frameIndex, "Frame index must name a frame in this plan.");
        }

        int column = frameIndex % Columns;
        int rowFromTop = frameIndex / Columns;
        return new StartupLogoAnimationFrameRect(
            column * FrameWidth,
            SheetHeight - ((rowFromTop + 1) * FrameHeight),
            FrameWidth,
            FrameHeight);
    }
}
