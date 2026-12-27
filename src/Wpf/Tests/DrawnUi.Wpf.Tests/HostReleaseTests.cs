using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;

namespace DrawnUi.Wpf.Tests;

public class HostReleaseTests
{
    [Fact]
    public void Host_disposed_before_Unloaded_is_released_while_its_window_stays_open() => OnUiThread(() =>
    {
        var place = new Grid();
        var window = new Window
        {
            Content = place,
            Width = 200,
            Height = 200,
            Left = -20000,
            Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();

        // The first host of the process is the one the static callbacks used to hold, the second one the window's messages.
        var hosts = new[] { ShowAndDispose(place), ShowAndDispose(place), };
        for (var i = 0; i < 20 && hosts.Any(h => h.IsAlive); i++)
        {
            Pump();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(hosts[0].IsAlive, "the first host is still held");
        Assert.False(hosts[1].IsAlive, "the second host is still held");
        window.Close();
        Pump();
    });

    [Fact]
    public void Host_taken_out_and_put_back_draws_again() => OnUiThread(() =>
    {
        var place = new Grid();
        var window = new Window
        {
            Content = place,
            Width = 200,
            Height = 200,
            Left = -20000,
            Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();
        var frames = 0;
        var host = new DrawnUiElement();
        host.Canvas.WasDrawn += (_, _) => frames++;
        place.Children.Add(host);
        Pump();
        Assert.True(frames > 0, "nothing drawn at first");

        place.Children.Clear();
        Pump();
        frames = 0;
        place.Children.Add(host);
        Pump();
        Assert.True(frames > 0, "nothing drawn after it came back");

        // The window closes with the host in it: Dispose runs once the window's handle is gone.
        window.Close();
        Pump();
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ShowAndDispose(Grid place)
    {
        var host = new DrawnUiElement();
        place.Children.Add(host);
        Pump();
        Assert.True(host.IsLoaded);
        host.Dispose();
        place.Children.Clear();
        return new WeakReference(host);
    }
}
