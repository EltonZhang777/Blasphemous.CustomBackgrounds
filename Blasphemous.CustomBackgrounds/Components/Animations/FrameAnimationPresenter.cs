using System;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// The testable presentation decision of the Unity animator. It owns the frame clock for one
/// assigned <see cref="AnimationInfo"/>, receives activation transitions and monotonic time,
/// and tells the renderer which sprite to display. It never reads a clock or touches Unity objects.
/// </summary>
internal sealed class FrameAnimationPresenter
{
    private FrameClock _clock;
    private AnimationInfo _animation;
    private bool _isActive;

    /// <summary>
    /// The assigned animation, or null when none is assigned.
    /// </summary>
    public AnimationInfo Animation => _animation;

    /// <summary>
    /// Whether the presenter is currently active.
    /// </summary>
    public bool IsActive => _isActive;

    /// <summary>
    /// Zero-based index of the frame currently selected by the clock, or zero when no animation is assigned.
    /// </summary>
    public int FrameIndex => _clock == null ? 0 : _clock.FrameIndex;

    /// <summary>
    /// Whether the assigned finite animation has completed. Always false when no animation is assigned.
    /// </summary>
    public bool Completed => _clock != null && _clock.Completed;

    /// <summary>
    /// The sprite currently selected by the clock, or null when no animation is assigned.
    /// </summary>
    public Sprite CurrentSprite => _animation == null || _clock == null ? null : _animation.Sprites[_clock.FrameIndex];

    /// <summary>
    /// Assigns an animation with the same meaning the animator's legacy property assignment always had:
    /// frame zero is selected immediately and, when the presenter is active, its next advance is
    /// scheduled from <paramref name="timeSeconds"/> plus frame zero's delay. Passing null clears the
    /// assigned animation without changing the activation state and presents no sprite.
    /// </summary>
    /// <param name="animation">Animation to present, or null to clear.</param>
    /// <param name="timeSeconds">Current monotonic time in seconds.</param>
    /// <returns>The frame-zero sprite to present immediately, or null when clearing.</returns>
    public Sprite Assign(AnimationInfo animation, double timeSeconds)
    {
        if (animation == null)
        {
            _animation = null;
            _clock = null;
            return null;
        }

        FrameClock clock = new FrameClock(animation.Schedule, animation.Repetition);
        if (_isActive)
            clock.Activate(timeSeconds);

        _animation = animation;
        _clock = clock;
        return _animation.Sprites[clock.FrameIndex];
    }

    /// <summary>
    /// Records activation of the animator. When an animation is assigned, returns the sprite to show
    /// immediately: frame zero for a first activation or a fresh finite run, or the retained frame for
    /// an infinite animation that has already started. Returns null when no animation is assigned.
    /// </summary>
    /// <param name="timeSeconds">Current monotonic time in seconds.</param>
    public Sprite Activate(double timeSeconds)
    {
        if (_clock == null)
        {
            _isActive = true;
            return null;
        }

        _clock.Activate(timeSeconds);
        _isActive = true;
        return CurrentSprite;
    }

    /// <summary>
    /// Records deactivation of the animator. The clock retains its frame and due time while inactive.
    /// </summary>
    public void Deactivate()
    {
        _isActive = false;
        if (_clock != null)
            _clock.Deactivate();
    }

    /// <summary>
    /// Performs one rendered update at <paramref name="timeSeconds"/> using the explicit monotonic time.
    /// </summary>
    /// <param name="timeSeconds">Current monotonic time in seconds.</param>
    /// <returns>The newly displayed sprite when the frame advanced; otherwise null.</returns>
    public Sprite Update(double timeSeconds)
    {
        if (_clock == null)
            return null;

        int previousFrameIndex = _clock.FrameIndex;
        _clock.Update(timeSeconds);
        if (_clock.FrameIndex == previousFrameIndex)
            return null;

        return _animation.Sprites[_clock.FrameIndex];
    }
}
