using System;

namespace DrawnUi.Maps;

/// <summary>A tile of a level.</summary>
internal readonly record struct TileKey(int Z, int X, int Y)
{
    public TileKey Parent => new(Z - 1, X >> 1, Y >> 1);
}

/// <summary>Web Mercator: the whole world is 0 to 1 on both axes ("unit" coordinates).</summary>
internal static class MapMath
{
    /// <summary>Points per tile side.</summary>
    public const double TileSide = 256;

    public const double MaxLatitude = 85.05112877980659;

    public static (double X, double Y) ToUnit(double latitude, double longitude)
    {
        var sin = Math.Sin(Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180);
        return (longitude / 360 + 0.5, 0.5 - Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI));
    }

    public static (double Latitude, double Longitude) FromUnit(double x, double y)
    {
        return (Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI, x * 360 - 180);
    }

    /// <summary>The same place 0 to 1, for a value past the date line.</summary>
    public static double Wrap(double x) => x - Math.Floor(x);
}
