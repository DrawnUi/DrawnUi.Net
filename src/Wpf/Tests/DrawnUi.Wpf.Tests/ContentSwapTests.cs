using System.Windows;
using System.Windows.Threading;
using DrawnUi.Draw;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;

namespace DrawnUi.Wpf.Tests;

public class ContentSwapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Content_replaced_on_an_idle_canvas_is_laid_out_and_drawn(bool fromTimer) => OnUiThread(() =>
    {
        var host = new DrawnUiElement { Content = new SkiaLabel("first"), };
        var window = new Window
        {
            Content = host,
            Width = 200,
            Height = 200,
            Left = -20000,
            Top = -20000,
            WindowStartupLocation = WindowStartupLocation.Manual,
            ShowActivated = false,
            ShowInTaskbar = false,
        };
        window.Show();

        // the canvas stops asking for composition frames after 30 idle ones
        for (var i = 0; i < 5; i++)
            Pump();

        for (var swap = 0; swap < 3; swap++)
        {
            var next = new SkiaLabel($"next {swap}");
            if (fromTimer)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20), };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    host.Content = next;
                };
                timer.Start();
            }
            else
            {
                host.Content = next;
            }

            for (var i = 0; i < 4; i++)
                Pump();

            Assert.True(next.DrawingRect.Width > 0 && next.DrawingRect.Height > 0, $"swap {swap}: {next.DrawingRect}, dirty {host.Canvas.IsDirty}");
        }

        window.Close();
        Pump();
    });
}
