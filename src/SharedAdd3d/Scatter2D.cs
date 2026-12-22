using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>One accepted <see cref="Scatter2D"/> candidate on the XZ plane.</summary>
public readonly record struct ScatterPoint
{
    public float X { get; init; }
    public float Z { get; init; }
    /// <summary>Original attempt number, stable even if earlier candidates are rejected.</summary>
    public int Index { get; init; }
    internal ulong Key { get; init; }

    /// <summary>Stable [0,1) value for yaw, size, species, color or other independent choices.</summary>
    public float Random(uint channel) => Scatter2D.Sample(Key, (ulong)channel + 2);
}

/// <summary>
/// Seeded, bounded rejection sampling over an XZ rectangle, for placing trees, rocks or grass on terrain.
/// The same seed gives the same points on every platform and in DrawnUI for Rust (Scatter2D there).
/// The app owns the terrain and the species: its filter rejects water, roads or steep ground before spacing.
/// </summary>
public sealed class Scatter2D
{
    readonly ulong _seed;
    readonly Vector2 _min, _max;
    readonly double _spacing;

    /// <summary>Bounds are (x, z), minimum inclusive and maximum exclusive. Zero spacing disables separation.</summary>
    public Scatter2D(ulong seed, Vector2 min, Vector2 max, float minSpacing)
    {
        if (!float.IsFinite(minSpacing) || minSpacing < 0)
            throw new ArgumentException("Spacing must be finite and nonnegative.", nameof(minSpacing));
        for (int i = 0; i < 2; i++)
        {
            float lo = min[i], hi = max[i];
            if (!float.IsFinite(lo) || !float.IsFinite(hi) || hi <= lo)
                throw new ArgumentException("Expected finite increasing XZ bounds.");
            if (minSpacing > 0 && ((double)hi - lo) / minSpacing > 1e12)
                throw new ArgumentException("Domain too large relative to spacing.");
        }
        _seed = seed;
        _min = min;
        _max = max;
        _spacing = minSpacing;
    }

    // SplitMix64 finalizer, integer only, so every platform gets the same 24-bit fractions.
    static ulong Mix(ulong x)
    {
        unchecked
        {
            x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9;
            x = (x ^ (x >> 27)) * 0x94d049bb133111eb;
            return x ^ (x >> 31);
        }
    }

    internal static float Sample(ulong key, ulong channel) =>
        unchecked((float)(Mix(key + channel * 0x9e3779b97f4a7c15) >> 40) / 16777216f);

    /// <summary>
    /// Try exactly this many candidates, returning accepted points in generation order.
    /// The filter runs before spacing; rejected points never occupy a cell.
    /// </summary>
    public List<ScatterPoint> Generate(int attempts, Func<ScatterPoint, bool> allowed = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempts);
        var points = new List<ScatterPoint>();
        // Sparse cells, one linked list per occupied cell: storage follows accepted points only.
        var cells = new Dictionary<(long, long), int>();
        var previous = new List<int>();
        double distance2 = _spacing * _spacing;
        for (int index = 0; index < attempts; index++)
        {
            ulong key = unchecked(Mix(_seed + ((ulong)index + 1) * 0xd1342543de82ef95));
            float Coord(int axis)
            {
                double lo = _min[axis];
                float hi = _max[axis];
                return MathF.Min((float)(lo + ((double)hi - lo) * Sample(key, (ulong)axis)), MathF.BitDecrement(hi));
            }
            var p = new ScatterPoint { X = Coord(0), Z = Coord(1), Index = index, Key = key };
            if (allowed != null && !allowed(p))
                continue;
            if (_spacing > 0)
            {
                long x = (long)(((double)p.X - _min.X) / _spacing);
                long z = (long)(((double)p.Z - _min.Y) / _spacing);
                bool near = false;
                for (long ix = x - 1; ix <= x + 1 && !near; ix++)
                for (long iz = z - 1; iz <= z + 1 && !near; iz++)
                {
                    int at = cells.TryGetValue((ix, iz), out var head) ? head : -1;
                    while (at >= 0)
                    {
                        var q = points[at];
                        double dx = (double)p.X - q.X, dz = (double)p.Z - q.Z;
                        if (dx * dx + dz * dz < distance2) { near = true; break; }
                        at = previous[at];
                    }
                }
                if (near)
                    continue;
                previous.Add(cells.TryGetValue((x, z), out var last) ? last : -1);
                cells[(x, z)] = points.Count;
            }
            points.Add(p);
        }
        return points;
    }
}
