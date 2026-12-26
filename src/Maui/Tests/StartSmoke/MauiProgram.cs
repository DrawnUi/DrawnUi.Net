using DrawnUi.Draw;
using DrawnUi.Views;

namespace StartSmoke;

public static class MauiProgram
{
    /// <summary>
    /// Keep UseDrawnUi() empty: an app without settings is what this project checks.
    /// </summary>
    public static MauiApp CreateMauiApp() => MauiApp.CreateBuilder()
        .UseMauiApp<App>()
        .UseDrawnUi()
        .Build();
}

public class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState) => new(new ContentPage
    {
        Content = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaLabel("UseDrawnUi() without settings")
            {
                FontSize = 24,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
            },
        },
    });
}
