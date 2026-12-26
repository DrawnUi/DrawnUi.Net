using DrawnUi.Draw;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml;
using DrawnUi.Views;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using SkiaSharp;

namespace PartsStudio;

// Exercise cache lifetime separately from World rendering. A cached shape must
// survive both immediate and delayed reattachment to a different parent.
internal static class CacheCheck
{
    public static async Task Run(Action<string> report, int moves = 20)
    {
        var left = new Grid();
        var right = new Grid();
        var box = new SkiaShape
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            UseCache = SkiaCacheType.GPU,
            BackgroundColor = Colors.Red
        };
        var surface = new DrawnUiElement { Content = box };
        left.Children.Add(surface);
        var root = new Grid();
        root.Children.Add(left);
        root.Children.Add(right);
        var window = new Window { Title = "Parts Studio cache check", Content = root };
        window.AppWindow.Resize(new Windows.Graphics.SizeInt32(420, 320));
        window.Activate();
        try
        {
            await Task.Delay(400);
            for (int i = 0; i < moves; ++i)
            {
                var from = i % 2 == 0 ? left : right;
                var to = i % 2 == 0 ? right : left;
                from.Children.Remove(surface);
                if (i % 3 == 1) await Task.Yield();
                if (i % 3 == 2) await Task.Delay(100);
                to.Children.Add(surface);
                await Task.Delay(180);
                bool blue = i % 2 == 0;
                box.BackgroundColor = blue ? Colors.Blue : Colors.Lime;
                await Task.Delay(100);
                var pixel = new TaskCompletionSource<SKColor>(TaskCreationOptions.RunContinuationsAsynchronously);
                surface.Canvas.TakeScreenShot(image =>
                {
                    using (image)
                    using (var bitmap = SKBitmap.FromImage(image))
                        pixel.TrySetResult(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
                });
                var seen = await pixel.Task.WaitAsync(TimeSpan.FromSeconds(3));
                report($"GPU cache move {i+1}: {seen}");
                if (seen.Red != 0 || seen.Blue != (blue ? 255 : 0) || seen.Green != (blue ? 0 : 255))
                    throw new InvalidOperationException("Unexpected center pixel after reattachment");
            }
        }
        finally { window.Close(); }
    }
}
