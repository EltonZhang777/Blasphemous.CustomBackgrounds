using System;

namespace Blasphemous.CustomBackgrounds.MainMenu;

/// <summary>
/// Keeps the native main menu's public <c>bgIndex</c> field at the real ordinary original
/// selection while a managed mod/series presentation is on screen. The private native draw method
/// indexes its sprite table through that field, so drawing a managed original candidate temporarily
/// borrows the field and always restores the ordinary value, including when the native draw throws.
/// This class is BCL-only so the index and failure contract can be tested without Unity.
/// </summary>
internal sealed class NativeBackgroundIndexGuard
{
    private const int OriginalBackgroundCount = 4;

    private int _ordinaryIndex;
    private bool _initialized;
    private bool _drawing;

    internal bool IsInitialized => _initialized;

    internal bool IsDrawing => _drawing;

    internal int OrdinaryIndex
    {
        get
        {
            RequireInitialized();
            return _ordinaryIndex;
        }
    }

    /// <summary>
    /// Records the ordinary original index held by the native menu at Awake or after an
    /// authoritative native operation. Only the four legal original slots are accepted; transient
    /// legacy selector sentinels such as -1 or 4 must never become the ordinary baseline.
    /// </summary>
    internal void RecordOrdinaryFromNative(int nativeIndex)
    {
        if (_drawing)
        {
            throw new InvalidOperationException("The native ordinary index cannot change during a managed candidate draw.");
        }

        if (nativeIndex < 0 || nativeIndex >= OriginalBackgroundCount)
        {
            throw new ArgumentOutOfRangeException(nameof(nativeIndex));
        }

        _ordinaryIndex = nativeIndex;
        _initialized = true;
    }

    /// <summary>Records a manual ordinary original selection made through the extended selector.</summary>
    internal void RecordOrdinaryChoice(int ordinaryIndex)
    {
        if (ordinaryIndex < 0 || ordinaryIndex >= OriginalBackgroundCount)
        {
            throw new ArgumentOutOfRangeException(nameof(ordinaryIndex));
        }

        RecordOrdinaryFromNative(ordinaryIndex);
    }

    /// <summary>Writes the restored ordinary original index for a managed mod presentation.</summary>
    internal void EnsureOrdinary(Action<int> assignNativeIndex)
    {
        RequireInitialized();
        if (assignNativeIndex == null)
        {
            throw new ArgumentNullException(nameof(assignNativeIndex));
        }

        if (_drawing)
        {
            throw new InvalidOperationException("The native ordinary index cannot change during a managed candidate draw.");
        }

        assignNativeIndex(_ordinaryIndex);
    }

    /// <summary>
    /// Lends the native field to the private original-sprite draw, then restores the ordinary
    /// index even if that draw or its caller fails. A failed restore is never hidden by the draw
    /// exception; callers receive the failure that prevented the normal state from returning.
    /// </summary>
    internal void DrawOriginalCandidate(
        int candidateOriginalIndex,
        Action<int> assignNativeIndex,
        Action drawNative)
    {
        RequireInitialized();
        if (assignNativeIndex == null)
        {
            throw new ArgumentNullException(nameof(assignNativeIndex));
        }

        if (drawNative == null)
        {
            throw new ArgumentNullException(nameof(drawNative));
        }

        if (candidateOriginalIndex < 0 || candidateOriginalIndex >= OriginalBackgroundCount)
        {
            throw new ArgumentOutOfRangeException(nameof(candidateOriginalIndex));
        }

        if (_drawing)
        {
            throw new InvalidOperationException("A managed candidate draw is already using the native ordinary index.");
        }

        _drawing = true;
        try
        {
            assignNativeIndex(candidateOriginalIndex);
            try
            {
                drawNative();
            }
            finally
            {
                assignNativeIndex(_ordinaryIndex);
            }
        }
        finally
        {
            _drawing = false;
        }
    }

    private void RequireInitialized()
    {
        if (!_initialized)
        {
            throw new InvalidOperationException("The native ordinary background index has not been recorded yet.");
        }
    }

}
