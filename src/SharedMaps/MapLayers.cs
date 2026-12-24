using System;
using System.Collections.Generic;
using System.Linq;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Maps;

/// <summary>A shape over the tiles, under the pins. Its points never change: give the map a new layer instead.</summary>
public abstract class MapLayer
{
    // The shape is kept around its first point in units of 1/2^20 of the world (about 40 meters): floats stay exact.
    private const double PathUnit = 1 << 20;

    private readonly (double X, double Y) _origin;

    private readonly (double Left, double Top, double Right, double Bottom) _bounds;

    private readonly SKPath _path;

    protected MapLayer(IEnumerable<(double Latitude, double Longitude)> points, bool close)
    {
        var units = Unwrap(points);
        if (units.Length < 2)
            return;

        _origin = units[0];
        _bounds = (units.Min(p => p.X), units.Min(p => p.Y), units.Max(p => p.X), units.Max(p => p.Y));
        using var builder = new SKPathBuilder();
        builder.AddPoly(units.Select(p => new SKPoint(
            (float)((p.X - _origin.X) * PathUnit),
            (float)((p.Y - _origin.Y) * PathUnit))).ToArray(), close);
        _path = builder.Detach();
    }

    /// <summary>Unit points, each step the short way round, across the date line when that is shorter.</summary>
    internal static (double X, double Y)[] Unwrap(IEnumerable<(double Latitude, double Longitude)> points)
    {
        var units = points.Select(p => MapMath.ToUnit(p.Latitude, p.Longitude)).ToArray();
        for (var i = 1; i < units.Length; i++)
            units[i].X += Math.Round(units[i - 1].X - units[i].X);

        return units;
    }

    /// <param name="world">Pixels of the whole world.</param>
    /// <param name="margin">Pixels the drawing reaches past its points.</param>
    internal void Draw(SKCanvas canvas, SKRect area, (double X, double Y) center, double world, float margin, float scale)
    {
        if (_path == null)
            return;

        // every copy of the world in view
        var halfWidth = (area.Width / 2 + margin) / world;
        var halfHeight = (area.Height / 2 + margin) / world;
        if (_bounds.Bottom < center.Y - halfHeight || _bounds.Top > center.Y + halfHeight)
            return;

        var first = (int)Math.Ceiling(center.X - halfWidth - _bounds.Right);
        var last = (int)Math.Floor(center.X + halfWidth - _bounds.Left);
        var zoom = (float)(world / PathUnit);
        for (var copy = first; copy <= last; copy++)
        {
            var saved = canvas.Save();
            canvas.Translate(
                (float)(area.MidX + (_origin.X + copy - center.X) * world),
                (float)(area.MidY + (_origin.Y - center.Y) * world));
            canvas.Scale(zoom);
            DrawPath(canvas, _path, scale / zoom);
            canvas.RestoreToCount(saved);
        }
    }

    internal abstract float Margin { get; }

    /// <param name="point">The size of one point in the units of the path.</param>
    private protected abstract void DrawPath(SKCanvas canvas, SKPath path, float point);

    private protected static SKPaint Stroke(Color color, float width)
    {
        return new SKPaint
        {
            Color = color.ToSKColor(),
            IsAntialias = true,
            IsStroke = true,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            StrokeWidth = width,
        };
    }
}

/// <summary>A line through places: a route, a track. <paramref name="width"/> is in points.</summary>
public class MapPolyline(IEnumerable<(double Latitude, double Longitude)> points, Color color, double width = 4)
    : MapLayer(points, false)
{
    internal override float Margin => (float)width;

    private protected override void DrawPath(SKCanvas canvas, SKPath path, float point)
    {
        using var paint = Stroke(color, (float)width * point);
        canvas.DrawPath(path, paint);
    }
}

/// <summary>A filled area with a border. <paramref name="strokeWidth"/> is in points, 0 = no border.</summary>
public class MapPolygon(IEnumerable<(double Latitude, double Longitude)> points, Color fill, Color stroke, double strokeWidth = 2)
    : MapLayer(points, true)
{
    internal override float Margin => (float)strokeWidth;

    private protected override void DrawPath(SKCanvas canvas, SKPath path, float point)
    {
        using var inside = new SKPaint
        {
            Color = fill.ToSKColor(),
            IsAntialias = true,
        };
        canvas.DrawPath(path, inside);
        if (strokeWidth > 0)
        {
            using var border = Stroke(stroke, (float)strokeWidth * point);
            canvas.DrawPath(path, border);
        }
    }
}
