using System;

namespace Blasphemous.CustomBackgrounds.StartupLogo.Core;

/// <summary>
/// Pure animation clock. It receives only elapsed seconds and derives the current frame; it has no alpha,
/// input, native fade, scene, wall-clock, coroutine or Unity dependency. Frame zero is current immediately.
/// Non-positive or non-finite deltas are ignored. Whole elapsed frames are consumed in one call and the
/// remainder is retained, wrapping last-to-first forever until the owner stops playback. Time is accumulated
/// as an exact integer count of binary float units, so even extreme valid float exponents cannot corrupt
/// the frame count or leave a remainder larger than one frame.
/// </summary>
public sealed class StartupLogoAnimationPlayback
{
    private const int LimbCount = 9;
    private readonly uint[] _durationUnits;
    private readonly uint[] _elapsedUnits = new uint[LimbCount];
    private int _currentFrameIndex;

    /// <summary>Creates a running clock positioned on frame zero.</summary>
    public StartupLogoAnimationPlayback(StartupLogoAnimationPlan plan)
    {
        Plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _durationUnits = ToBinaryUnits(Plan.SecondsPerFrame);
        _currentFrameIndex = 0;
    }

    /// <summary>The geometry and per-frame duration used by this clock.</summary>
    public StartupLogoAnimationPlan Plan { get; }

    /// <summary>True from construction until <see cref="Stop"/> is called; advancing never stops it.</summary>
    public bool IsRunning { get; private set; } = true;

    /// <summary>Current zero-based frame, or -1 after playback has been stopped.</summary>
    public int CurrentFrameIndex => IsRunning ? _currentFrameIndex : -1;

    /// <summary>
    /// Advances by an elapsed duration in seconds and returns the resulting frame, or -1 when stopped.
    /// A valid delta that is shorter than the remaining frame time leaves the current frame unchanged.
    /// </summary>
    public int Advance(float elapsedSeconds)
    {
        if (!IsRunning)
        {
            return -1;
        }

        if (float.IsNaN(elapsedSeconds) || float.IsInfinity(elapsedSeconds) || elapsedSeconds <= 0f)
        {
            return _currentFrameIndex;
        }

        uint[] totalUnits = AddToElapsed(ToBinaryUnits(elapsedSeconds));
        int steps = ReduceToRemainderAndCountFrames(totalUnits);
        _currentFrameIndex = (_currentFrameIndex + steps) % Plan.FrameCount;
        return _currentFrameIndex;
    }

    /// <summary>Permanently ends this playback for the current presentation; repeated calls are no-ops.</summary>
    public void Stop()
    {
        IsRunning = false;
        Array.Clear(_elapsedUnits, 0, LimbCount);
        _currentFrameIndex = -1;
    }

    /// <summary>
    /// Converts a positive finite float to the exact integer number of 2^-149 second units it represents.
    /// The largest float fits in the 288-bit accumulator, while the smallest subnormal is exactly one unit.
    /// </summary>
    private static uint[] ToBinaryUnits(float seconds)
    {
        uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(seconds), 0);
        int exponent = (int)((bits >> 23) & 0xffu);
        uint fraction = bits & 0x7fffffu;
        uint mantissa = exponent == 0 ? fraction : fraction | 0x800000u;
        int shift = exponent == 0 ? 0 : exponent - 1;
        uint[] units = new uint[LimbCount];
        int wordIndex = shift >> 5;
        ulong part = (ulong)mantissa << (shift & 31);
        units[wordIndex] = (uint)part;
        units[wordIndex + 1] = (uint)(part >> 32);
        return units;
    }

    private uint[] AddToElapsed(uint[] deltaUnits)
    {
        uint[] total = new uint[LimbCount];
        ulong carry = 0;
        for (int limb = 0; limb < LimbCount; limb++)
        {
            ulong sum = (ulong)_elapsedUnits[limb] + deltaUnits[limb] + carry;
            total[limb] = (uint)sum;
            carry = sum >> 32;
        }

        return total;
    }

    /// <summary>
    /// Binary long division of the exact elapsed units by the exact frame duration. The remainder replaces
    /// <see cref="_elapsedUnits"/> and the quotient is accumulated modulo the plan's frame count.
    /// </summary>
    private int ReduceToRemainderAndCountFrames(uint[] totalUnits)
    {
        Array.Clear(_elapsedUnits, 0, LimbCount);
        int frameOffset = 0;
        int frameCount = Plan.FrameCount;
        for (int bit = (LimbCount * 32) - 1; bit >= 0; bit--)
        {
            uint carry = 0;
            for (int limb = 0; limb < LimbCount; limb++)
            {
                uint nextCarry = _elapsedUnits[limb] >> 31;
                _elapsedUnits[limb] = (_elapsedUnits[limb] << 1) | carry;
                carry = nextCarry;
            }

            _elapsedUnits[0] |= (totalUnits[bit >> 5] >> (bit & 31)) & 1u;
            frameOffset <<= 1;
            if (Compare(_elapsedUnits, _durationUnits) >= 0)
            {
                SubtractInPlace(_elapsedUnits, _durationUnits);
                frameOffset++;
            }

            if (frameOffset >= frameCount)
            {
                frameOffset -= frameCount;
            }
        }

        return frameOffset;
    }

    private static int Compare(uint[] left, uint[] right)
    {
        for (int limb = LimbCount - 1; limb >= 0; limb--)
        {
            if (left[limb] < right[limb])
            {
                return -1;
            }

            if (left[limb] > right[limb])
            {
                return 1;
            }
        }

        return 0;
    }

    private static void SubtractInPlace(uint[] left, uint[] right)
    {
        long borrow = 0;
        for (int limb = 0; limb < LimbCount; limb++)
        {
            long difference = (long)left[limb] - right[limb] - borrow;
            left[limb] = unchecked((uint)difference);
            borrow = difference < 0 ? 1 : 0;
        }
    }
}
