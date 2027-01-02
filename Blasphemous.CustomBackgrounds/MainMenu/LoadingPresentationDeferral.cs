using System;

namespace Blasphemous.CustomBackgrounds.MainMenu;

internal enum LoadingPresentationCompletion
{
    Skipped,
    Presented,
    Fallback
}

/// <summary>
/// Defers series presentation until the native ShowLoad body has made the loading container
/// active. Loading layers are attached through active-scene lookup, so drawing in the prefix
/// would falsely consume the armed lifetime before the native method can expose the hierarchy.
/// </summary>
internal sealed class LoadingPresentationDeferral
{
    private bool _awaitingNativeShow;

    internal bool IsAwaitingNativeShow => _awaitingNativeShow;

    internal void BeginShow()
    {
        _awaitingNativeShow = true;
    }

    internal LoadingPresentationCompletion CompleteAfterNativeShow(
        Func<bool> present,
        Action fallback,
        Action<Exception> onPresentException,
        Action<Exception> onFallbackException)
    {
        if (!_awaitingNativeShow)
        {
            return LoadingPresentationCompletion.Skipped;
        }

        _awaitingNativeShow = false;
        bool presented;
        try
        {
            presented = present();
        }
        catch (Exception exception)
        {
            onPresentException(exception);
            presented = false;
        }

        if (presented)
        {
            return LoadingPresentationCompletion.Presented;
        }

        try
        {
            fallback();
        }
        catch (Exception exception)
        {
            onFallbackException(exception);
        }

        return LoadingPresentationCompletion.Fallback;
    }

    internal void Cancel()
    {
        _awaitingNativeShow = false;
    }
}
