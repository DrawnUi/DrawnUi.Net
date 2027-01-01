using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// A recycled row that left the view leaves the accessibility layer too: at rest every row there is at its own place,
/// below the row before it, and touches the view.
/// </summary>
public class AccessibilityRecycledRowsTests
{
    private class MessageCell : SkiaDynamicDrawnCell
    {
        private readonly SkiaLabel _text;

        public MessageCell()
        {
            HorizontalOptions = LayoutOptions.Fill;
            AccessibilityRole = Aria.RoleListItem;
            Children = new List<SkiaControl>
            {
                new SkiaLabel
                {
                    FontSize = 14,
                    HorizontalOptions = LayoutOptions.Fill,
                }.Assign(out _text),
            };
        }

        protected override void SetContent(object ctx)
        {
            base.SetContent(ctx);
            _text.Text = ctx as string;
            AccessibilityLabel = (ctx as string)?.Split(':')[0];
        }
    }

    [Theory]
    [InlineData(360, 0)]
    [InlineData(360, -1)]
    [InlineData(800, 0)]
    public void At_rest_every_row_in_the_accessibility_layer_is_at_its_own_place(int width, int interval)
    {
        using var host = new HeadlessCanvasHost(width, 720, background: Colors.Black);
        if (interval >= 0)
            host.Canvas.AccessibilityManager.MinUpdateIntervalMs = interval;
        SkiaScroll scroll = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 6,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
                ItemsSource = Enumerable.Range(1, 500)
                    .Select(i => $"row {i}: " + string.Concat(Enumerable.Repeat("some words of a message ", 1 + i * 7 % 11)))
                    .ToList(),
                ItemTemplate = new DataTemplate(() => new MessageCell()),
            }
        }.Assign(out scroll);
        host.AdvanceFrames(10);

        var tops = new HashSet<string>();
        for (var stop = 0; stop < 12; stop++)
        {
            if (stop % 4 == 3)
                scroll.ScrollToBottom(0.25f);
            else
                for (var i = 0; i < 1 + stop % 5; i++)
                {
                    host.Canvas.HandleDesktopWheel(width / 2f, 360, stop % 8 < 4 ? -120 : 120, width, 720);
                    host.AdvanceFrames(1 + stop % 3);
                }

            Rest(host);
            tops.Add(Check(host, $"{width} wide, stop {stop}"));
        }

        // row after row leaves at the top, 3 points at a time
        var from = scroll.ViewportOffsetY;
        for (var step = 1; step <= 24; step++)
        {
            scroll.ScrollTo(0, (float)from + step * 3 + 400, 0, true);
            Rest(host);
            tops.Add(Check(host, $"{width} wide, step {step}"));
        }

        Assert.True(tops.Count > 15, $"the list hardly moved: {tops.Count}");
    }

    private static void Rest(HeadlessCanvasHost host)
    {
        for (var frame = 0; frame < 400 && host.NeedsFrame; frame++)
        {
            host.RenderFrame(16);
            if (frame % 8 == 0)
                Thread.Sleep(2); // rows are measured on worker threads
        }

        Thread.Sleep(20);
        for (var frame = 0; frame < 60 && host.NeedsFrame; frame++)
            host.RenderFrame(16);

        // what a head does at rest when the rate limit skipped the last rebuild
        host.Canvas.AccessibilityManager.RefreshIfStale(1);
    }

    private static string Check(HeadlessCanvasHost host, string when)
    {
        var rows = host.Canvas.AccessibilityManager.Snapshot
            .Where(n => n.Label?.StartsWith("row ") == true)
            .Select(n => (Index: int.Parse(n.Label.Split(' ')[1].TrimEnd(':')), n.Rect))
            .OrderBy(n => n.Index).ToList();
        var all = string.Join(", ", rows.Select(r => $"{r.Index}: {r.Rect.Top:0}-{r.Rect.Bottom:0}"));
        Assert.True(rows.Count > 2, $"{when}: {all}");

        for (var i = 0; i < rows.Count; i++)
        {
            Assert.True(rows[i].Rect.Bottom > -1 && rows[i].Rect.Top < 721, $"{when}, row {rows[i].Index} outside: {all}");
            if (i > 0)
                Assert.True(rows[i].Index == rows[i - 1].Index + 1 && rows[i].Rect.Top >= rows[i - 1].Rect.Bottom - 1,
                    $"{when}, row {rows[i].Index} out of place: {all}");
        }

        return all;
    }
}
