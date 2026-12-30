using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>
/// The Header and Footer of a scroll take taps only while they are on screen: scrolled away, the cells drawn in
/// their place get them.
/// </summary>
public class ScrollFooterTapTests
{
    sealed class Scene : IDisposable
    {
        readonly bool _vertical;
        readonly GestureRobot _robot;
        readonly List<string> _taps = new();

        public HeadlessCanvasHost Host { get; }

        public SkiaScroll Scroll { get; }

        public SkiaLayer Holder { get; }

        public Scene(bool vertical, SkiaCacheType holderCache = SkiaCacheType.None, SkiaCacheType scrollCache = SkiaCacheType.None,
            bool headerBehind = false)
        {
            _vertical = vertical;
            Scroll = new SkiaScroll
            {
                Orientation = vertical ? ScrollOrientation.Vertical : ScrollOrientation.Horizontal,
                WidthRequest = vertical ? 92 : 390,
                HeightRequest = vertical ? 390 : 92,
                UseCache = scrollCache,
                HeaderBehind = headerBehind,
                Content = vertical
                    ? new SkiaStack { Spacing = 0, Children = Cells() }
                    : new SkiaRow { Spacing = 0, Children = Cells() },
            };
            // set after the content: the control added last is asked first
            Scroll.Header = Edge("header");
            Scroll.Footer = Edge("footer");

            Holder = new SkiaLayer
            {
                WidthRequest = 390,
                HeightRequest = 390,
                UseCache = holderCache,
                Children = { Scroll }
            };
            Host = new HeadlessCanvasHost(390, 600, 1f, Colors.Black);
            Host.Canvas.Content = new SkiaLayer
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Children = { Holder }
            };
            Host.AdvanceFrames(20);
            _robot = new GestureRobot(Host);
        }

        List<SkiaControl> Cells() => Enumerable.Range(0, 14).Select(i => (SkiaControl)new SkiaShape
        {
            WidthRequest = 62,
            HeightRequest = 62,
            UseCache = SkiaCacheType.Image,
            BackgroundColor = Colors.White,
        }.OnTapped(_ => _taps.Add("cell"))).ToList();

        SkiaLayout Edge(string name) => new SkiaLayout
        {
            WidthRequest = 90,
            HeightRequest = 90,
            Children =
            {
                new SkiaShape
                {
                    HorizontalOptions = LayoutOptions.Fill,
                    VerticalOptions = LayoutOptions.Fill,
                    BackgroundColor = Colors.Red,
                }.OnTapped(_ => _taps.Add(name))
            }
        };

        /// <summary>What a tap at this distance from the start of the strip reaches.</summary>
        public string Tap(double at, double shift = 0)
        {
            _taps.Clear();
            if (_vertical)
                _robot.Tap(30, at + shift);
            else
                _robot.Tap(at, 30 + shift);
            Host.AdvanceFrames(8);
            return string.Join("+", _taps);
        }

        public void ToEnd()
        {
            for (var i = 0; i < 6; i++)
            {
                if (_vertical)
                    _robot.Pan(30, 300, 30, 60, 200, 8);
                else
                    _robot.Pan(300, 30, 60, 30, 200, 8);
                Host.AdvanceFrames(40);
            }
        }

        public void ToMiddle(bool animate)
        {
            Scroll.ScrollToIndex(6, animate, RelativePositionType.Center);
            Host.AdvanceFrames(60, 33);
        }

        public void Dispose() => Host.Dispose();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_footer_scrolled_away_leaves_the_taps_to_the_cells(bool vertical, bool animate)
    {
        using var scene = new Scene(vertical);
        scene.ToEnd();
        Assert.Equal("footer", scene.Tap(345));

        scene.ToMiddle(animate);
        foreach (var at in new[] { 15, 105, 195, 285, 315, 345, 375 })
            Assert.Equal("cell", scene.Tap(at));

        scene.ToEnd();
        Assert.Equal("footer", scene.Tap(345));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_header_scrolled_away_leaves_the_taps_to_the_cells(bool vertical, bool behind)
    {
        using var scene = new Scene(vertical, headerBehind: behind);
        Assert.Equal("header", scene.Tap(45));

        scene.ToMiddle(false);
        foreach (var at in new[] { 15, 45, 75, 105 })
            Assert.Equal("cell", scene.Tap(at));
    }

    [Theory]
    [InlineData(SkiaCacheType.Operations, SkiaCacheType.None)]
    [InlineData(SkiaCacheType.Image, SkiaCacheType.None)]
    [InlineData(SkiaCacheType.ImageComposite, SkiaCacheType.None)]
    [InlineData(SkiaCacheType.None, SkiaCacheType.Operations)]
    [InlineData(SkiaCacheType.None, SkiaCacheType.Image)]
    [InlineData(SkiaCacheType.Image, SkiaCacheType.Image)]
    public void A_visible_header_and_footer_keep_their_taps_under_a_cache(SkiaCacheType holder, SkiaCacheType scroll)
    {
        using var scene = new Scene(false, holder, scroll);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("header", scene.Tap(45));
            scene.Host.AdvanceFrames(20); // blitted from the cache, nothing under it draws
        }

        scene.ToEnd();
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("footer", scene.Tap(345));
            scene.Host.AdvanceFrames(20);
        }

        scene.Holder.TranslationY = 100; // the cached picture moves, its content stays as recorded
        scene.Host.AdvanceFrames(5);
        Assert.Equal("footer", scene.Tap(345, 100));

        scene.ToMiddle(false);
        Assert.Equal("cell", scene.Tap(345, 100));
    }
}