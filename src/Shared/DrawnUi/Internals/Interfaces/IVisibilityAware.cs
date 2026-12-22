namespace DrawnUi.Draw;

public interface IVisibilityAware
{
    /// <summary>
    /// This can sometimes be omitted, 
    /// </summary>
    void OnAppearing();

    /// <summary>
    /// This event can sometimes be called without prior OnAppearing
    /// </summary>
    void OnAppeared();

    void OnDisappeared();

    void OnDisappearing();

    /// <summary>
    /// Called once each time the view leaves its navigation stack for good: a popped page, a closed modal, popup
    /// or toast. Comes after the exit animation and before the view is disposed; also for a popped page kept
    /// alive (preserved), which is not disposed. Never for a view that is only covered or for a tab switch:
    /// those get <see cref="OnDisappeared"/>. Release what the view holds outside itself (camera, streams,
    /// subscriptions) here; pause and resume on <see cref="OnDisappeared"/> / <see cref="OnAppeared"/>.
    /// </summary>
    void OnRemoved() { }
}

public static class VisibilityAwareExtensions
{
    /// <summary>
    /// Sends <see cref="IVisibilityAware.OnRemoved"/> to the view when it implements it.
    /// An exception in the handler is logged and does not stop the navigation.
    /// </summary>
    public static void SendOnRemoved(this SkiaControl view)
    {
        if (view is IVisibilityAware aware)
        {
            try
            {
                aware.OnRemoved();
            }
            catch (Exception e)
            {
                Super.Log(e);
            }
        }
    }
}