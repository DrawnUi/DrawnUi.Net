using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DrawnUi.Draw;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.HostInputTests;
using static DrawnUi.Wpf.Tests.UiThread;

namespace DrawnUi.Wpf.Tests;

/// <summary>Windows and GPU surfaces of the WPF host.</summary>
public class HostWindowTests
{
    /// <summary>Runs the test and returns what the UI thread threw meanwhile.</summary>
    static List<Exception> Watch(Action test)
    {
        var thrown = new List<Exception>();
        DispatcherUnhandledExceptionEventHandler watch = (_, e) =>
        {
            thrown.Add(e.Exception);
            e.Handled = true;
        };
        Dispatcher.CurrentDispatcher.UnhandledException += watch;
        try
        {
            test();
        }
        finally
        {
            Dispatcher.CurrentDispatcher.UnhandledException -= watch;
        }

        return thrown;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Host_moved_to_another_window_lives_on_when_the_first_one_closes(bool pause) => OnUiThread(() =>
    {
        var frames = 0;
        var host = new DrawnUiElement { Content = new SkiaLayer(), };
        host.Canvas.WasDrawn += (_, _) => frames++;
        var first = TestWindow(host);
        first.Show();
        Pump();
        first.Content = null;
        if (pause)
            Pump();
        var second = TestWindow(host);
        second.Show();
        Pump();
        first.Close();
        Pump();

        frames = 0;
        host.Canvas.Update();
        Pump();
        Assert.True(frames > 0, "nothing drawn after the first window closed");
        Assert.False(host.Canvas.IsDisposed);

        second.Close();
        Pump();
        Assert.True(host.Canvas.IsDisposed, "the window it lives in closed");
    });

    [Fact]
    public void A_GPU_host_too_tall_for_the_GPU_still_draws() => OnUiThread(() =>
    {
        var frames = 0;
        var host = new DrawnUiElement { RenderingMode = RenderingModeType.Accelerated, Height = 200, Content = new SkiaLayer { UseCache = SkiaCacheType.GPU, }, };
        host.Canvas.WasDrawn += (_, _) => frames++;
        var window = TestWindow(new ScrollViewer { Content = host, });
        var thrown = Watch(() =>
        {
            window.Show();
            Pump();
            Assert.NotNull(((SkiaViewAccelerated)host.Canvas.CanvasView).Surface);
            host.Height = 20000;
            Pump();
            Pump();
            frames = 0;
            host.Canvas.Update();
            Pump();
        });
        Assert.Empty(thrown);
        Assert.True(frames > 0, "nothing drawn");

        // small enough again: back on the GPU
        thrown = Watch(() =>
        {
            host.Height = 200;
            Pump();
            Pump();
        });
        Assert.Empty(thrown);
        Assert.NotNull(((SkiaViewAccelerated)host.Canvas.CanvasView).Surface);
        window.Close();
        Pump();
    });

    [Fact]
    public void A_GPU_host_draws_on_after_another_one_is_disposed() => OnUiThread(() =>
    {
        var frames = 0;
        var kept = new DrawnUiElement { RenderingMode = RenderingModeType.Accelerated, Height = 100, Content = new SkiaLayer { UseCache = SkiaCacheType.GPU, }, };
        var gone = new DrawnUiElement { RenderingMode = RenderingModeType.Accelerated, Height = 100, Content = new SkiaLayer { UseCache = SkiaCacheType.GPU, }, };
        kept.Canvas.WasDrawn += (_, _) => frames++;
        var place = new StackPanel { Children = { kept, gone, }, };
        var window = TestWindow(place);
        var thrown = Watch(() =>
        {
            window.Show();
            Pump();
            place.Children.Remove(gone);
            Pump();
            kept.Canvas.Update();
            Pump();
            gone.Dispose();
            frames = 0;
            kept.Canvas.Update();
            Pump();
        });
        Assert.Empty(thrown);
        Assert.True(frames > 0, "nothing drawn");
        window.Close();
        Pump();
    });

    [Fact]
    public void A_closed_window_with_startup_settings_is_released() => OnUiThread(() =>
    {
        var before = DrawnExtensions.StartupSettings;
        DrawnExtensions.StartupSettings = new DrawnUiStartupSettings { UseDesktopKeyboard = true, };
        try
        {
            var window = ShowAndClose();
            for (var i = 0; i < 20 && window.IsAlive; i++)
            {
                Pump();
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(window.IsAlive, "the first window is still held");
        }
        finally
        {
            DrawnExtensions.StartupSettings = before;
        }
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ShowAndClose()
    {
        var window = TestWindow(new DrawnUiElement { Content = new SkiaLayer(), });
        window.Show();
        Pump();
        window.Close();
        Pump();
        return new WeakReference(window);
    }
}