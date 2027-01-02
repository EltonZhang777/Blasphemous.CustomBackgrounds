using Blasphemous.CustomBackgrounds.MainMenu;
using System;
using Xunit;

namespace Blasphemous.CustomBackgrounds.Tests;

public sealed class LoadingPresentationDeferralTests
{
    private static Exception Unexpected(string message) => new InvalidOperationException(message);

    [Fact]
    public void Begin_show_defers_presentation_and_fallback_until_after_native_show()
    {
        LoadingPresentationDeferral deferral = new();
        int presented = 0;
        int fellBack = 0;

        deferral.BeginShow();

        Assert.True(deferral.IsAwaitingNativeShow);
        Assert.Equal(0, presented);
        Assert.Equal(0, fellBack);

        LoadingPresentationCompletion completion = deferral.CompleteAfterNativeShow(
            () =>
            {
                presented++;
                return true;
            },
            () => fellBack++,
            _ => throw Unexpected("Unexpected presentation error."),
            _ => throw Unexpected("Unexpected fallback error."));

        Assert.Equal(LoadingPresentationCompletion.Presented, completion);
        Assert.Equal(1, presented);
        Assert.Equal(0, fellBack);
    }

    [Fact]
    public void Presentation_failure_installs_fallback_and_never_requeues_the_failed_arm()
    {
        LoadingPresentationDeferral deferral = new();
        int fallbacks = 0;
        deferral.BeginShow();

        LoadingPresentationCompletion first = deferral.CompleteAfterNativeShow(
            () => throw new InvalidOperationException("container was not active"),
            () => fallbacks++,
            _ => { },
            _ => throw Unexpected("Unexpected fallback error."));
        LoadingPresentationCompletion second = deferral.CompleteAfterNativeShow(
            () => throw Unexpected("A failed presentation must not be retried automatically."),
            () => fallbacks++,
            _ => throw Unexpected("No second presentation error expected."),
            _ => throw Unexpected("Unexpected fallback error."));

        Assert.Equal(LoadingPresentationCompletion.Fallback, first);
        Assert.Equal(LoadingPresentationCompletion.Skipped, second);
        Assert.Equal(1, fallbacks);
    }

    [Fact]
    public void Unavailable_presentation_installs_ordinary_fallback_once()
    {
        LoadingPresentationDeferral deferral = new();
        int fallbacks = 0;
        deferral.BeginShow();

        LoadingPresentationCompletion completion = deferral.CompleteAfterNativeShow(
            () => false,
            () => fallbacks++,
            _ => throw Unexpected("Unexpected presentation error."),
            _ => throw Unexpected("Unexpected fallback error."));

        Assert.Equal(LoadingPresentationCompletion.Fallback, completion);
        Assert.Equal(1, fallbacks);
    }

    [Fact]
    public void Hiding_or_destroying_the_screen_cancels_a_pending_native_show()
    {
        LoadingPresentationDeferral deferral = new();
        deferral.BeginShow();
        deferral.Cancel();

        LoadingPresentationCompletion completion = deferral.CompleteAfterNativeShow(
            () => throw Unexpected("A cancelled show must not present."),
            () => throw Unexpected("A cancelled show must not repaint."),
            _ => throw Unexpected("Unexpected presentation error."),
            _ => throw Unexpected("Unexpected fallback error."));

        Assert.Equal(LoadingPresentationCompletion.Skipped, completion);
        Assert.False(deferral.IsAwaitingNativeShow);
    }

    [Fact]
    public void Completion_without_begin_is_skipped()
    {
        LoadingPresentationDeferral deferral = new();

        LoadingPresentationCompletion completion = deferral.CompleteAfterNativeShow(
            () => throw Unexpected("An unarmed show must not present."),
            () => throw Unexpected("An unarmed show must not repaint."),
            _ => throw Unexpected("Unexpected presentation error."),
            _ => throw Unexpected("Unexpected fallback error."));

        Assert.Equal(LoadingPresentationCompletion.Skipped, completion);
    }
}
