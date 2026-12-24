using System;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Deterministic frame scheduler shared by fixed-grid spritesheets and variable-delay animations.
/// The clock owns advancement, looping, and completion; it consumes caller-supplied monotonic time
/// and never reads a system clock or depends on Unity types.
/// </summary>
internal sealed class FrameClock
{
    private readonly FrameSchedule _schedule;
    private readonly FrameRepetition _repetition;
    private int _frameIndex;
    private int _finishedPasses;
    private double _dueTimeSeconds;
    private bool _hasStarted;
    private bool _isActive;
    private bool _completed;

    /// <summary>
    /// Creates an inactive clock for a frame schedule and repetition rule.
    /// </summary>
    /// <param name="schedule">Ordered per-frame delays.</param>
    /// <param name="repetition">Whether and how often the schedule repeats.</param>
    public FrameClock(FrameSchedule schedule, FrameRepetition repetition)
    {
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _repetition = repetition ?? throw new ArgumentNullException(nameof(repetition));
    }

    /// <summary>
    /// The schedule consumed by this clock.
    /// </summary>
    public FrameSchedule Schedule => _schedule;

    /// <summary>
    /// The repetition rule consumed by this clock.
    /// </summary>
    public FrameRepetition Repetition => _repetition;

    /// <summary>
    /// Whether the clock is currently active.
    /// </summary>
    public bool IsActive => _isActive;

    /// <summary>
    /// Whether a finite animation has completed and is holding its final frame.
    /// </summary>
    public bool Completed => _completed;

    /// <summary>
    /// Zero-based index of the currently displayed frame.
    /// </summary>
    public int FrameIndex => _frameIndex;

    /// <summary>
    /// A snapshot of the current frame index and completion state.
    /// </summary>
    public FrameClockResult Current => new FrameClockResult(_frameIndex, _completed);

    /// <summary>
    /// Activates the clock. A first activation starts at frame zero and schedules its next advance
    /// from <paramref name="time"/> plus frame zero's delay. Reactivating an infinite animation,
    /// or an interim repetition whose completion rules are pending, retains its frame and due time;
    /// every activation of a finite animation starts a fresh run at frame zero with its full
    /// repetition budget. Activating an already active clock changes nothing.
    /// </summary>
    /// <param name="time">Current monotonic time in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> is not finite, or the derived deadline
    /// cannot be represented strictly after it. The clock state is unchanged.</exception>
    public FrameClockResult Activate(double time)
    {
        EnsureFiniteTime(time);
        if (_isActive)
            return Current;

        if ((_repetition.IsInfinite || _repetition.CompletionRulesPending) && _hasStarted)
        {
            _isActive = true;
            return Current;
        }

        StartRun(time);
        return Current;
    }

    /// <summary>
    /// Deactivates the clock. The frame index and due time are retained for a later activation.
    /// </summary>
    public void Deactivate()
    {
        _isActive = false;
    }

    /// <summary>
    /// Performs one rendered update at the given monotonic time. When active and due, the clock
    /// advances at most once and schedules the next advance from <paramref name="time"/> plus the
    /// newly displayed frame's delay. A repetition with completion rules pending is previewed
    /// endlessly without ever becoming completed; this is an interim policy until those rules
    /// are defined. Inactive and completed clocks do not advance.
    /// </summary>
    /// <param name="time">Current monotonic time in seconds.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> is not finite, or a required next deadline
    /// cannot be represented strictly after it. The clock state is unchanged.</exception>
    public FrameClockResult Update(double time)
    {
        EnsureFiniteTime(time);
        if (!_isActive || _completed || time < _dueTimeSeconds)
            return Current;

        int lastFrameIndex = _schedule.FrameCount - 1;
        if (_frameIndex < lastFrameIndex)
        {
            int nextFrameIndex = _frameIndex + 1;
            double nextDeadline = ComputeDeadline(time, _schedule.GetDelaySeconds(nextFrameIndex));
            _frameIndex = nextFrameIndex;
            _dueTimeSeconds = nextDeadline;
            return Current;
        }

        if (_repetition.IsInfinite || _repetition.CompletionRulesPending)
        {
            double nextDeadline = ComputeDeadline(time, _schedule.GetDelaySeconds(0));
            _frameIndex = 0;
            _dueTimeSeconds = nextDeadline;
            return Current;
        }

        if (_finishedPasses + 1 < _repetition.PassCount)
        {
            double nextDeadline = ComputeDeadline(time, _schedule.GetDelaySeconds(0));
            _finishedPasses++;
            _frameIndex = 0;
            _dueTimeSeconds = nextDeadline;
            return Current;
        }

        _completed = true;
        return Current;
    }

    private void StartRun(double time)
    {
        double firstDeadline = ComputeDeadline(time, _schedule.GetDelaySeconds(0));
        _isActive = true;
        _hasStarted = true;
        _frameIndex = 0;
        _finishedPasses = 0;
        _completed = false;
        _dueTimeSeconds = firstDeadline;
    }

    private static double ComputeDeadline(double time, double frameDelaySeconds)
    {
        double deadline = time + frameDelaySeconds;
        if (double.IsNaN(deadline) || double.IsInfinity(deadline) || deadline <= time)
            throw new ArgumentOutOfRangeException(nameof(time), time, "The next frame deadline cannot be represented strictly after the supplied monotonic time.");

        return deadline;
    }

    private static void EnsureFiniteTime(double time)
    {
        if (double.IsNaN(time) || double.IsInfinity(time))
            throw new ArgumentOutOfRangeException(nameof(time), time, "Monotonic time must be a finite number of seconds.");
    }
}
