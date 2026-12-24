namespace MapsDemo;

/// <summary>The MAUI host of the shared app (src/Shared/Samples/MapsDemo.Shared): one canvas filling the window.</summary>
public class MainPage : DrawnUiBasePage
{
    public MainPage()
    {
        ShowLook();
        Look.Changed += () => MainThread.BeginInvokeOnMainThread(ShowLook); // one page for the life of the app
        Content = new Grid // MAUI root wrapper, needed for iOS safe insets
        {
            Children =
            {
                new Canvas
                {
                    BackgroundColor = Look.Now.Page,
                    RenderingMode = RenderingModeType.Accelerated,
                    Gestures = GesturesMode.Enabled,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = new MapPage("DrawnUiMapsDemo/1.0 (+https://drawnui.net)"),
                },
            },
        };
    }

    /// <summary>The page shows around the canvas on a phone: behind the clock and under the cards.</summary>
    private void ShowLook()
    {
        BackgroundColor = Look.Now.Page;

#if IOS && !MACCATALYST

        if (Look.Now.IsNight)
            Super.SetWhiteTextStatusBar();
        else
            Super.SetBlackTextStatusBar();

#endif
    }
}
