using DrawnUi.Controls;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Models;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>What is used a second time (an animator, a cell, a span, a refresh indicator) carries nothing over from the first.</summary>
public class ReuseStateTests
{
    [Fact]
    public void Animator_StartedAgainAfterRunAsync_StopsAndReportsIt()
    {
        using var host = new HeadlessCanvasHost(100, 100);
        var box = new SkiaControl { WidthRequest = 10, HeightRequest = 10 };
        host.Canvas.Content = box;
        host.AdvanceFrames(2);
        int stopped = 0, finished = 0;
        var animator = new SkiaValueAnimator(box)
        {
            mMinValue = 0, mMaxValue = 1, Speed = 100, OnStop = () => stopped++, Finished = () => finished++,
        };

        var run = animator.RunAsync(null);
        host.AdvanceFrames(15);
        Assert.True(run.IsCompletedSuccessfully);

        animator.mValue = 0;
        animator.Start();
        host.AdvanceFrames(15);
        Assert.False(animator.IsRunning);
        Assert.Equal((2, 2), (stopped, finished));

        animator.Start();
        animator.Stop();
        Assert.Equal(3, stopped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Animator_RunAsyncCancelled_StopsAtOnce_AndRunsAgain(bool beforeStart)
    {
        using var host = new HeadlessCanvasHost(100, 100);
        var box = new SkiaControl { WidthRequest = 10, HeightRequest = 10 };
        host.Canvas.Content = box;
        host.AdvanceFrames(2);
        int stopped = 0, finished = 0;
        var animator = new SkiaValueAnimator(box)
        {
            mMinValue = 0, mMaxValue = 1, Speed = 1000, OnStop = () => stopped++, Finished = () => finished++,
        };
        using var cancel = new CancellationTokenSource();
        if (beforeStart)
            cancel.Cancel();

        var run = animator.RunAsync(null, cancel.Token);
        host.AdvanceFrames(5);
        cancel.Cancel();
        var value = animator.mValue;
        Assert.True(run.IsCompletedSuccessfully);
        Assert.False(animator.IsRunning);
        host.AdvanceFrames(5);
        Assert.Equal(value, animator.mValue);
        Assert.InRange(value, 0, 0.5);
        Assert.Equal((1, 0), (stopped, finished));

        using var unused = new CancellationTokenSource();
        run = animator.RunAsync(() => animator.mValue = 0, unused.Token);
        host.AdvanceFrames(80);
        Assert.True(run.IsCompletedSuccessfully);
        Assert.Equal((2, 1), (stopped, finished));
        unused.Cancel(); // after its end: nothing left to stop
        Assert.Equal(2, stopped);
    }

    private class Cell : SkiaDrawnCell
    {
        public readonly List<object> Shown = new();

        public Cell() => HeightRequest = 40;

        protected override void SetContent(object ctx) => Shown.Add(ctx);
    }

    [Fact]
    public void Cell_WithAPlainItem_IsToldThatItsItemIsGone_Once()
    {
        var cell = new Cell { BindingContext = "plain" };
        cell.Shown.Clear();

        cell.BindingContext = null;
        cell.ApplyBindingContext();
        Assert.Equal(new object[] { null }, cell.Shown);

        cell.BindingContext = "next";
        Assert.Equal("next", cell.Shown[^1]);
        var shown = cell.Shown.Count;
        cell.Dispose();
        Assert.Equal(shown, cell.Shown.Count); // disposing is no change of the item
    }

    [Theory]
    [InlineData(MeasuringStrategy.MeasureFirst)]
    [InlineData(MeasuringStrategy.MeasureAll)]
    [InlineData(MeasuringStrategy.MeasureVisible)]
    public void DisposedList_DisposesEveryCellItMade(MeasuringStrategy strategy)
    {
        var cells = new List<Cell>();
        using var host = new HeadlessCanvasHost(200, 200);
        SkiaStack list = null;
        host.Canvas.Content = new SkiaScroll
        {
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = new SkiaStack
            {
                MeasureItemsStrategy = strategy,
                RecyclingTemplate = RecyclingTemplate.Enabled,
                ItemsSource = Enumerable.Range(0, 60).Select(i => $"item {i}").ToList(),
                ItemTemplate = new DataTemplate(() =>
                {
                    var cell = new Cell();
                    lock (cells)
                        cells.Add(cell);
                    return cell;
                }),
            }.Assign(out list)
        };
        host.AdvanceFrames(10);

        list.Dispose();
        for (var i = 0; i < 100 && cells.Any(c => !c.IsDisposed); i++)
        {
            host.AdvanceFrames(3);
            Thread.Sleep(10);
        }

        Assert.NotEmpty(cells);
        Assert.Equal(0, cells.Count(c => !c.IsDisposed));
    }

    [Fact]
    public void Span_WithAFoundFont_ReturnsToItsOwn_WhenItsTextChanges()
    {
        using var host = new HeadlessCanvasHost(400, 100);
        TextSpan span = null;
        host.Canvas.Content = new SkiaLabel { FontSize = 20, Spans = { new TextSpan { Text = "abc", AutoFindFont = true }.Assign(out span) } };
        host.AdvanceFrames(4);
        var own = span.TypeFace;
        var hadFont = span.HasSetFont;

        span.Text = "👻";
        host.AdvanceFrames(4);
        var found = span.TypeFace;
        Assert.NotSame(own, found);

        span.Text = "abc";
        host.AdvanceFrames(4);
        Assert.Same(own, span.TypeFace);
        Assert.Equal(hadFont, span.HasSetFont);

        span.Text = "👻";
        host.AdvanceFrames(4);
        Assert.Same(found, span.TypeFace);

        var set = SkiaFontManager.DefaultTypeface.FamilyName == "Arial" ? SKTypeface.FromFamilyName("Verdana") : SKTypeface.FromFamilyName("Arial");
        span.TypeFace = set;
        span.Text = "abc";
        host.AdvanceFrames(4);
        Assert.Same(set, span.TypeFace); // the app's font stays
    }

    [Theory]
    [InlineData(ScrollOrientation.Vertical)]
    [InlineData(ScrollOrientation.Horizontal)]
    public void PullToRefresh_BringsTheIndicatorInAlongTheScroll_OnEveryPull(ScrollOrientation orientation)
    {
        var sideways = orientation == ScrollOrientation.Horizontal;
        using var host = new HeadlessCanvasHost(700, 700, background: Colors.Black);
        SkiaScroll scroll = null;
        RefreshIndicator indicator = null;
        var refreshed = 0;
        host.Canvas.Content = new SkiaScroll
        {
            Orientation = orientation,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            RefreshEnabled = true,
            RefreshCommand = new Command(() => refreshed++),
            RefreshIndicator = new RefreshIndicator
            {
                Orientation = orientation,
                WidthRequest = sideways ? 40 : -1,
                HeightRequest = sideways ? -1 : 40,
                BackgroundColor = Colors.Red,
            }.Assign(out indicator),
            Content = new SkiaShape { WidthRequest = 2000, HeightRequest = 2000, BackgroundColor = Colors.Green },
        }.Assign(out scroll);
        host.AdvanceFrames(5);
        var robot = new GestureRobot(host);

        // where the indicator is on screen, along the scroll and across it
        (double Along, double Across) Place()
        {
            var x = indicator.DrawingRect.Left + indicator.TranslationX;
            var y = indicator.DrawingRect.Top + indicator.TranslationY;
            return sideways ? (x, y) : (y, x);
        }

        for (var pull = 1; pull <= 2; pull++)
        {
            if (sideways)
                robot.Pan(20, 350, 680, 350, 300, 20);
            else
                robot.Pan(350, 20, 350, 680, 300, 20);
            host.AdvanceFrames(60);
            Assert.Equal(pull, refreshed);
            Assert.True(scroll.IsRefreshing);
            Assert.True(indicator.IsVisible);
            Assert.InRange(Place().Along, -1, 60);
            Assert.Equal(0, Place().Across, 1);

            scroll.IsRefreshing = false;
            host.AdvanceFrames(120);
            Assert.False(indicator.IsVisible);
            Assert.True(double.IsFinite(indicator.TranslationX) && double.IsFinite(indicator.TranslationY));
        }
    }
}