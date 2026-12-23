using System;
using UnityEngine;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Describes an ordered sprite animation together with the frame timing and repetition consumed by the shared frame clock.
/// </summary>
public class AnimationInfo
{
    private readonly float _secondsPerFrame;
    private readonly bool _hasRepresentableSecondsPerFrame;

    /// <summary>
    /// Sprites in display order.
    /// </summary>
    public Sprite[] Sprites { get; }

    /// <summary>
    /// Uniform interval in seconds between frames when this animation has one positive finite float interval.
    /// Reading this on an animation with variable per-frame delays or a uniform delay that cannot be represented
    /// as a positive finite float throws <see cref="InvalidOperationException"/>.
    /// Read <see cref="Schedule"/> for per-frame delays.
    /// </summary>
    public float SecondsPerFrame
    {
        get
        {
            if (!_hasRepresentableSecondsPerFrame)
                throw new InvalidOperationException("This animation has no single positive finite float interval to expose through SecondsPerFrame; read Schedule for its per-frame delays.");

            return _secondsPerFrame;
        }
    }

    /// <summary>
    /// Ordered per-frame delays consumed by the shared frame clock.
    /// </summary>
    internal FrameSchedule Schedule { get; }

    /// <summary>
    /// Repetition rule consumed by the shared frame clock.
    /// </summary>
    internal FrameRepetition Repetition { get; }

    /// <summary>
    /// Creates a uniformly timed animation that repeats indefinitely at the same interval for every frame.
    /// </summary>
    /// <param name="sprites">Sprites in display order.</param>
    /// <param name="secondsPerFrame">Uniform display interval in seconds for every frame.</param>
    public AnimationInfo(Sprite[] sprites, float secondsPerFrame)
    {
        Sprites = Main.Validate(sprites, x => x != null && x.Length > 0);
        _secondsPerFrame = Main.Validate(secondsPerFrame, x => x > 0);
        _hasRepresentableSecondsPerFrame = true;
        Schedule = FrameSchedule.Uniform(Sprites.Length, _secondsPerFrame);
        Repetition = FrameRepetition.Infinite;
    }

    /// <summary>
    /// Creates an animation from an ordered per-frame schedule and an explicit repetition rule.
    /// </summary>
    /// <param name="sprites">Sprites in display order; one sprite for each delay in <paramref name="schedule"/>.</param>
    /// <param name="schedule">Ordered per-frame delays.</param>
    /// <param name="repetition">Repetition rule for the schedule.</param>
    internal AnimationInfo(Sprite[] sprites, FrameSchedule schedule, FrameRepetition repetition)
    {
        Sprites = Main.Validate(sprites, x => x != null && x.Length > 0);
        Schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        Repetition = repetition ?? throw new ArgumentNullException(nameof(repetition));

        if (Schedule.FrameCount != Sprites.Length)
            throw new ArgumentException($"The frame schedule has {Schedule.FrameCount} delays but {Sprites.Length} sprites were supplied.", nameof(schedule));

        double firstDelay = Schedule.GetDelaySeconds(0);
        bool isUniform = true;
        for (int i = 1; i < Schedule.FrameCount; i++)
        {
            if (Schedule.GetDelaySeconds(i) != firstDelay)
            {
                isUniform = false;
                break;
            }
        }

        _hasRepresentableSecondsPerFrame = false;
        _secondsPerFrame = 0f;
        if (!isUniform)
            return;

        float scalar = (float)firstDelay;
        if (scalar > 0f && !float.IsInfinity(scalar) && !float.IsNaN(scalar))
        {
            _secondsPerFrame = scalar;
            _hasRepresentableSecondsPerFrame = true;
        }
    }
}
