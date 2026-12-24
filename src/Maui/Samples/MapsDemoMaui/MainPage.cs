namespace MapsDemo;

/// <summary>The MAUI host of the shared app (src/Shared/Samples/MapsDemo.Shared): one canvas filling the window.</summary>
public class MainPage : DrawnUiBasePage
{
    public MainPage()
    {
        BackgroundColor = Look.Now.Page;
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
}
