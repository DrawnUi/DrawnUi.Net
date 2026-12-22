using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A source set from an image handler (a preload's completion, another image's Success) shows in the first frame
/// drawn after it was set: a cached picture is taken at once, no empty frame. Same check as DrawnUI for Rust da6a7c3
/// and React's browser:handler-source.
/// </summary>
[Collection("Multithreaded")]
public class HandlerSourceTests
{
    static bool Shows(HeadlessCanvasHost host) => host.NonBackgroundFraction(Colors.Black) > 0.05;

    [Fact]
    public async Task SourceSetAfterAPreload_ShowsInTheNextFrame()
    {
        using var server = new ImageLoadCancelTests.SlowServer(50);
        var url = $"{server.Root}pre-{Guid.NewGuid():N}.png";
        using var host = new HeadlessCanvasHost(200, 200, 1f, Colors.Black);
        SkiaImage image;
        host.Canvas.Content = new SkiaImage { WidthRequest = 100, HeightRequest = 100, Aspect = TransformAspect.Fill }.Assign(out image);
        host.AdvanceFrames(3);
        Assert.False(Shows(host));
        try
        {
            await SkiaImageManager.Instance.PreloadImage(new UriImageSource { Uri = new Uri(url) });
            image.Source = new UriImageSource { Uri = new Uri(url) }; // the app's "preload done" handler

            host.RenderFrame(16);
            Assert.True(Shows(host), "the preloaded picture did not show in the first frame after its source was set");
        }
        finally
        {
            SkiaImageManager.Instance.RemoveFromCache(url);
        }
    }

    [Fact]
    public async Task SourceSetFromAnotherImagesSuccess_ShowsInTheNextFrame()
    {
        using var server = new ImageLoadCancelTests.SlowServer(50);
        var url = $"{server.Root}ok-{Guid.NewGuid():N}.png";
        using var host = new HeadlessCanvasHost(200, 200, 1f, Colors.Black);
        SkiaImage first, second;
        host.Canvas.Content = new SkiaLayer
        {
            Children = new List<SkiaControl>
            {
                new SkiaImage { WidthRequest = 10, HeightRequest = 10, Aspect = TransformAspect.Fill }.Assign(out first),
                new SkiaImage { WidthRequest = 100, HeightRequest = 100, Aspect = TransformAspect.Fill, Margin = new Thickness(60) }.Assign(out second),
            }
        };
        host.AdvanceFrames(3);

        var setAt = -1;
        var frame = 0;
        first.Success += (_, _) =>
        {
            if (setAt < 0)
            {
                setAt = frame;
                second.Source = new UriImageSource { Uri = new Uri(url) }; // the picture the first one just loaded
            }
        };
        try
        {
            first.Source = new UriImageSource { Uri = new Uri(url) };
            for (; frame < 200 && setAt < 0; frame++)
            {
                host.RenderFrame(16);
                await Task.Delay(5);
            }
            Assert.True(setAt >= 0, "the first image never loaded");

            // the handler ran between frames (a load completes off the frame): the next frame must show it
            host.RenderFrame(16);
            using var image = host.Snapshot();
            using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
            var center = bitmap.GetPixel(110, 110);
            Assert.True(center.Red > 200 && center.Green > 100, $"second image not shown in the next frame: {center}");
        }
        finally
        {
            SkiaImageManager.Instance.RemoveFromCache(url);
        }
    }
}
