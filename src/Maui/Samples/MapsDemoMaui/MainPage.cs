namespace MapsDemo;

/// <summary>The MAUI host of the shared app (src/Shared/Samples/MapsDemo.Shared): one canvas filling the window.</summary>
public class MainPage : DrawnUiBasePage
{
    private readonly MapPage _map = new("DrawnUiMapsDemo/1.0 (+https://drawnui.net)");

    public MainPage()
    {
        ShowLook();
        Look.Changed += () => MainThread.BeginInvokeOnMainThread(ShowLook); // one page for the life of the app
        Content = new Grid // MAUI root wrapper, needed for iOS safe insets
        {

#if IOS && !MACCATALYST

            SafeAreaEdges = UnderTheBars,

#endif

            Children =
            {
                new Canvas
                {
                    BackgroundColor = Look.Now.Page,
                    RenderingMode = RenderingModeType.Accelerated,
                    Gestures = GesturesMode.Enabled,
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    Content = _map,
                },
            },
        };

#if IOS && !MACCATALYST

        SafeAreaEdges = UnderTheBars;
        ShowSafeArea();
        Super.InsetsChanged += (_, _) => MainThread.BeginInvokeOnMainThread(ShowSafeArea);

#endif

    }

#if IOS && !MACCATALYST

    /// <summary>The map runs to the edges of the screen, only the clock keeps its place.</summary>
    private static SafeAreaEdges UnderTheBars => new(
        SafeAreaRegions.None, SafeAreaRegions.Container, SafeAreaRegions.None, SafeAreaRegions.None);

    /// <summary>Tells the map what the corners and the system bars take, again when the phone turns.</summary>
    private void ShowSafeArea()
        => _map.SafeArea = new Thickness(Super.Screen.LeftInset, 0, Super.Screen.RightInset, Super.Screen.BottomInset);

#endif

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
