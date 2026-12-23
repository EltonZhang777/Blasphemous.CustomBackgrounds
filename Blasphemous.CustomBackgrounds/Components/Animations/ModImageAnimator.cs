using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Unity UI adapter that forwards activation transitions, scaled game time, and rendered updates
/// to the shared frame clock and presents the sprite it selects.
/// </summary>
[RequireComponent(typeof(Image))]
public class ModImageAnimator : MonoBehaviour
{
    private FrameAnimationPresenter _presenter;
    private Func<double> _monotonicTime;
    private Action<Sprite> _spriteSink;
    internal Image image;

    private FrameAnimationPresenter Presenter => _presenter ?? (_presenter = new FrameAnimationPresenter());

    private double NowSeconds => _monotonicTime != null ? _monotonicTime() : ReadUnityTime();

    /// <summary>
    /// The animation assigned to this animator. Legacy uniformly timed animations repeat indefinitely.
    /// </summary>
    public AnimationInfo Animation
    {
        get => Presenter.Animation;
        set => Present(Presenter.Assign(value, NowSeconds));
    }

    private void Awake()
    {
        image = GetComponent<Image>();
    }

    private void OnEnable()
    {
        ActivateAnimation();
    }

    private void OnDisable()
    {
        DeactivateAnimation();
    }

    private void Update()
    {
        UpdateAnimation();
    }

    internal void ActivateAnimation()
    {
        Present(Presenter.Activate(NowSeconds));
    }

    internal void UpdateAnimation()
    {
        Present(Presenter.Update(NowSeconds));
    }

    internal void DeactivateAnimation()
    {
        Presenter.Deactivate();
    }

    /// <summary>
    /// Replaces Unity's native time and sprite presentation for deterministic, non-native adapter tests.
    /// Production instances never call this seam and continue to use <see cref="Time.time"/> and the image.
    /// </summary>
    internal void InitializeForTests(Func<double> monotonicTime, Action<Sprite> presentSprite)
    {
        _presenter = new FrameAnimationPresenter();
        _monotonicTime = monotonicTime ?? throw new ArgumentNullException(nameof(monotonicTime));
        _spriteSink = presentSprite ?? throw new ArgumentNullException(nameof(presentSprite));
    }

    private void Present(Sprite sprite)
    {
        if (ReferenceEquals(sprite, null))
            return;

        if (_spriteSink != null)
        {
            _spriteSink(sprite);
            return;
        }

        PresentToImage(sprite);
    }

    // Unity engine calls stay out-of-line so the injected non-native test seam never JITs them.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private double ReadUnityTime()
    {
        return Time.time;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PresentToImage(Sprite sprite)
    {
        if (image != null)
            image.sprite = sprite;
    }
}
