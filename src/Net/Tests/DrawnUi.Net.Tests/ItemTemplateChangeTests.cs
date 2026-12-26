using DrawnUi;
using DrawnUi.Controls;
using DrawnUi.Models;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>A new ItemTemplate on a list that is already shown: its rows are made anew from it.</summary>
public class ItemTemplateChangeTests
{
    private static SKColor PixelOf(HeadlessCanvasHost host, int x, int y)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(x, y);
    }

    private static SkiaShape Row(Color color) => new()
    {
        HeightRequest = 40,
        HorizontalOptions = LayoutOptions.Fill,
        BackgroundColor = color,
    };

    [Theory]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureVisible)]
    public void NewItemTemplate_IsUsedForTheRowsOnScreen(MeasuringStrategy strategy)
    {
        using var host = new HeadlessCanvasHost(300, 300, background: Colors.Black);
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                Spacing = 0,
                MeasureItemsStrategy = strategy,
                ItemsSource = Enumerable.Range(0, 300).Select(i => $"item {i}").ToList(),
                ItemTemplate = new DataTemplate(() => Row(Colors.Red)),
            }.Assign(out SkiaStack list)
        }.Assign(out SkiaScroll scroll);
        host.AdvanceFrames(10);
        Assert.Equal(SKColors.Red, PixelOf(host, 150, 100));
        scroll.ScrollTo(0, -800, 0, true);
        host.AdvanceFrames(10);
        var offset = scroll.ViewportOffsetY;

        list.ItemTemplate = new DataTemplate(() => Row(Colors.Blue));
        for (var i = 0; i < 40; i++)
        {
            Thread.Sleep(5);
            host.AdvanceFrames(1);
        }

        for (var y = 20; y < 300; y += 40)
            Assert.Equal(SKColors.Blue, PixelOf(host, 150, y));
        Assert.Equal(offset, scroll.ViewportOffsetY);
    }
}
