using Microsoft.UI.Windowing;

namespace DrawnUi.Draw
{
    public partial class Super
    {
        /// <summary>
        /// <see cref="SetFullscreen"/> for the app's window: the full-screen presenter, then the window's own presenter
        /// back (its size, place and resize settings). A change made outside the app is reported too.
        /// </summary>
        internal static void AttachFullscreen(Microsoft.UI.Xaml.Window window)
        {
            if (window?.AppWindow == null)
                return;

            AttachFullscreen(window.AppWindow, window.DispatcherQueue);
            window.Closed += (_, _) => FullscreenHost = null;
        }

        internal static void AttachFullscreen(AppWindow appWindow, Microsoft.UI.Dispatching.DispatcherQueue dispatcher)
        {
            AppWindowPresenter windowed = null;
            void Report() => ReportFullscreen(appWindow.Presenter?.Kind == AppWindowPresenterKind.FullScreen);

            FullscreenHost = on => dispatcher.TryEnqueue(() =>
            {
                var full = appWindow.Presenter?.Kind == AppWindowPresenterKind.FullScreen;
                if (on && !full)
                {
                    windowed = appWindow.Presenter;
                    appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                }
                else if (!on && full)
                {
                    if (windowed != null)
                        appWindow.SetPresenter(windowed);
                    else
                        appWindow.SetPresenter(AppWindowPresenterKind.Default);
                }
                Report();
            });

            appWindow.Changed += (_, e) =>
            {
                if (e.DidPresenterChange)
                    Report();
            };
        }
    }
}
