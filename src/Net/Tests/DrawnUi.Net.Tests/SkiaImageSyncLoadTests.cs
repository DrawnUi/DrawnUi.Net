using DrawnUi.Draw;
using DrawnUi.Infrastructure.Xaml;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

[CollectionDefinition("LoadLocalSync", DisableParallelization = true)]
public class LoadLocalSyncCollection
{
}

/// <summary>
/// With SkiaImageManager.LoadLocalAsync off (the MAUI default) a picture from a stream is there as soon as its source is
/// set, also on a thread that takes its continuations one after another, as a main thread does.
/// </summary>
[Collection("LoadLocalSync")]
public class SkiaImageSyncLoadTests
{
    /// <summary>A main thread that is busy: what is posted to it runs only after the current work, so never here.</summary>
    private sealed class BusyMainThread : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
        }
    }

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Red);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Sets the source on a main-like thread; null = it never came back.</summary>
    private static bool? LoadedAtOnce(ImageSource source)
    {
        bool? loaded = null;
        SynchronizationContext? after = null;
        var context = new BusyMainThread();
        var was = SkiaImageManager.LoadLocalAsync;
        SkiaImageManager.LoadLocalAsync = false;
        try
        {
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(context);
                var image = new SkiaImage();
                var success = false;
                image.Success += (_, _) => success = true;
                image.SetImageSource(source);
                after = SynchronizationContext.Current;
                loaded = success;
            })
            {
                IsBackground = true,
            };
            thread.Start();
            thread.Join(5000);
        }
        finally
        {
            SkiaImageManager.LoadLocalAsync = was;
        }

        if (loaded != null)
            Assert.Same(context, after);
        return loaded;
    }

    [Fact]
    public void Stream_is_decoded_at_once()
    {
        var png = Png();
        Assert.True(LoadedAtOnce(new StreamImageSource
        {
            Stream = async _ =>
            {
                await Task.Delay(20); // an app opening its file
                return new MemoryStream(png);
            },
        }));
    }

    [Fact]
    public void Embedded_resource_is_decoded_at_once()
    {
        Assert.True(LoadedAtOnce(FrameworkImageSourceConverter.FromAssembly("Resources/green.png", typeof(SkiaImageSyncLoadTests).Assembly)));
    }
}
