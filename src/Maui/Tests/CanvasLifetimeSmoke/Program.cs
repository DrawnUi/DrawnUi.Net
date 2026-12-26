using DrawnUi.Draw;

namespace CanvasLifetimeSmoke;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<SmokeApp>();
        builder.UseDrawnUi(new());
        return builder.Build();
    }
}

public class SmokeApp : Application
{
    private bool _started;

    protected override Window CreateWindow(IActivationState state)
    {
        var navigation = new NavigationPage(new ContentPage());

        navigation.Loaded += async (_, _) =>
        {
            if (_started)
                return;

            _started = true;
            var kept = 1;
            try
            {
                kept = await Run(navigation, RenderingModeType.Accelerated) + await Run(navigation, RenderingModeType.Default);
            }
            catch (Exception e)
            {
                Console.WriteLine(e);
            }
            Console.WriteLine(kept == 0 ? "PASS" : "FAIL");
            Environment.Exit(kept == 0 ? 0 : 1);
        };

        return new Window(navigation)
        {
            Title = "CanvasLifetimeSmoke",
            Width = 500,
            Height = 400,
        };
    }

    static async Task<int> Run(NavigationPage navigation, RenderingModeType mode)
    {
        var canvases = new List<WeakReference<object>>();
        for (var i = 0; i < 4; i++)
            canvases.Add(await OpenAndClose(navigation, mode));

        for (var i = 0; i < 8; i++)
        {
            Collect();
            await Task.Delay(100);
        }

        var kept = canvases.Count(x => x.TryGetTarget(out _));
        Console.WriteLine($"{mode}: {kept} of {canvases.Count} closed canvases still in memory");
        return kept;
    }

    static async Task<WeakReference<object>> OpenAndClose(NavigationPage navigation, RenderingModeType mode)
    {
        var canvas = new DrawnUi.Views.Canvas
        {
            RenderingMode = mode,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaLabel("page"),
        };
        var page = new ContentPage
        {
            Content = canvas,
        };
        await navigation.PushAsync(page, false);
        await Task.Delay(500);

        // a GC while the page is open: the window's objects lose their .NET wrappers when nobody keeps them
        Collect();
        await Task.Delay(100);

        var weak = new WeakReference<object>(canvas);
        await navigation.PopAsync(false);
        page.Content = null;
        canvas.Handler?.DisconnectHandler();
        canvas.Dispose();
        await Task.Delay(300);
        return weak;
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
