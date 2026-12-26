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
                kept = await Run(navigation, RenderingModeType.Accelerated) + await Run(navigation, RenderingModeType.Default)
                    + await Move(navigation, RenderingModeType.Accelerated) + await Move(navigation, RenderingModeType.Default);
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
            X = -3000,
            Y = 0,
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

    /// <summary>A canvas moved between two parents keeps drawing. Returns how many moves left it without a picture.</summary>
    static async Task<int> Move(NavigationPage navigation, RenderingModeType mode)
    {
        var box = new SkiaShape
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            BackgroundColor = Colors.Red,
            UseCache = mode == RenderingModeType.Default ? SkiaCacheType.Image : SkiaCacheType.GPU,
        };
        var canvas = new DrawnUi.Views.Canvas
        {
            RenderingMode = mode,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = box,
        };
        var left = new Grid();
        var right = new Grid();
        Grid.SetColumn(right, 1);
        left.Children.Add(canvas);
        await navigation.PushAsync(new ContentPage
        {
            Content = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(),
                    new ColumnDefinition(),
                },
                Children =
                {
                    left,
                    right,
                },
            },
        }, false);
        await Task.Delay(700);

        var events = new List<string>();
        if ((canvas.CanvasView as View)?.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement panel)
        {
            panel.Loaded += (_, _) => events.Add($"Loaded({panel.IsLoaded})");
            panel.Unloaded += (_, _) => events.Add($"Unloaded({panel.IsLoaded})");
        }

        var frames = 0;
        canvas.WasDrawn += (_, _) => frames++;
        var failed = 0;
        for (var i = 0; i < 12; i++)
        {
            events.Clear();
            var from = i % 2 == 0 ? left : right;
            var to = i % 2 == 0 ? right : left;
            from.Children.Remove(canvas);
            if (i % 3 == 1)
                await Task.Yield();
            if (i % 3 == 2)
                await Task.Delay(100);
            to.Children.Add(canvas);
            await Task.Delay(300);

            frames = 0;
            var color = i % 2 == 0 ? Colors.Lime : Colors.Blue;
            box.BackgroundColor = color;
            await Task.Delay(200);
            var drawn = frames;
            var picture = new TaskCompletionSource<SkiaSharp.SKColor>();
            canvas.TakeScreenShot(image =>
            {
                using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
                picture.TrySetResult(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
            });
            await Task.WhenAny(picture.Task, Task.Delay(1000));
            var seen = picture.Task.IsCompletedSuccessfully ? picture.Task.Result : default;
            var ok = drawn > 0 && seen.Green == (byte)(color.Green * 255) && seen.Blue == (byte)(color.Blue * 255) && seen.Red == 0;
            if (!ok)
                failed++;

            Console.WriteLine($"{mode} move {i}: frames {drawn}, pixel {seen}, {string.Join(" ", events)} {(ok ? "ok" : "FAILED")}");
        }

        await navigation.PopAsync(false);
        Console.WriteLine($"{mode}: {failed} moves without a picture");
        return failed;
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}
