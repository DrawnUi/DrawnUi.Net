using System.Diagnostics;
using System.Runtime.CompilerServices;
using DrawnUi.Draw;
using DrawnUi.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace WinUiTests;

/// <summary>
/// The tests, one after another in one window: WinUI allows one application per process, so they run in their own
/// program and not in a test runner. The result is written to the console; the exit code is the number of failures.
/// </summary>
internal static class Tests
{
    /// <summary>Runs every test and ends the program.</summary>
    public static async Task Run(Panel place)
    {
        var failed = 0;
        foreach (var (name, test) in All(place))
        {
            try
            {
                await test();
                Console.WriteLine($"passed  {name}");
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"FAILED  {name}: {e.Message}");
            }

            place.Children.Clear();
        }

        Console.WriteLine(failed == 0 ? "All passed" : $"{failed} failed");
        Environment.Exit(failed);
    }

    /// <summary>An error outside the tests ends the program.</summary>
    public static void Crash(Exception e)
    {
        Console.WriteLine($"FAILED  {e}");
        Environment.Exit(100);
    }

    private static IEnumerable<(string, Func<Task>)> All(Panel place)
    {
        yield return ("XAML page: values, bindings, taps, cells", () => Put(place, new TrialPage()).Check());
        yield return ("XAML page: gradient, spans, resources, bound method", () => Put(place, new LooksPage()).Check());

        foreach (var strategy in new[] { MeasuringStrategy.MeasureVisible, MeasuringStrategy.MeasureFirst })
        {
            yield return ($"10,000 rows, XAML cells, {strategy}", () => Put(place, new ListPage(strategy, typeof(PersonCell))).Check(true));
            yield return ($"10,000 rows, C# cells, {strategy}", () => Put(place, new ListPage(strategy, typeof(PlainCell))).Check(false));
        }

        yield return ("Content replaced on an idle canvas is drawn", () => ContentSwap(place));
        yield return ("Host taken out and put back draws again", () => PutBack(place));
        yield return ("Disposed hosts are released", () => Released(place));
    }

    private static T Put<T>(Panel place, T page) where T : UIElement
    {
        place.Children.Add(page);
        return page;
    }

    private static async Task ContentSwap(Panel place)
    {
        var host = Put(place, new DrawnUiElement { Content = new SkiaLabel("first") });
        await Until(() => host.Content is SkiaLabel { DrawingRect.Width: > 0 }, "first content");
        for (var swap = 0; swap < 3; swap++)
        {
            await Task.Delay(700); // idle: the canvas asks for no frames any more
            var next = new SkiaLabel($"next {swap}");
            host.Content = next;
            await Until(() => next.DrawingRect.Width > 0, $"content {swap}");
        }
    }

    private static async Task PutBack(Panel place)
    {
        var frames = 0;
        var host = new DrawnUiElement { Content = new SkiaLabel("text") };
        host.Canvas.WasDrawn += (_, _) => frames++;
        place.Children.Add(host);
        await Until(() => frames > 0, "drawn at first");
        place.Children.Clear();
        await Until(() => !host.IsLoaded, "taken out");
        await Task.Delay(200);
        frames = 0;
        place.Children.Add(host);
        await Until(() => frames > 0, "drawn after it came back");
        host.Dispose();
    }

    private static async Task Released(Panel place)
    {
        var hosts = new[] { await ShowAndDispose(place), await ShowAndDispose(place) };
        await Until(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return !hosts.Any(x => x.IsAlive);
        }, "nothing holds the hosts");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ShowAndDispose(Panel place)
    {
        var host = Put(place, new DrawnUiElement { Content = new SkiaLabel("text") });
        await Until(() => host.IsLoaded && host.Content is SkiaLabel { DrawingRect.Width: > 0 }, "drawn");
        place.Children.Clear();
        host.Dispose();
        return new WeakReference(host);
    }

    /// <summary>Waits for a condition, 8 seconds at most.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 8000)
                throw new Exception($"{what}: not reached in 8 s");

            await Task.Delay(30);
        }
    }

    /// <summary>Fails when the condition is false.</summary>
    public static void True(bool condition, string what)
    {
        if (!condition)
            throw new Exception(what);
    }

    /// <summary>Fails when the values differ.</summary>
    public static void Equal<T>(T expected, T actual, string what) =>
        True(EqualityComparer<T>.Default.Equals(expected, actual), $"{what}: expected {expected}, got {actual}");

    /// <summary>A press and a release at the middle of a drawn control, as the host's own input code sends them.</summary>
    public static void Tap(DrawnUiElement host, SkiaControl control)
    {
        var scale = (float)host.XamlRoot.RasterizationScale;
        var rect = control.DrawingRect;
        var (w, h) = ((float)host.ActualWidth * scale, (float)host.ActualHeight * scale);
        host.Canvas.HandleDesktopPointerDown(rect.MidX, rect.MidY, w, h);
        host.Canvas.HandleDesktopPointerUp(rect.MidX, rect.MidY, w, h);
    }
}
