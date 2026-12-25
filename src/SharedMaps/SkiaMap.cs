using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using AppoMobi.Gestures;
using DrawnUi.Draw;
using DrawnUi.Infrastructure.Xaml;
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

    /// <summary>A control of a pin this far out of view, in points, is still drawn: its shadow may reach in.</summary>
    private const float PinViewMargin = 64;

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);

    /// <summary>For pictures drawn much smaller than they are.</summary>
    private static readonly SKSamplingOptions Shrunk = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private readonly SKPaint _tilePaint = new();

    private readonly object _sync = new();

    private readonly HashSet<TileKey> _loading = new();

    private List<TileKey> _wanted = new();

    private List<TileKey> _wantedNext = new();

    /// <summary>Pictures of the pins by source, null = on its way.</summary>
    private readonly Dictionary<string, SKImage> _icons = new();

    /// <summary>Sources that gave no picture: their pins show the dot.</summary>
    private readonly HashSet<string> _iconsFailed = new();

    private readonly VelocityAccumulator _velocity = new();

    private ActionOnTickAnimator _ticker;

    private Action<double, double> _motion;

    private long _motionStart;

    private long _motionLast;

    /// <summary>The view's middle, unit coordinates.</summary>
    private (double X, double Y) _center = (0.5, 0.5);

    private double _zoom = 2;

    private (double Left, double Top, double Right, double Bottom)? _fit;

    private Thickness _fitPadding;

    private bool _moved;

    private SKSize _size;

    private SKRect _credit;

    private MapPin _hoveredPin;

    private bool? _isLoading;

    private long _retryAt;

    private long _lastTap;

    private bool _dragged;

    private bool _pinched;

    /// <summary>What took the finger inside the control of a pin.</summary>
    private ISkiaGestureListener _pressed;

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
        propertyChanged: (control, before, _) => ((SkiaMap)control).OnPinsChanged((IReadOnlyList<MapPin>)before));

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

    /// <summary>Text color of the credit and the pin labels.</summary>
    public Color LabelColor
    {
        get => _labelColor;
        set
        {
            _labelColor = value;
            Update();
        }
    }

    private Color _labelColor = Color.FromRgb(0x21, 0x21, 0x21);

    /// <summary>What the credit and the pin labels stand on, a dark one for a dark map. Keep the credit readable: the tile servers ask for it.</summary>
    public Color LabelBackgroundColor
    {
        get => _labelBackgroundColor;
        set
        {
            _labelBackgroundColor = value;
            Update();
        }
    }

    private Color _labelBackgroundColor = Color.FromRgba(255, 255, 255, 230);

    /// <summary>
    /// Room between the credit in the bottom right corner and the edges of the map, 0 by default. For a map that runs
    /// under the rounded corners or the system bars of a phone: the safe area insets keep the credit whole.
    /// </summary>
    public Thickness CreditMargin
    {
        get => _creditMargin;
        set
        {
            if (_creditMargin == value)
                return;

            _creditMargin = value;
            Update();
        }
    }

    private Thickness _creditMargin;

    /// <summary>Tiles of the view or pictures of the pins are on their way.</summary>
    public bool IsLoading => _isLoading == true;

    #endregion

    #region EVENTS

    /// <summary>The view moved or zoomed.</summary>
    public event EventHandler Moved;

    public event EventHandler<MapPin> PinTapped;

    /// <summary>The mouse came over a pin, null = it left. Give that pin a bigger icon, a label. Touch never hovers.</summary>
    public event EventHandler<MapPin> PinHovered;

    /// <summary>
    /// Nothing is loading any more: true = every tile of the view is here, false = some failed (they are asked for again
    /// while the map is on screen). Pictures of the pins are waited for too. Take a picture of the map from the next drawing on. May come from a background thread.
    /// </summary>
    public event EventHandler<bool> TilesLoaded;

    #endregion

    #region VIEW

    /// <summary>
    /// Shows all these places with <paramref name="padding"/> points of room around them, and again whenever the map
    /// changes its size, until the view is moved. Each side may have its own room: more above for tall pins, for example.
    /// </summary>
    /// <param name="places">The places to show.</param>
    /// <param name="padding">Room around them in points, 24 on every side by default.</param>
    public void Fit(IEnumerable<(double Latitude, double Longitude)> places, Thickness? padding = null)
    {
        var units = MapLayer.Unwrap(places);
        if (units.Length == 0)
            return;

        StopMotion();
        _fit = (units.Min(p => p.X), units.Min(p => p.Y), units.Max(p => p.X), units.Max(p => p.Y));
        _fitPadding = padding ?? 24;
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

        var world = Math.Min(
            Math.Max(1, _size.Width - _fitPadding.HorizontalThickness * RenderingScale) / Math.Max(fit.Right - fit.Left, 1e-9),
            Math.Max(1, _size.Height - _fitPadding.VerticalThickness * RenderingScale) / Math.Max(fit.Bottom - fit.Top, 1e-9));
        var zoom = Math.Log2(world / (MapMath.TileSide * RenderingScale));
        // one place alone would end at the closest zoom, on enlarged tiles
        zoom = Math.Min(zoom, Source?.MaxZoom ?? 19);
        // unequal sides: the middle of the places stands in the middle of what the padding leaves
        var side = MapMath.TileSide * Math.Pow(2, zoom) * 2;
        SetView(((fit.Left + fit.Right) / 2 + (_fitPadding.Right - _fitPadding.Left) / side,
            (fit.Top + fit.Bottom) / 2 + (_fitPadding.Bottom - _fitPadding.Top) / side), zoom);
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
        DrawPins(ctx, area, font, scale);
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
                    DrawTile(canvas, source, image, place);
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

    private void DrawTile(SKCanvas canvas, TileSource source, SKImage image, SKRect place)
    {
        if (source.RenderTile is { } render)
            render(canvas, image, place);
        else
            canvas.DrawImage(image, place, Smooth, _tilePaint);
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

            var (column, row) = (tile.X % parts, tile.Y % parts);
            if (source.RenderTile is { } render)
            {
                // the whole coarser tile, seen through the place of this one
                var saved = canvas.Save();
                canvas.ClipRect(place);
                render(canvas, image, SKRect.Create(place.Left - column * place.Width, place.Top - row * place.Height,
                    place.Width * parts, place.Height * parts));
                canvas.RestoreToCount(saved);
                break;
            }

            var side = (float)image.Width / parts;
            canvas.DrawImage(image, SKRect.Create(column * side, row * side, side, side), place, Smooth, _tilePaint);
            break;
        }

        if (tile.Z >= source.MaxZoom)
            return;

        for (var i = 0; i < 4; i++)
        {
            if (MapTiles.Find(source, new TileKey(tile.Z + 1, tile.X * 2 + i % 2, tile.Y * 2 + i / 2)) is not { } image)
                continue;

            var (halfX, halfY) = (MathF.Round(place.MidX), MathF.Round(place.MidY));
            DrawTile(canvas, source, image, new SKRect(
                i % 2 == 0 ? place.Left : halfX,
                i / 2 == 0 ? place.Top : halfY,
                i % 2 == 0 ? halfX : place.Right,
                i / 2 == 0 ? halfY : place.Bottom));
        }
    }

    /// <summary>Visible pins, the first at the bottom.</summary>
    private IEnumerable<MapPin> PinsInOrder() => (Pins ?? []).Where(pin => pin.IsVisible).OrderBy(pin => pin.ZIndex);

    /// <summary>The picture of the pin when it is here.</summary>
    private SKImage FindIcon(MapPin pin, out bool failed)
    {
        failed = false;
        if (pin.Icon is not { } icon)
            return null;

        lock (_sync)
        {
            failed = _iconsFailed.Contains(icon.Source);
            return _icons.GetValueOrDefault(icon.Source);
        }
    }

    /// <summary>The pin's control in pixels from the middle of the view, whole pixels as the tiles.</summary>
    private SKRect PlaceView(MapPin pin)
    {
        var (x, y) = ToPixels(pin.Latitude, pin.Longitude);
        var size = pin.View.MeasuredSize.Pixels;
        return SKRect.Create(
            (float)Math.Round(x - size.Width * pin.ViewAnchor.X),
            (float)Math.Round(y - size.Height * pin.ViewAnchor.Y),
            size.Width, size.Height);
    }

    private void DrawPins(DrawingContext ctx, SKRect area, SKFont font, float scale)
    {
        var tree = RentRenderTreeBuilder();
        if (Pins is { Count: > 0 })
            DrawPins(ctx, area, font, scale, tree);

        PublishRenderingTree(tree);
        ReturnRenderTreeBuilder(tree);
    }

    private void DrawPins(DrawingContext ctx, SKRect area, SKFont font, float scale, List<SkiaControlWithRect> tree)
    {
        var canvas = ctx.Context.Canvas;
        using var fill = new SKPaint
        {
            IsAntialias = true,
        };
        using var line = new SKPaint
        {
            IsAntialias = true,
            IsStroke = true,
        };
        foreach (var pin in PinsInOrder())
        {
            if (pin.View is { } view)
            {
                DrawPinView(ctx, area, pin, view, tree);
                continue;
            }

            var (x, y) = ToPixels(pin.Latitude, pin.Longitude);
            var at = new SKPoint((float)(area.MidX + x), (float)(area.MidY + y));
            var picture = FindIcon(pin, out var failed);
            if (pin.Icon is { } icon && !failed)
            {
                var place = SKRect.Create(
                    at.X - (float)(icon.Width * icon.Anchor.X) * scale,
                    at.Y - (float)(icon.Height * icon.Anchor.Y) * scale,
                    (float)icon.Width * scale, (float)icon.Height * scale);
                if (picture != null)
                    canvas.DrawImage(picture, place, Shrunk);

                DrawLabel(pin.Label, place.Left - 4 * scale, place.Right + 4 * scale, place.Top);
                continue;
            }

            var dot = new SKPoint(at.X, at.Y - PinRise * scale);

            line.Color = pin.Color.ToSKColor();
            line.StrokeWidth = 3 * scale;
            canvas.DrawLine(at, new SKPoint(at.X, at.Y - 12 * scale), line);
            fill.Color = line.Color;
            canvas.DrawCircle(dot, 8 * scale, fill);
            line.Color = SKColors.White;
            line.StrokeWidth = 2 * scale;
            canvas.DrawCircle(dot, 8 * scale, line);

            DrawLabel(pin.Label, at.X - 12 * scale, at.X + 12 * scale, at.Y - 28 * scale);
        }

        // on the right of the pin, on its left when it would leave the view
        void DrawLabel(string text, float before, float after, float top)
        {
            if (string.IsNullOrEmpty(text))
                return;

            var box = SKRect.Create(after, top, font.MeasureText(text) + 10 * scale, 18 * scale);
            if (box.Right > area.Right && before - box.Width >= area.Left)
                box.Offset(before - box.Width - after, 0);

            fill.Color = LabelBackgroundColor.ToSKColor();
            canvas.DrawRoundRect(box, 4 * scale, 4 * scale, fill);
            fill.Color = LabelColor.ToSKColor();
            canvas.DrawText(text, box.Left + 5 * scale, box.Bottom - 5 * scale, SKTextAlign.Left, font, fill);
        }
    }

    private void DrawPinView(DrawingContext ctx, SKRect area, MapPin pin, SkiaControl view, List<SkiaControlWithRect> tree)
    {
        view.OptionalOnBeforeDrawing();
        if (!view.CanDraw)
            return;

        MeasureChild(view, float.PositiveInfinity, float.PositiveInfinity, ctx.Scale);
        var place = PlaceView(pin);
        place.Offset(area.MidX, area.MidY);
        var margin = PinViewMargin * ctx.Scale;
        if (place.IsEmpty || !SKRect.Inflate(area, margin, margin).IntersectsWith(place))
            return;

        view.Render(ctx.WithDestination(place));
        tree.Add(RenderTreeEntry(tree.Count, view, place, view.CreateHitRect(), tree.Count, -1, view.BindingContext));
    }

    /// <summary>The controls of the pins take no part in the size of the map, each gets its own size when drawn.</summary>
    protected override ScaledSize MeasureContent(IEnumerable<SkiaControl> children, SKRect rectForChildrenPixels, float scale)
    {
        return ScaledSize.FromPixels(
            NeedAutoWidth ? (float)(MinimumWidthRequest * scale) : rectForChildrenPixels.Width,
            NeedAutoHeight ? (float)(MinimumHeightRequest * scale) : rectForChildrenPixels.Height,
            scale);
    }

    private void DrawCredit(SKCanvas canvas, SKRect area, SKFont font, float scale)
    {
        _credit = SKRect.Empty;
        if (Source?.Attribution is not { Length: > 0 } text)
            return;

        var pad = 4 * scale;
        var size = new SKSize(font.MeasureText(text) + 2 * pad, 11 * scale + 2 * pad);
        var box = SKRect.Create(
            area.Right - (float)CreditMargin.Right * scale - size.Width,
            area.Bottom - (float)CreditMargin.Bottom * scale - size.Height,
            size.Width, size.Height);
        using var paint = new SKPaint
        {
            Color = LabelBackgroundColor.ToSKColor(),
        };
        canvas.DrawRect(box, paint);
        paint.IsAntialias = true;
        paint.Color = LabelColor.ToSKColor();
        canvas.DrawText(text, box.Left + pad, box.Bottom - pad - scale, SKTextAlign.Left, font, paint);

        // from the middle of the view, as the taps come
        _credit = SKRect.Create(box.Left - area.MidX, box.Top - area.MidY, box.Width, box.Height);
    }

    #endregion

    #region LOADING

    private void OnPinsChanged(IReadOnlyList<MapPin> before)
    {
        var pins = Pins ?? [];
        var views = pins.Select(pin => pin.View).Where(view => view != null).ToHashSet();
        foreach (var view in (before ?? []).Select(pin => pin.View).Where(view => view != null && view.Parent == this).Distinct())
        {
            if (!views.Contains(view))
                RemoveSubView(view);
        }

        foreach (var view in views)
        {
            if (view.Parent != this)
                AddSubView(view);
        }

        List<string> load = null;
        lock (_sync)
        {
            var sources = pins.Where(pin => pin.Icon != null).Select(pin => pin.Icon.Source).ToHashSet();
            _iconsFailed.Clear(); // a new list asks again
            foreach (var old in _icons.Keys.Where(source => !sources.Contains(source)).ToArray())
                _icons.Remove(old); // not disposed: a recorded frame may still hold the picture

            foreach (var source in sources)
            {
                if (_icons.TryAdd(source, null))
                    (load ??= new()).Add(source);
            }

            if (load != null)
                _isLoading = null; // told again, also when a picture is here before the next frame
        }

        if (load != null)
        {
            foreach (var source in load)
                _ = OperatingSystem.IsBrowser() ? LoadIcon(source) : Task.Run(() => LoadIcon(source));
        }

        Update();
    }

    private async Task LoadIcon(string source)
    {
        SKImage image = null;
        try
        {
            var bitmap = await SkiaImageManager.Instance.LoadImageManagedAsync(
                FrameworkImageSourceConverter.FromInvariantString(source), null).ConfigureAwait(false);
            if (bitmap != null)
            {
                bitmap.SetImmutable(); // the image shares the pixels instead of copying them
                image = SKImage.FromBitmap(bitmap);
                if (!SkiaImageManager.ReuseBitmaps)
                    bitmap.Dispose();
            }
            else
            {
                Super.Log($"[SkiaMap] no picture for a pin: {source}");
            }
        }
        catch (Exception e)
        {
            Super.Log($"[SkiaMap] no picture for a pin: {source}: {e.Message}");
        }

        lock (_sync)
        {
            if (_icons.TryGetValue(source, out var found) && found == null) // still wanted
            {
                if (image != null)
                {
                    _icons[source] = image;
                }
                else
                {
                    _icons.Remove(source);
                    _iconsFailed.Add(source);
                }
            }
        }

        if (IsDisposed || IsDisposing)
            return;

        Update();
        if (IsLoading) // otherwise not drawn yet, the first drawing tells
            LoadNext();
    }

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

            loading = _loading.Count > 0 || _icons.ContainsValue(null);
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

    // to hear that the mouse left the map
    protected override bool ReceivesHoverByDefault => true;

    public override bool OnHover(bool state)
    {
        if (!state)
            HoverPin(null);

        return base.OnHover(state);
    }

    private void HoverPin(MapPin pin)
    {
        if (_hoveredPin == pin)
            return;

        _hoveredPin = pin;
        PinHovered?.Invoke(this, pin);
    }

    public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (args.Type == TouchActionResult.Pointer && PinHovered != null)
            HoverPin(PinAt(FromMiddle(args.Event.Location, apply)));

        switch (args.Type)
        {
            case TouchActionResult.Down:
                StopMotion(); // a finger put down catches a moving map
                _velocity.Clear();
                if (args.Event.NumberOfTouches < 2)
                {
                    _dragged = _pinched = false;
                    _pressed = ToPinView(args, apply);
                }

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

            case TouchActionResult.Panning when !_pinched && _pressed?.OnSkiaGestureEvent(args, ForChildren(apply)) != null:
                return this; // the control of a pin keeps the finger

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
                // also when the finger has left it; the canvas gives one Up only once to the same control
                _pressed?.OnSkiaGestureEvent(args, ForChildren(apply));
                _pressed = null;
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
                if (ToPinView(args, apply) is { } used)
                    return used;
                if (Tap(FromMiddle(args.Event.Location, apply)))
                    return this;
                break;
        }

        return base.ProcessGestures(args, apply);
    }

    /// <summary>Hands a gesture to the control of the pin under it. Returns who took it.</summary>
    private ISkiaGestureListener ToPinView(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (PinAt(FromMiddle(args.Event.Location, apply))?.View is not { InputTransparent: false } view)
            return null;

        return view.OnSkiaGestureEvent(args, ForChildren(apply))
               ?? (AddGestures.AttachedListeners.TryGetValue(view, out var attached)
                   ? attached.OnSkiaGestureEvent(args, ForChildren(apply))
                   : null);
    }

    private GestureEventProcessingInfo ForChildren(GestureEventProcessingInfo apply)
    {
        return new GestureEventProcessingInfo(apply.MappedLocation, TranslateInputCoords(apply.ChildOffset, true),
            TranslateInputCoords(apply.ChildOffsetDirect, false), apply.AlreadyConsumed);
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

        if (PinTapped != null && PinAt(at) is { } pin)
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
        var scale = RenderingScale;
        // drawn last = on top = first here
        return PinsInOrder().LastOrDefault(pin =>
        {
            if (pin.View is { } view)
                return view.CanDraw && PlaceView(pin).Contains(at);

            var (x, y) = ToPixels(pin.Latitude, pin.Longitude);
            _ = FindIcon(pin, out var failed);
            if (pin.Icon is { } icon && !failed)
            {
                return SKRect.Create(
                    (float)(x - icon.Width * icon.Anchor.X * scale),
                    (float)(y - icon.Height * icon.Anchor.Y * scale),
                    (float)(icon.Width * scale), (float)(icon.Height * scale)).Contains(at);
            }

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
