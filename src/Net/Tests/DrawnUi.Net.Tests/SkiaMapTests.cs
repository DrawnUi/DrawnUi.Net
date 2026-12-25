using System.Net;
using System.Net.Http.Headers;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Maps;
using DrawnUi.Testing;
using DrawnUi.Views;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Net.Tests;

[CollectionDefinition(nameof(SkiaMapTests), DisableParallelization = true)] // the tile cache and the disk cache switch are process-wide
public class SkiaMapCollection;

[Collection(nameof(SkiaMapTests))]
public class SkiaMapTests : IDisposable
{
    /// <summary>A tile server: green tiles, or what the test answers.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Asked = new(); // read while tiles are still asked for

        public Func<string, HttpResponseMessage> Answer = _ => Tile(SKColors.Green);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Enqueue($"{request.RequestUri} {request.Headers.UserAgent}");
            return Task.FromResult(Answer(request.RequestUri!.AbsoluteUri));
        }
    }

    private static HttpResponseMessage Tile(SKColor color)
    {
        using var bitmap = new SKBitmap(256, 256);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data.ToArray()) };
    }

    private readonly Server _server = new();

    private readonly bool _disk = SkiaImageManager.UseDiskCache;

    private static readonly (double, double) Belgrade = (44.8125, 20.4612);

    public SkiaMapTests()
    {
        MapTiles.Clear();
        MapTiles.CreateHandler = () => _server;
        SkiaImageManager.UseDiskCache = false;
    }

    public void Dispose()
    {
        SkiaImageManager.UseDiskCache = _disk;
        MapTiles.CreateHandler = () => new HttpClientHandler();
        MapTiles.Clear();
    }

    private static SkiaMap Map(double zoom = 12) => new(TileSource.OpenStreetMap("Tests/1.0"))
    {
        Center = Belgrade,
        Zoom = zoom,
    };

    private static HeadlessCanvasHost Show(SkiaMap map, float scale = 1, int side = 400)
    {
        var host = new HeadlessCanvasHost(side, side, scale, Colors.Black);
        host.Canvas.Gestures = GesturesMode.Enabled;
        host.Canvas.Content = map;
        host.AdvanceFrames(2);
        return host;
    }

    private static void Until(HeadlessCanvasHost host, Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Thread.Sleep(10);
            host.RenderFrame();
        }

        Assert.True(done());
    }

    private static SKColor Pixel(HeadlessCanvasHost host, int x, int y)
    {
        using var image = host.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(x, y);
    }

    [Fact]
    public void Asks_for_the_visible_tiles_with_the_user_agent_and_draws_them()
    {
        var map = Map();
        bool? loaded = null;
        map.TilesLoaded += (_, all) => loaded = all;
        using var host = Show(map);

        Until(host, () => loaded != null);
        host.RenderFrame();

        Assert.True(loaded);
        Assert.Contains("https://tile.openstreetmap.org/12/2280/1476.png Tests/1.0", _server.Asked);
        Assert.Equal(_server.Asked.Count, _server.Asked.Distinct().Count());
        Assert.Equal(SKColors.Green, Pixel(host, 5, 5));
        Assert.NotEqual(SKColors.Green, Pixel(host, 397, 397)); // the credit
    }

    [Fact]
    public void The_credit_keeps_its_margin_and_the_tiles_run_to_the_edges()
    {
        var map = Map();
        map.CreditMargin = new Thickness(0, 0, 50, 30);
        bool? loaded = null;
        map.TilesLoaded += (_, all) => loaded = all;
        using var host = Show(map);
        Until(host, () => loaded != null);
        host.RenderFrame();

        Assert.Equal(SKColors.Green, Pixel(host, 397, 397));
        Assert.Equal(SKColors.Green, Pixel(host, 352, 368));
        Assert.Equal(SKColors.Green, Pixel(host, 347, 372));
        Assert.NotEqual(SKColors.Green, Pixel(host, 347, 367));

        map.CreditMargin = 0;
        host.RenderFrame();
        Assert.NotEqual(SKColors.Green, Pixel(host, 397, 397));
    }

    [Theory]
    [InlineData(12, 2, 13)]
    [InlineData(21, 1, 19)]
    public void A_dense_screen_takes_the_sharper_level_and_none_past_the_last(double zoom, float scale, int level)
    {
        using var host = Show(Map(zoom), scale);
        Until(host, () => _server.Asked.Count > 0);
        Assert.All(_server.Asked, url => Assert.Contains($"org/{level}/", url));
    }

    [Theory]
    [InlineData(0, 12.0, 14)] // the screen's own density, 3: the sharpest
    [InlineData(1, 12.0, 12)]
    [InlineData(1.41, 12.0, 12)] // 1.41 rounds the zoom up
    [InlineData(1.41, 12.1, 13)]
    [InlineData(1.41, 12.9, 13)]
    public void The_app_can_take_coarser_tiles_on_a_dense_screen(double density, double zoom, int level)
    {
        var map = Map(zoom);
        map.TilesDensity = density;
        using var host = Show(map, 3);
        Until(host, () => _server.Asked.Count > 0);
        Assert.All(_server.Asked, url => Assert.Contains($"org/{level}/", url));
    }

    [Theory]
    [InlineData(true)] // desktop and phones see the server's own header
    [InlineData(false)] // a browser hides it
    public void A_refused_tile_with_status_200_is_not_shown(bool header)
    {
        _server.Answer = _ =>
        {
            var answer = Tile(SKColors.Red);
            answer.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            if (header)
                answer.Headers.Add("x-blocked", "Access denied");
            return answer;
        };
        var map = Map();
        bool? loaded = null;
        map.TilesLoaded += (_, all) => loaded = all;
        using var host = Show(map);

        Until(host, () => loaded != null);
        host.RenderFrame();

        Assert.False(loaded);
        Assert.NotEqual(SKColors.Red, Pixel(host, 5, 5));
    }

    [Fact]
    public void A_failed_tile_is_asked_for_again()
    {
        var fails = true;
        _server.Answer = _ => fails ? new HttpResponseMessage(HttpStatusCode.BadGateway) : Tile(SKColors.Green);
        var map = Map();
        var results = new List<bool>();
        map.TilesLoaded += (_, all) => results.Add(all);
        using var host = Show(map);
        Until(host, () => results.Count == 1);
        var asked = _server.Asked.Count;
        host.AdvanceFrames(5);
        Assert.Equal(asked, _server.Asked.Count); // not in every frame

        fails = false;
        Until(host, () => results.Count == 2);

        Assert.Equal([false, true], results);
    }

    [Fact]
    public void Fit_shows_all_places_also_after_a_resize_until_the_view_is_moved()
    {
        (double, double)[] route = [(44.80, 20.40), (44.82, 20.50), (44.85, 20.45)];
        var map = new SkiaMap(TileSource.OpenStreetMap("Tests/1.0"))
        {
            Layers = [new MapPolyline(route, Colors.Red, 6)],
        };
        map.Fit(route, 30);
        using var host = Show(map);

        foreach (var side in new[] { 400, 200 })
        {
            map.WidthRequest = map.HeightRequest = side;
            map.HorizontalOptions = map.VerticalOptions = LayoutOptions.Start;
            host.AdvanceFrames(4);
            var points = route.Select(p => map.ToView(p.Item1, p.Item2)).ToArray();
            Assert.Equal(30, points.Min(p => p.X), 1.0);
            Assert.Equal(side - 30, points.Max(p => p.X), 1.0);
            Assert.True(points.All(p => p.Y >= 29 && p.Y <= side - 29));
            var corner = points[1];
            Assert.Equal(SKColors.Red, Pixel(host, (int)corner.X - 1, (int)corner.Y));
        }

        map.Zoom = 5;
        map.WidthRequest = 300;
        host.AdvanceFrames(4);
        Assert.Equal(5, map.Zoom);
    }

    [Fact]
    public void Fit_keeps_the_room_asked_for_on_each_side()
    {
        (double, double)[] route = [(44.80, 20.44), (44.90, 20.45)]; // taller than wide: the height decides
        var map = Map();
        using var host = Show(map);
        host.AdvanceFrames(2);
        map.Fit(route, new Thickness(10, 70, 30, 20));
        host.AdvanceFrames(2);

        var points = route.Select(p => map.ToView(p.Item1, p.Item2)).ToArray();
        var size = map.MeasuredSize.Units;
        Assert.Equal(70, points.Min(p => p.Y), 1.0);
        Assert.Equal(size.Height - 20, points.Max(p => p.Y), 1.0);
        Assert.Equal((size.Width - 20) / 2, (points[0].X + points[1].X) / 2, 1.0);
    }

    [Fact]
    public void Drag_keeps_the_place_under_the_finger_and_a_flick_glides_on()
    {
        var map = Map();
        using var host = Show(map);
        var robot = new GestureRobot(host);
        var place = map.FromView(200, 200);
        robot.PointerDown(200, 200);
        robot.PointerMoveTo(220, 200);
        robot.PointerMoveTo(260, 230);
        host.RenderFrame();
        var at = map.ToView(place.Latitude, place.Longitude);
        Assert.Equal(260, at.X, 1.0);
        Assert.Equal(230, at.Y, 1.0);
        robot.PointerHold(20);
        robot.PointerUp();

        robot.Pan(100, 200, 300, 200, 80, 6);
        var released = map.Center.Longitude;
        host.AdvanceFrames(20);
        Assert.True(map.Center.Longitude < released);
        host.AdvanceFrames(400);
        var rest = map.Center;
        host.AdvanceFrames(20);
        Assert.Equal(rest, map.Center);
    }

    [Fact]
    public void Wheel_pinch_and_double_tap_zoom_at_the_pointer()
    {
        var map = Map();
        using var host = Show(map);
        var robot = new GestureRobot(host);

        void Keeps(double x, double y, Action zoom, double levels)
        {
            var place = map.FromView(x, y);
            var before = map.Zoom;
            zoom();
            var at = map.ToView(place.Latitude, place.Longitude);
            Assert.Equal(before + levels, map.Zoom, 0.05);
            Assert.Equal(x, at.X, 1.0);
            Assert.Equal(y, at.Y, 1.0);
        }

        Keeps(100, 300, () => robot.WheelScroll(100, 300, 120), 0.25);
        Keeps(300, 100, () => robot.Pinch(300, 100, [2f]), 1);
        Keeps(120, 80, () =>
        {
            robot.Tap(120, 80);
            robot.Tap(120, 80);
            host.AdvanceFrames(60);
        }, 1);
    }

    [Fact]
    public void Two_fingers_down_without_pinch_data_do_not_drag()
    {
        var map = Map();
        using var host = Show(map);
        var center = map.Center;
        var args = new TouchActionEventArgs(2, TouchActionType.Moved, new System.Drawing.PointF(145, 300), null, 1)
        {
            NumberOfTouches = 2,
            Distance = new TouchActionEventArgs.DistanceInfo { Delta = new System.Drawing.PointF(-110, 0) },
        };
        map.ProcessGestures(SkiaGesturesParameters.Create(TouchActionResult.Panning, args, 1), GestureEventProcessingInfo.Empty);
        Assert.Equal(center, map.Center);
    }

    [Fact]
    public void Fly_to_and_the_keys_move_the_view()
    {
        var map = Map();
        using var host = Show(map);
        map.FlyTo(48.85, 2.35, 10);
        host.AdvanceFrames(60);
        Assert.Equal(48.85, map.Center.Latitude, 0.001);
        Assert.Equal(2.35, map.Center.Longitude, 0.001);
        Assert.Equal(10, map.Zoom);

        Assert.True(map.OnAccessibilityKey(InputKey.ArrowRight));
        Assert.True(map.Center.Longitude > 2.36);
        Assert.True(map.OnAccessibilityKey(InputKey.PageUp));
        host.AdvanceFrames(60);
        Assert.Equal(11, map.Zoom);
    }

    [Fact]
    public void A_still_map_takes_no_input()
    {
        var map = Map();
        map.InputTransparent = true;
        using var host = Show(map);
        var center = map.Center;
        new GestureRobot(host).Pan(100, 200, 300, 200);
        new GestureRobot(host).WheelScroll(100, 100, 120);
        Assert.Equal(center, map.Center);
        Assert.Null(map.AccessibilityRole);
    }

    [Fact]
    public void A_pin_is_tapped()
    {
        var map = Map();
        map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2) { Id = "home", Label = "Belgrade" }];
        MapPin? tapped = null;
        map.PinTapped += (_, pin) => tapped = pin;
        using var host = Show(map);
        var robot = new GestureRobot(host);
        robot.Tap(300, 300);
        Assert.Null(tapped);
        robot.Tap(200, 182);
        Assert.Equal("home", tapped?.Id);
    }

    [Fact]
    public void A_pin_under_the_mouse_is_told_once()
    {
        var map = Map();
        map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2) { Id = "home" }];
        var told = new List<string?>();
        map.PinHovered += (_, pin) => told.Add(pin?.Id);
        using var host = Show(map);
        var robot = new GestureRobot(host);
        robot.Hover(300, 300);
        robot.Hover(200, 182);
        robot.Hover(201, 183);
        robot.Hover(300, 300);
        Assert.Equal(["home", null], told);

        robot.Hover(200, 182);
        map.OnHover(false); // the mouse left the map
        Assert.Equal(["home", null, "home", null], told);
    }

    [Fact]
    public void A_label_goes_to_the_left_of_a_pin_at_the_right_edge()
    {
        var map = Map();
        var metersInPoint = 156543.03 * Math.Cos(Belgrade.Item1 * Math.PI / 180) / Math.Pow(2, map.Zoom);
        var east = 170 * metersInPoint / (111320 * Math.Cos(Belgrade.Item1 * Math.PI / 180));
        map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2 + east) { Label = "A long name" }];
        using var host = Show(map);
        Until(host, () => Pixel(host, 20, 20) == SKColors.Green);
        Assert.NotEqual(SKColors.Green, Pixel(host, 340, 180));
        Assert.Equal(SKColors.Green, Pixel(host, 395, 180));
    }

    [Fact]
    public void A_pin_shows_its_picture_and_the_dot_when_there_is_none()
    {
        var file = Path.Combine(Path.GetTempPath(), "pin-" + Guid.NewGuid().ToString("N") + ".png");
        using (var bitmap = new SKBitmap(64, 80))
        {
            bitmap.Erase(SKColors.Blue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(file, data.ToArray());
        }

        try
        {
            var map = Map();
            map.Pins =
            [
                new MapPin(Belgrade.Item1, Belgrade.Item2)
                {
                    Id = "home",
                    Address = "Knez Mihailova 1",
                    Icon = new PinIcon(file, 32, 40),
                },
            ];
            MapPin? tapped = null;
            map.PinTapped += (_, pin) => tapped = pin;
            var loaded = false;
            map.TilesLoaded += (_, _) => loaded = true;
            using var host = Show(map);
            Until(host, () => loaded); // the picture is waited for too
            host.RenderFrame();
            Assert.Equal(SKColors.Blue, Pixel(host, 200, 165));
            Assert.Equal(SKColors.Blue, Pixel(host, 187, 197));
            Assert.Equal(SKColors.Green, Pixel(host, 200, 203));

            var robot = new GestureRobot(host);
            robot.Tap(220, 180);
            Assert.Null(tapped);
            robot.Tap(187, 197);
            Assert.Equal("Knez Mihailova 1", tapped?.Address);

            loaded = false;
            map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2) { Icon = new PinIcon(file + ".none", 32, 40) }];
            Until(host, () => loaded);
            host.RenderFrame();
            var red = Color.Parse("#E53935").ToSKColor();
            Assert.Equal(red, Pixel(host, 200, 182));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Tiles_loaded_is_told_when_a_new_pin_picture_ends_loading_before_the_next_frame()
    {
        var map = Map();
        var loaded = 0;
        map.TilesLoaded += (_, _) => Interlocked.Increment(ref loaded);
        using var host = Show(map);
        Until(host, () => loaded > 0);

        loaded = 0;
        map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2) { Icon = new PinIcon(Path.Combine(Path.GetTempPath(), "no-such-pin.png"), 32, 40) }];
        Thread.Sleep(500); // no frame while it loads
        Until(host, () => loaded > 0);
        host.AdvanceFrames(5);
        Assert.Equal(1, loaded);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_control_as_a_pin_moves_with_the_map_and_takes_its_taps_first(float scale)
    {
        var clicks = 0;
        var ups = 0;
        SkiaButton? button = null;
        var card = new SkiaShape
        {
            BackgroundColor = Colors.Blue,
            WidthRequest = 100,
            HeightRequest = 60,
            UseCache = SkiaCacheType.Image,
            Children = new List<SkiaControl>
            {
                new SkiaButton("Go")
                {
                    WidthRequest = 40,
                    HeightRequest = 20,
                    HorizontalOptions = LayoutOptions.End,
                    VerticalOptions = LayoutOptions.End,
                    AccessibilityRole = "button",
                    Clicked = (_, _) => clicks++,
                    Released = (_, _) => ups++,
                }.Assign(out button),
            },
        };
        var map = Map();
        map.Pins = [new MapPin(Belgrade.Item1, Belgrade.Item2) { Id = "card", View = card }];
        MapPin? tapped = null;
        map.PinTapped += (_, pin) => tapped = pin;
        using var host = Show(map, scale, (int)(400 * scale)); // 400 x 400 points
        host.Canvas.AccessibilityManager.MinUpdateIntervalMs = 0;

        int Px(double points) => (int)(points * scale);
        Assert.Equal(SKColors.Blue, Pixel(host, Px(155), Px(145)));
        Assert.Equal(SKColors.Blue, Pixel(host, Px(155), Px(195)));
        Assert.NotEqual(SKColors.Blue, Pixel(host, Px(155), Px(205)));
        Assert.Equal(400 * scale, map.DrawingRect.Width);

        var robot = new GestureRobot(host);
        robot.Tap(230, 190);
        Assert.Equal(1, clicks);
        Assert.Null(tapped);
        robot.Tap(160, 150);
        Assert.Equal("card", tapped?.Id);
        Assert.Equal(1, clicks);

        // a drag that starts on the button moves the map and lets the button go
        tapped = null;
        ups = 0;
        map.Fling = false;
        robot.Pan(230, 190, 130, 290, 80, 8);
        host.AdvanceFrames(2);
        Assert.False(button!.IsPressed);
        Assert.True(ups > 0);
        Assert.Equal(1, clicks);
        var at = map.ToView(Belgrade.Item1, Belgrade.Item2);
        Assert.InRange(at.X, 95, 115);
        Assert.InRange(at.Y, 285, 305);
        Assert.Equal(SKColors.Blue, Pixel(host, Px(at.X - 45), Px(at.Y - 55)));

        // still tapped where it is now
        robot.Tap(at.X + 30, at.Y - 10);
        Assert.Equal(2, clicks);
        Assert.Contains(host.Canvas.AccessibilityManager.Snapshot, node => node.Role == "button");

        map.Pins = [];
        host.RenderFrame();
        Assert.Null(card.Parent);
        Assert.NotEqual(SKColors.Blue, Pixel(host, Px(at.X - 45), Px(at.Y - 55)));
    }

    [Fact]
    public void The_app_draws_the_tiles_itself()
    {
        var sharp = false;
        _server.Answer = uri => sharp || !uri.Contains("/13/") ? Tile(SKColors.Green) : new HttpResponseMessage(HttpStatusCode.NotFound);
        var places = new List<SKRect>();
        using var blue = new SKPaint { Color = SKColors.Blue };
        var map = new SkiaMap(new TileSource("https://tiles.test/{z}/{x}/{y}.png", "Tests/1.0", null)
        {
            RenderTile = (canvas, _, place) =>
            {
                places.Add(place);
                canvas.DrawRect(place, blue);
            },
        })
        {
            Center = Belgrade,
            Zoom = 12,
        };
        bool? loaded = null;
        map.TilesLoaded += (_, all) => loaded = all;
        using var host = Show(map);
        Until(host, () => loaded == true);
        host.RenderFrame();
        Assert.Equal(SKColors.Blue, Pixel(host, 5, 5));

        // closer, only the coarser tiles are here: whole ones, twice as big
        loaded = null;
        map.Zoom = 13;
        Until(host, () => loaded == false);
        places.Clear();
        host.RenderFrame();
        Assert.NotEmpty(places);
        Assert.All(places, place => Assert.Equal(512, place.Width));
        Assert.Equal(SKColors.Blue, Pixel(host, 5, 5));
        Assert.Equal(SKColors.Blue, Pixel(host, 395, 395));
    }

    [Fact]
    public void A_line_across_the_date_line_takes_the_short_way()
    {
        var units = MapLayer.Unwrap([(0, 179), (0, -179), (0, 178)]);
        Assert.Equal(2 / 360.0, units[1].X - units[0].X, 1e-9);
        Assert.Equal(-3 / 360.0, units[2].X - units[1].X, 1e-9);
    }

    [Fact]
    public void Color_filter_recolors_the_tiles_only()
    {
        var map = Map();
        map.TilesColorFilter = SKColorFilter.CreateBlendMode(SKColors.Blue, SKBlendMode.Src);
        var loaded = false;
        map.TilesLoaded += (_, _) => loaded = true;
        using var host = Show(map);
        Until(host, () => loaded);
        host.RenderFrame();
        Assert.Equal(SKColors.Blue, Pixel(host, 5, 5));
        Assert.NotEqual(SKColors.Blue, Pixel(host, 397, 397));
    }

    [Fact]
    public async Task Draws_off_screen_without_a_canvas()
    {
        var map = Map();
        var ready = new TaskCompletionSource<bool>();
        map.TilesLoaded += (_, all) => ready.TrySetResult(all);
        using var surface = SKSurface.Create(new SKImageInfo(300, 200));

        void Draw()
        {
            map.Measure(300, 200, 1);
            map.Arrange(new SKRect(0, 0, 300, 200), 300, 200, 1);
            map.Render(new DrawingContext(new SkiaDrawingContext
            {
                Canvas = surface.Canvas,
                Surface = surface,
                Width = 300,
                Height = 200,
            }, new SKRect(0, 0, 300, 200), 1));
        }

        Draw();
        Assert.True(await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Draw();

        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal(SKColors.Green, bitmap.GetPixel(5, 5));
    }

    [Fact]
    public void Tiles_are_kept_on_disk_and_an_old_one_shows_without_network()
    {
        SkiaImageManager.UseDiskCache = true;
        var folder = SkiaImageManager.DiskCacheFolder;
        SkiaImageManager.DiskCacheFolder = Path.Combine(Path.GetTempPath(), "maptiles-" + Guid.NewGuid().ToString("N"));
        try
        {
            void Load(bool expected)
            {
                MapTiles.Clear();
                var map = Map();
                bool? loaded = null;
                map.TilesLoaded += (_, all) => loaded = all;
                using var host = Show(map);
                Until(host, () => loaded != null);
                Assert.Equal(expected, loaded);
            }

            Load(true);
            var asked = _server.Asked.Count;
            Load(true);
            Assert.Equal(asked, _server.Asked.Count);

            foreach (var file in Directory.GetFiles(SkiaImageManager.DiskCacheFolder))
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-8));
            _server.Answer = _ => throw new HttpRequestException("no network");
            Load(true);
            Assert.True(_server.Asked.Count > asked);
        }
        finally
        {
            SkiaImageManager.ClearDiskCache();
            SkiaImageManager.DiskCacheFolder = folder;
        }
    }
}
