using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Models;
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi.Maps;

/// <summary>
/// A map drawn on the canvas: tiles of any slippy-map server (<see cref="TileSource.OpenStreetMap"/>), lines and areas
/// (<see cref="Layers"/>), pins. Drag, fling, pinch, wheel, double tap; with the keyboard the arrows move, PageUp and
/// PageDown zoom, Home shows the fitted places again. A still map: InputTransparent = true.
/// </summary>
public class SkiaMap : SkiaControl
{
    private const int ParallelLoads = 6;

    private const double FlyMs = 700;

    private const double DoubleTapMs = 300;

    /// <summary>The arrow keys move the view this many points.</summary>
    private const double KeyStep = 80;

    /// <summary>Zoom levels of one wheel notch.</summary>
    private const double WheelStep = 0.25;

    private const float PinHit = 22;

    private const float PinRise = 18;

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly SKPaint _tilePaint = new();

    private readonly object _sync = new();

    private readonly HashSet<TileKey> _loading = new();

    private List<TileKey> _wanted = new();

    private List<TileKey> _wantedNext = new();

    private readonly VelocityAccumulator _velocity = new();

    private ActionOnTickAnimator _ticker;

    private Action<double, double> _motion;

    private long _motionStart;

    private long _motionLast;

    /// <summary>The view's middle, unit coordinates.</summary>
    private (double X, double Y) _center = (0.5, 0.5);

    private double _zoom = 2;

    private (double Left, double Top, double Right, double Bottom)? _fit;

    private double _fitPadding;

    private bool _moved;

    private SKSize _size;

    private SKRect _credit;

    private bool? _isLoading;

    private long _retryAt;

    private long _lastTap;

    private bool _dragged;

    private bool _pinched;

    public SkiaMap()
    {
        BackgroundColor = Color.Parse("#AAD3DF"); // OpenStreetMap's water, seen until tiles arrive
        HorizontalOptions = LayoutOptions.Fill;
        VerticalOptions = LayoutOptions.Fill;
    }

    public SkiaMap(TileSource source) : this()
    {
        Source = source;
    }

    #region PROPERTIES

    public static readonly BindableProperty SourceProperty = BindableProperty.Create(nameof(Source),
        typeof(TileSource), typeof(SkiaMap), null,
        propertyChanged: (control, _, _) => ((SkiaMap)control).OnSourceChanged());

    /// <summary>Where the tiles come from.</summary>
    public TileSource Source
    {
        get => (TileSource)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public static readonly BindableProperty LayersProperty = BindableProperty.Create(nameof(Layers),
        typeof(IReadOnlyList<MapLayer>), typeof(SkiaMap), null,
        propertyChanged: (control, _, _) => ((SkiaMap)control).Update());

    /// <summary>Lines and areas over the tiles, under the pins, the first at the bottom. Set a new list to change them.</summary>
    public IReadOnlyList<MapLayer> Layers
    {
        get => (IReadOnlyList<MapLayer>)GetValue(LayersProperty);
        set => SetValue(LayersProperty, value);
    }

    public static readonly BindableProperty PinsProperty = BindableProperty.Create(nameof(Pins),
        typeof(IReadOnlyList<MapPin>), typeof(SkiaMap), null,
        propertyChanged: (control, _, _) => ((SkiaMap)control).Update());

    /// <summary>Set a new list to change them.</summary>
    public IReadOnlyList<MapPin> Pins
    {
        get => (IReadOnlyList<MapPin>)GetValue(PinsProperty);
        set => SetValue(PinsProperty, value);
    }

    /// <summary>The place in the middle of the view. Setting it jumps there, see <see cref="FlyTo"/> to glide.</summary>
    public (double Latitude, double Longitude) Center
    {
        get => MapMath.FromUnit(_center.X, _center.Y);
        set
        {
            StopMotion();
            _moved = true;
            SetView(MapMath.ToUnit(value.Latitude, value.Longitude), _zoom);
        }
    }

    /// <summary>0 = the whole world in one tile of 256 points, each level doubles it; fractions allowed.</summary>
    public double Zoom
    {
        get => _zoom;
        set
        {
            StopMotion();
            _moved = true;
            SetView(_center, value);
        }
    }

    private double? _minZoom;

    /// <summary>The farthest the view goes. Default: the lowest level of the source.</summary>
    public double MinZoom
    {
        get => _minZoom ?? Source?.MinZoom ?? 0;
        set
        {
            _minZoom = value;
            SetView(_center, _zoom);
        }
    }

    private double? _maxZoom;

    /// <summary>The closest the view goes. Default: the highest level of the source and 2 more of enlarged tiles.</summary>
    public double MaxZoom
    {
        get => _maxZoom ?? (Source?.MaxZoom ?? 19) + 2;
        set
        {
            _maxZoom = value;
            SetView(_center, _zoom);
        }
    }

    /// <summary>A drag let go keeps the map gliding, slowing down.</summary>
    public bool Fling { get; set; } = true;

    /// <summary>
    /// How many tile pixels go into one point, for the choice of the tile level. 0 (default) = as many as the screen has:
    /// the sharpest tiles. Lower values take coarser tiles: bigger street names and fewer requests on a dense screen.
    /// 1 = the level nearest to <see cref="Zoom"/>, 1.41 = <see cref="Zoom"/> rounded up.
    /// </summary>
    public double TilesDensity
    {
        get => _tilesDensity;
        set
        {
            if (_tilesDensity == value)
                return;

            _tilesDensity = value;
            Update();
        }
    }

    private double _tilesDensity;

    /// <summary>Recolors the tiles only: a dark map, a gray one, a tint in the colors of the app.</summary>
    public SKColorFilter TilesColorFilter
    {
        get => _tilePaint.ColorFilter;
        set
        {
            _tilePaint.ColorFilter = value;
            Update();
        }
    }

    /// <summary>Font of the credit and the pin labels, null = the app's default font.</summary>
    public string FontFamily { get; set; }

    /// <summary>Tiles of the view are on their way.</summary>
    public bool IsLoading => _isLoading == true;

    #endregion

    #region EVENTS

    /// <summary>The view moved or zoomed.</summary>
    public event EventHandler Moved;

    public event EventHandler<MapPin> PinTapped;

    /// <summary>
    /// Nothing is loading any more: true = every tile of the view is here, false = some failed (they are asked for again
    /// while the map is on screen). Take a picture of the map from the next drawing on. May come from a background thread.
    /// </summary>
    public event EventHandler<bool> TilesLoaded;

    #endregion

    #region VIEW

    /// <summary>
    /// Shows all these places with <paramref name="padding"/> points of room around them, and again whenever the map
    /// changes its size, until the view is moved.
    /// </summary>
    public void Fit(IEnumerable<(double Latitude, double Longitude)> places, double padding = 24)
    {
        var units = MapLayer.Unwrap(places);
        if (units.Length == 0)
            return;

        StopMotion();
        _fit = (units.Min(p => p.X), units.Min(p => p.Y), units.Max(p => p.X), units.Max(p => p.Y));
        _fitPadding = padding;
        _moved = false;
        _isLoading = null; // told again, also when every tile is here already
        ShowFit();
        Update();
    }

    /// <summary>Glides to a place and zoom.</summary>
    public void FlyTo(double latitude, double longitude, double zoom)
    {
        _moved = true;
        Fly(MapMath.ToUnit(latitude, longitude), zoom);
    }

    /// <summary>The point of the view, in points from its top left, where a place is.</summary>
    public SKPoint ToView(double latitude, double longitude)
    {
        var (x, y) = ToPixels(latitude, longitude);
        return new SKPoint((float)((x + _size.Width / 2) / RenderingScale), (float)((y + _size.Height / 2) / RenderingScale));
    }

    /// <summary>The place under a point of the view, in points from its top left.</summary>
    public (double Latitude, double Longitude) FromView(double x, double y)
    {
        var world = World(_zoom);
        return MapMath.FromUnit(
            MapMath.Wrap(_center.X + (x * RenderingScale - _size.Width / 2) / world),
            Math.Clamp(_center.Y + (y * RenderingScale - _size.Height / 2) / world, 0, 1));
    }

    /// <summary>Pixels of the whole world.</summary>
    private double World(double zoom) => MapMath.TileSide * Math.Pow(2, zoom) * RenderingScale;

    /// <summary>Pixels from the middle of the view, to the nearest copy of the place.</summary>
    private (double X, double Y) ToPixels(double latitude, double longitude)
    {
        var world = World(_zoom);
        var (x, y) = MapMath.ToUnit(latitude, longitude);
        var left = x - _center.X;
        return ((left - Math.Round(left)) * world, (y - _center.Y) * world);
    }

    private void SetView((double X, double Y) center, double zoom)
    {
        zoom = Math.Clamp(zoom, MinZoom, Math.Max(MinZoom, MaxZoom));
        // no gap above the north pole or under the south one
        var half = Math.Min(0.5, _size.Height / 2 / World(zoom));
        center = (MapMath.Wrap(center.X), Math.Clamp(center.Y, half, 1 - half));
        if (center == _center && zoom == _zoom)
            return;

        _center = center;
        _zoom = zoom;
        Moved?.Invoke(this, EventArgs.Empty);
        Update();
    }

    private void ShowFit()
    {
        if (_fit is not { } fit || _size.Width <= 0 || _size.Height <= 0)
            return;

        var room = 2 * _fitPadding * RenderingScale;
        var world = Math.Min(
            Math.Max(1, _size.Width - room) / Math.Max(fit.Right - fit.Left, 1e-9),
            Math.Max(1, _size.Height - room) / Math.Max(fit.Bottom - fit.Top, 1e-9));
        var zoom = Math.Log2(world / (MapMath.TileSide * RenderingScale));
        // one place alone would end at the closest zoom, on enlarged tiles
        zoom = Math.Min(zoom, Source?.MaxZoom ?? 19);
        SetView(((fit.Left + fit.Right) / 2, (fit.Top + fit.Bottom) / 2), zoom);
    }

    private void OnSourceChanged()
    {
        _isLoading = null;
        SetView(_center, _zoom);
        Update();
    }

    /// <summary>Moves the view by pixels.</summary>
    private void Pan(double x, double y)
    {
        var world = World(_zoom);
        SetView((_center.X - x / world, _center.Y - y / world), _zoom);
    }

    /// <summary>Adds zoom levels, the place under the point (pixels from the middle of the view) stays there.</summary>
    private void ZoomAt(double levels, SKPoint at)
    {
        var (center, zoom) = ZoomedAt(levels, at);
        SetView(center, zoom);
    }

    private ((double X, double Y) Center, double Zoom) ZoomedAt(double levels, SKPoint at)
    {
        var zoom = Math.Clamp(_zoom + levels, MinZoom, Math.Max(MinZoom, MaxZoom));
        var shift = 1 / World(_zoom) - 1 / World(zoom);
        return ((_center.X + at.X * shift, _center.Y + at.Y * shift), zoom);
    }

    #endregion

    #region MOTION

    private void Fly((double X, double Y) to, double zoom)
    {
        var from = _center;
        var fromZoom = _zoom;
        zoom = Math.Clamp(zoom, MinZoom, Math.Max(MinZoom, MaxZoom));
        to.X += Math.Round(from.X - to.X); // the short way round
        StartMotion((ms, _) =>
        {
            var part = Math.Min(1, ms / FlyMs);
            var eased = 1 - Math.Pow(1 - part, 3);
            SetView((from.X + (to.X - from.X) * eased, from.Y + (to.Y - from.Y) * eased),
                fromZoom + (zoom - fromZoom) * eased);
            if (part >= 1)
                StopMotion();
        });
    }

    /// <param name="speed">Pixels per second.</param>
    private void Glide(Vector2 speed)
    {
        StartMotion((_, seconds) =>
        {
            Pan(speed.X * seconds, speed.Y * seconds);
            speed *= (float)Math.Pow(0.05, seconds); // 95% of the speed is gone after a second
            if (speed.Length() < 15 * RenderingScale)
                StopMotion();
        });
    }

    /// <param name="motion">Called every frame with the milliseconds since the start and the seconds since the last frame.</param>
    private void StartMotion(Action<double, double> motion)
    {
        _motion = motion;
        _motionStart = 0;
        _ticker ??= new ActionOnTickAnimator(this, Tick);
        if (!_ticker.IsRunning)
            _ticker.Start();
    }

    private void StopMotion()
    {
        _motion = null;
        if (_ticker?.IsRunning == true)
            _ticker.Stop();
    }

    private void Tick(long nanos)
    {
        if (_motionStart == 0)
            _motionStart = _motionLast = nanos;

        var seconds = Math.Clamp((nanos - _motionLast) / 1e9, 0, 0.1);
        _motionLast = nanos;
        _motion?.Invoke((nanos - _motionStart) / 1e6, seconds);
        if (_motion != null)
            Update(); // also when this step was too small to move
    }

    #endregion

    #region DRAWING

    protected override void Paint(DrawingContext ctx)
    {
        base.Paint(ctx);

        var area = ctx.Destination;
        if (area.Width <= 0 || area.Height <= 0)
            return;

        if (_size != area.Size)
        {
            _size = area.Size;
            if (_fit != null && !_moved)
                ShowFit();
            else
                SetView(_center, _zoom);
        }

        var canvas = ctx.Context.Canvas;
        var scale = (float)RenderingScale;
        var saved = canvas.Save();
        canvas.ClipRect(area);
        DrawTiles(canvas, area);
        if (Layers is { } layers)
        {
            var world = World(_zoom);
            foreach (var layer in layers)
                layer.Draw(canvas, area, _center, world, layer.Margin * scale, scale);
        }

        using var font = new SKFont(string.IsNullOrEmpty(FontFamily)
            ? SkiaFontManager.DefaultTypeface
            : SkiaFontManager.Instance.GetFont(FontFamily), 11 * scale);
        font.Subpixel = true;
        DrawPins(canvas, area, font, scale);
        DrawCredit(canvas, area, font, scale);
        canvas.RestoreToCount(saved);

        LoadNext();
        RetryLater();
    }

    private void DrawTiles(SKCanvas canvas, SKRect area)
    {
        _wantedNext.Clear();
        if (Source is { } source)
        {
            // a dense screen takes the level whose pixels match its own
            var density = _tilesDensity > 0 ? _tilesDensity : RenderingScale;
            var level = Math.Clamp((int)Math.Round(_zoom + Math.Log2(density)), source.MinZoom, source.MaxZoom);
            var count = 1 << level;
            var size = World(_zoom) / count;
            var left = _center.X * count - area.Width / 2 / size;
            var top = _center.Y * count - area.Height / 2 / size;
            var lastX = (int)Math.Ceiling(left + area.Width / size) - 1;
            var lastY = Math.Min(count, (int)Math.Ceiling(top + area.Height / size)) - 1;
            for (var y = Math.Max(0, (int)Math.Floor(top)); y <= lastY; y++)
            for (var x = (int)Math.Floor(left); x <= lastX; x++)
            {
                // whole pixels: no seams between neighbours
                var place = new SKRect(
                    (float)Math.Round(area.Left + (x - left) * size),
                    (float)Math.Round(area.Top + (y - top) * size),
                    (float)Math.Round(area.Left + (x + 1 - left) * size),
                    (float)Math.Round(area.Top + (y + 1 - top) * size));
                var tile = new TileKey(level, (x % count + count) % count, y);
                if (MapTiles.Find(source, tile) is { } image)
                {
                    canvas.DrawImage(image, place, Smooth, _tilePaint);
                    continue;
                }

                if (!_wantedNext.Contains(tile)) // a far view shows the world more than once
                    _wantedNext.Add(tile);
                DrawStandIn(canvas, source, tile, place);
            }

            if (_wantedNext.Count > 1)
            {
                var (middleX, middleY) = (_center.X * count - 0.5, _center.Y * count - 0.5);
                _wantedNext.Sort((a, b) => FromMiddle(a).CompareTo(FromMiddle(b)));

                double FromMiddle(TileKey tile)
                {
                    return (tile.X - middleX) * (tile.X - middleX) + (tile.Y - middleY) * (tile.Y - middleY);
                }
            }
        }

        lock (_sync)
            (_wanted, _wantedNext) = (_wantedNext, _wanted);
    }

    /// <summary>Until the tile arrives: its part of a coarser one, over it the finer ones already here.</summary>
    private void DrawStandIn(SKCanvas canvas, TileSource source, TileKey tile, SKRect place)
    {
        var parent = tile;
        for (var parts = 2; parent.Z > source.MinZoom && parts <= 16; parts *= 2)
        {
            parent = parent.Parent;
            if (MapTiles.Find(source, parent) is not { } image)
                continue;

            var side = (float)image.Width / parts;
            canvas.DrawImage(image, SKRect.Create(tile.X % parts * side, tile.Y % parts * side, side, side), place,
                Smooth, _tilePaint);
            break;
        }

        if (tile.Z >= source.MaxZoom)
            return;

        for (var i = 0; i < 4; i++)
        {
            if (MapTiles.Find(source, new TileKey(tile.Z + 1, tile.X * 2 + i % 2, tile.Y * 2 + i / 2)) is not { } image)
                continue;

            var (halfX, halfY) = (MathF.Round(place.MidX), MathF.Round(place.MidY));
            canvas.DrawImage(image, new SKRect(
                i % 2 == 0 ? place.Left : halfX,
                i / 2 == 0 ? place.Top : halfY,
                i % 2 == 0 ? halfX : place.Right,
                i / 2 == 0 ? halfY : place.Bottom), Smooth, _tilePaint);
        }
    }

    private void DrawPins(SKCanvas canvas, SKRect area, SKFont font, float scale)
    {
        if (Pins is not { Count: > 0 } pins)
            return;

        using var fill = new SKPaint
        {
            IsAntialias = true,
        };
        using var line = new SKPaint
        {
            IsAntialias = true,
            IsStroke = true,
        };
        foreach (var pin in pins.Where(pin => pin.IsVisible).OrderBy(pin => pin.ZIndex))
        {
            var (x, y) = ToPixels(pin.Latitude, pin.Longitude);
            var at = new SKPoint((float)(area.MidX + x), (float)(area.MidY + y));
            var dot = new SKPoint(at.X, at.Y - PinRise * scale);

            line.Color = pin.Color.ToSKColor();
            line.StrokeWidth = 3 * scale;
            canvas.DrawLine(at, new SKPoint(at.X, at.Y - 12 * scale), line);
            fill.Color = line.Color;
            canvas.DrawCircle(dot, 8 * scale, fill);
            line.Color = SKColors.White;
            line.StrokeWidth = 2 * scale;
            canvas.DrawCircle(dot, 8 * scale, line);

            if (!string.IsNullOrEmpty(pin.Label))
            {
                var box = SKRect.Create(at.X + 12 * scale, at.Y - 28 * scale,
                    font.MeasureText(pin.Label) + 10 * scale, 18 * scale);
                fill.Color = SKColors.White.WithAlpha(230);
                canvas.DrawRoundRect(box, 4 * scale, 4 * scale, fill);
                fill.Color = new SKColor(0x21, 0x21, 0x21);
                canvas.DrawText(pin.Label, box.Left + 5 * scale, box.Bottom - 5 * scale, SKTextAlign.Left, font, fill);
            }
        }
    }

    private void DrawCredit(SKCanvas canvas, SKRect area, SKFont font, float scale)
    {
        _credit = SKRect.Empty;
        if (Source?.Attribution is not { Length: > 0 } text)
            return;

        var pad = 4 * scale;
        var size = new SKSize(font.MeasureText(text) + 2 * pad, 11 * scale + 2 * pad);
        var box = SKRect.Create(area.Right - size.Width, area.Bottom - size.Height, size.Width, size.Height);
        using var paint = new SKPaint
        {
            Color = SKColors.White.WithAlpha(200),
        };
        canvas.DrawRect(box, paint);
        paint.IsAntialias = true;
        paint.Color = new SKColor(0x33, 0x33, 0x33);
        canvas.DrawText(text, box.Left + pad, box.Bottom - pad - scale, SKTextAlign.Left, font, paint);

        // from the middle of the view, as the taps come
        _credit = SKRect.Create(box.Left - area.MidX, box.Top - area.MidY, box.Width, box.Height);
    }

    #endregion

    #region LOADING

    private void LoadNext()
    {
        if (Source is not { } source)
            return;

        List<TileKey> start = null;
        bool loading, complete;
        lock (_sync)
        {
            foreach (var tile in _wanted)
            {
                if (_loading.Count >= ParallelLoads)
                    break;
                if (MapTiles.RetryInMs(source, tile) == 0 && _loading.Add(tile))
                    (start ??= new()).Add(tile);
            }

            loading = _loading.Count > 0;
            complete = _wanted.Count == 0;
            if (_isLoading == loading)
                loading = true; // nothing to tell
            else
                _isLoading = loading;
        }

        if (start != null)
        {
            foreach (var tile in start)
                _ = Load(source, tile);
        }

        if (!loading)
            TilesLoaded?.Invoke(this, complete);
    }

    private async Task Load(TileSource source, TileKey tile)
    {
        var loaded = await MapTiles.Load(source, tile).ConfigureAwait(false);
        lock (_sync)
        {
            _loading.Remove(tile);
            if (loaded)
                _wanted.Remove(tile);
        }

        if (IsDisposed || IsDisposing)
            return;

        Update();
        LoadNext(); // a map drawn off screen has no next frame to do it
    }

    /// <summary>The frame for the soonest retry of a failed tile.</summary>
    private void RetryLater()
    {
        if (Source is not { } source || Superview == null)
            return;

        var wait = long.MaxValue;
        lock (_sync)
        {
            foreach (var tile in _wanted)
            {
                if (MapTiles.RetryInMs(source, tile) is > 0 and var ms && ms < wait)
                    wait = ms;
            }
        }

        var now = Environment.TickCount64;
        if (wait == long.MaxValue || _retryAt > now && _retryAt <= now + wait)
            return;

        _retryAt = now + wait;
        _ = Redraw();

        async Task Redraw()
        {
            await Task.Delay((int)wait + 1).ConfigureAwait(false);
            if (!IsDisposed && !IsDisposing)
                Update();
        }
    }

    #endregion

    #region INPUT

    public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        switch (args.Type)
        {
            case TouchActionResult.Down:
                StopMotion(); // a finger put down catches a moving map
                _velocity.Clear();
                if (args.Event.NumberOfTouches < 2)
                    _dragged = _pinched = false;
                return this;

            case TouchActionResult.Panning when args.Event.Manipulation is { } pinch:
                _pinched = true;
                _moved = true;
                Pan(pinch.Center.X - pinch.PreviousCenter.X, pinch.Center.Y - pinch.PreviousCenter.Y);
                if (pinch.Scale > -1)
                    ZoomAt(Math.Log2(1 + pinch.Scale), FromMiddle(pinch.Center, apply));
                return this;

            case TouchActionResult.Panning when args.Event.NumberOfTouches > 1:
                // a pinch about to start: the moves come from one finger, then the other, a delta between them is no drag
                _pinched = true;
                return this;

            case TouchActionResult.Panning:
                if (!_pinched) // the finger left after a pinch does not drag
                {
                    _dragged = true;
                    _moved = true;
                    var velocity = args.Event.Distance.Velocity;
                    _velocity.CaptureVelocity(new Vector2(velocity.X, velocity.Y), args.ArrivedTimeNanos);
                    Pan(args.Event.Distance.Delta.X, args.Event.Distance.Delta.Y);
                }

                return this;

            case TouchActionResult.Up:
                if (_dragged && Fling)
                {
                    var speed = _velocity.CalculateFinalVelocity((float)(8000 * RenderingScale));
                    if (speed.Length() > 100 * RenderingScale)
                        Glide(speed);
                }

                _dragged = false;
                break;

            case TouchActionResult.Wheel when !args.Event.Wheel.IsHorizontal:
                StopMotion();
                _moved = true;
                var perNotch = Superview?.WheelDeltaPerNotch ?? 0;
                var notches = perNotch > 0 ? args.Event.Wheel.Delta / perNotch : Math.Sign(args.Event.Wheel.Delta);
                // a touchpad pinch comes as many small wheel events
                var step = args.Event.Wheel.IsZoom && Math.Abs(notches) < 0.5 ? WheelStep * 5 : WheelStep;
                ZoomAt(notches * step, FromMiddle(args.Event.Wheel.Center, apply));
                return this;

            case TouchActionResult.Tapped:
                if (Tap(FromMiddle(args.Event.Location, apply)))
                    return this;
                break;
        }

        return base.ProcessGestures(args, apply);
    }

    private bool Tap(SKPoint at)
    {
        if (_credit.Contains(at) && Source?.AttributionLink is { Length: > 0 } link)
        {

#if !NOPLATFORM

            Super.OpenLink(link);

#endif

            return true;
        }

        if (PinAt(at) is { } pin)
        {
            _lastTap = 0;
            PinTapped?.Invoke(this, pin);
            return true;
        }

        var now = Stopwatch.GetTimestamp();
        if (_lastTap != 0 && Stopwatch.GetElapsedTime(_lastTap, now).TotalMilliseconds < DoubleTapMs)
        {
            _lastTap = 0;
            _moved = true;
            var (center, zoom) = ZoomedAt(1, at);
            Fly(center, zoom);
            return true;
        }

        _lastTap = now;
        return false;
    }

    private MapPin PinAt(SKPoint at)
    {
        if (PinTapped == null || Pins == null)
            return null;

        var scale = RenderingScale;
        // drawn last = on top = first here
        return Pins.Where(pin => pin.IsVisible).OrderBy(pin => pin.ZIndex).LastOrDefault(pin =>
        {
            var (x, y) = ToPixels(pin.Latitude, pin.Longitude);
            return Math.Pow(at.X - x, 2) + Math.Pow(at.Y - y + PinRise * scale, 2) <= Math.Pow(PinHit * scale, 2);
        });
    }

    /// <summary>Pixels from the middle of the view.</summary>
    private SKPoint FromMiddle(System.Drawing.PointF location, GestureEventProcessingInfo apply)
    {
        var point = TranslateInputOffsetToPixels(location, apply.ChildOffset);
        return new SKPoint(point.X - DrawingRect.MidX, point.Y - DrawingRect.MidY);
    }

    // with this role a screen reader leaves the arrow keys to the map
    protected override string GetDefaultAccessibilityRole() => InputTransparent ? null : "application";

    protected override string DefaultAccessibilityLabel() => "Map";

    protected override bool DefaultAccessibilityCanInteract() => !InputTransparent;

    public override bool OnAccessibilityKey(InputKey key)
    {
        var step = KeyStep * RenderingScale;
        switch (key)
        {
            case InputKey.ArrowLeft:
                return ByKey(step, 0);

            case InputKey.ArrowRight:
                return ByKey(-step, 0);

            case InputKey.ArrowUp:
                return ByKey(0, step);

            case InputKey.ArrowDown:
                return ByKey(0, -step);

            case InputKey.PageUp:
            case InputKey.PageDown:
                _moved = true;
                Fly(_center, Math.Round(_zoom) + (key == InputKey.PageUp ? 1 : -1));
                return true;

            case InputKey.Home when _fit != null:
                StopMotion();
                _moved = false;
                ShowFit();
                return true;

            default:
                return false;
        }
    }

    private bool ByKey(double x, double y)
    {
        StopMotion();
        _moved = true;
        Pan(x, y);
        return true;
    }

    #endregion

    public override void OnDisposing()
    {
        StopMotion();
        base.OnDisposing();
        _tilePaint.Dispose();
    }
}
