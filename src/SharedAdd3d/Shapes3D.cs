#nullable disable
using System.Numerics;
using DrawnUi;
using DrawnUi.Draw;
using SkiaSharp;

namespace DrawnUi.Add3d;

/// <summary>
/// A mesh made in code: smooth shapes (turned profiles, spheres, rings, boxes, any 2D path pushed into depth). Put
/// them together as named, colored parts with <see cref="Model3D"/>. Every shape has texture coordinates, so
/// SetMaterialImage can wrap an image around it.
/// </summary>
public sealed class Mesh3D
{
    /// <summary>Copy triangle streams for procedural geometry. UVs may be empty.</summary>
    public static Mesh3D FromIndexed(ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector3> normals,
        ReadOnlySpan<uint> indices, ReadOnlySpan<Vector2> uv = default)
    {
        if (positions.Length < 3 || positions.Length != normals.Length ||
            (!uv.IsEmpty && uv.Length != positions.Length) || indices.IsEmpty || indices.Length % 3 != 0)
            throw new ArgumentException("Invalid triangle streams.");
        var mesh = new Mesh3D();
        for (int i = 0; i < positions.Length; i++)
        {
            if (!float.IsFinite(positions[i].LengthSquared()) || !float.IsFinite(normals[i].LengthSquared()) ||
                normals[i].LengthSquared() < 1e-16f || (!uv.IsEmpty && !float.IsFinite(uv[i].LengthSquared())))
                throw new ArgumentException("Invalid vertex.");
            mesh.Positions.Add(positions[i]);
            mesh.Normals.Add(Vector3.Normalize(normals[i]));
            if (!uv.IsEmpty) mesh.Uvs.Add(uv[i]);
        }
        foreach (uint index in indices)
        {
            if (index >= positions.Length) throw new ArgumentOutOfRangeException(nameof(indices));
            mesh.Indices.Add(index);
        }
        return mesh;
    }

    internal readonly List<Vector3> Positions = new();
    internal readonly List<Vector3> Normals = new();
    internal readonly List<Vector4> Tangents = new();
    internal readonly List<uint> Indices = new();
    /// <summary>Outline directions per vertex; empty = the normals averaged per position.</summary>
    internal readonly List<Vector3> Outline = new();
    /// <summary>Texture coordinates per vertex, (0, 0) = the image's top left.</summary>
    internal readonly List<Vector2> Uvs = new();

    /// <summary>A quad's texture coordinates when the image covers it whole, upright.</summary>
    static readonly Vector2[] Whole = { new(0, 1), new(1, 1), new(1, 0), new(0, 0) };

    /// <summary>A quad from its bottom left corner counter-clockwise, seen from outside; <paramref name="uvs"/> in that order.</summary>
    // `in`: five Vector3 by value overflow the 8 float argument registers, and Mono AOT on arm64 (iOS Release) reads
    // the ones passed on the stack wrong (dotnet/runtime#135197)
    void Quad(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 d, in Vector3 normal, Vector2[] uvs)
    {
        var at = (uint)Positions.Count;
        Positions.Add(a);
        Positions.Add(b);
        Positions.Add(c);
        Positions.Add(d);
        for (var i = 0; i < 4; i++)
            Normals.Add(normal);
        Uvs.AddRange(uvs);
        Indices.AddRange(new[] { at, at + 1, at + 2, at, at + 2, at + 3 });
    }

    /// <summary>
    /// <paramref name="count"/> particles for <see cref="Particles3D"/>: one quad each, its four corners all at 0 and
    /// facing up (all lit alike); the movement slot spreads them toward the camera. The texture coordinates hold both
    /// the particle and the corner: particle i owns the cell (i % grid, i / grid) of a grid x grid square
    /// (<see cref="ParticleGrid"/>), its corners inside it.
    /// </summary>
    internal static Mesh3D Particles(int count)
    {
        var mesh = new Mesh3D();
        var grid = ParticleGrid(count);
        // Inside the cell, clear of its edges: the cell is found again with floor() on the GPU.
        const float lo = 0.05f, hi = 0.95f;
        for (var i = 0; i < count; i++)
        {
            float cx = i % grid, cy = i / grid;
            Vector2 At(float u, float v) => new((cx + u) / grid, (cy + v) / grid);
            // bottom left, bottom right, top right, top left (v down)
            mesh.Quad(Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.UnitY, new[] { At(lo, hi), At(hi, hi), At(hi, lo), At(lo, lo) });
        }
        return mesh;
    }

    /// <summary>The side of the square of cells <see cref="Particles"/> gives its particles.</summary>
    internal static int ParticleGrid(int count) => Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(Math.Max(1, count))));

    /// <summary>
    /// A profile turned around the vertical axis: (radius, height) points from bottom to top (a cup, a vase, a coin's
    /// rim). Each step of the profile is its own band, so corners stay sharp. An image wraps once around and runs from
    /// the top of the profile to its bottom, by length along it.
    /// </summary>
    public static Mesh3D Lathe(IReadOnlyList<(float Radius, float Height)> profile, int segments)
    {
        segments = Math.Max(segments, 3);
        var mesh = new Mesh3D();
        var total = 0f;
        for (var k = 0; k + 1 < profile.Count; k++)
            total += new Vector2(profile[k + 1].Radius - profile[k].Radius, profile[k + 1].Height - profile[k].Height).Length();
        total = MathF.Max(total, 1e-6f);
        var along = 0f;
        for (var k = 0; k + 1 < profile.Count; k++)
        {
            var (r0, y0) = profile[k];
            var (r1, y1) = profile[k + 1];
            var length = new Vector2(r1 - r0, y1 - y0).Length();
            float v0 = 1 - along / total, v1 = 1 - (along + length) / total;
            along += length;
            // The band's outward normal in the profile plane.
            var edge = new Vector2(y1 - y0, -(r1 - r0));
            var len = edge.Length();
            var (nr, ny) = len > 0 ? (edge.X / len, edge.Y / len) : (0f, 0f);
            var at = (uint)mesh.Positions.Count;
            for (var s = 0; s <= segments; s++)
            {
                var u = s / (float)segments;
                var (sin, cos) = MathF.SinCos(u * MathF.Tau);
                mesh.Positions.Add(new Vector3(r0 * cos, y0, r0 * sin));
                mesh.Normals.Add(new Vector3(nr * cos, ny, nr * sin));
                mesh.Uvs.Add(new Vector2(1 - u, v0));
                mesh.Positions.Add(new Vector3(r1 * cos, y1, r1 * sin));
                mesh.Normals.Add(new Vector3(nr * cos, ny, nr * sin));
                mesh.Uvs.Add(new Vector2(1 - u, v1));
                // U decreases around azimuth. Keep brush direction continuous around rings.
                var tangent = new Vector4(sin, 0, -cos, -1);
                mesh.Tangents.Add(tangent);
                mesh.Tangents.Add(tangent);
            }
            for (uint s = 0; s < segments; s++)
            {
                uint a = at + s * 2, b = at + s * 2 + 1, c = at + s * 2 + 3, d = at + s * 2 + 2;
                mesh.Indices.AddRange(new[] { a, b, c, a, c, d });
            }
        }
        return mesh;
    }

    /// <summary>Revolve a continuous curved profile, sharing normals between bands.
    /// Use Lathe for sharp corners. Endpoints at radius zero meet on axis.</summary>
    public static Mesh3D LatheSmooth(IReadOnlyList<(float Radius, float Height)> profile, int segments)
    {
        var mesh = Lathe(profile, segments);
        int stride = 2 * (Math.Max(segments, 3) + 1);
        var normals = mesh.Normals;
        for (int i=0; i+1<profile.Count; i++)
        {
            for (int j=0; j<stride; j+=2)
            {
                int a = stride*i+j, b = a+1;
                if (i == 0 && profile[i].Radius == 0)
                    normals[a] = MathF.CopySign(1, normals[a].Y) * Vector3.UnitY;
                if (profile[i+1].Radius == 0)
                    normals[b] = MathF.CopySign(1, normals[b].Y) * Vector3.UnitY;
                if (i+2 >= profile.Count) continue;
                int next = a+stride;
                var n = normals[b]+normals[next];
                if (n.LengthSquared() > 1e-16f) normals[b] = normals[next] = Vector3.Normalize(n);
            }
        }
        return mesh;
    }

    /// <summary>A disc or a short cylinder (a coin, a button, a medal), <paramref name="height"/> thick, centered.</summary>
    public static Mesh3D Cylinder(float radius, float height)
    {
        var h = height / 2;
        return Lathe(new[] { (0f, -h), (radius, -h), (radius, h), (0f, h) }, 64);
    }

    /// <summary>A sphere (a ball, a dot of a loader).</summary>
    public static Mesh3D Sphere(float radius)
    {
        const int steps = 24;
        var profile = new (float, float)[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var a = MathF.PI * (i / (float)steps - 0.5f);
            // The poles exactly on the axis: float cos(pi/2) is -4e-8, a radius below zero that flips their triangles.
            var r = i == 0 || i == steps ? 0 : radius * MathF.Cos(a);
            profile[i] = (r, radius * MathF.Sin(a));
        }
        // Shaded round, not band by band: every normal points away from the center.
        return Lathe(profile, 48).Smooth(p => p);
    }

    /// <summary>A ring (a torus): <paramref name="radius"/> to the middle of the tube, <paramref name="tube"/> the tube's radius.</summary>
    public static Mesh3D Torus(float radius, float tube)
    {
        const int steps = 24;
        var profile = new (float, float)[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var a = i / (float)steps * MathF.Tau;
            profile[i] = (radius + tube * MathF.Cos(a), tube * MathF.Sin(a));
        }
        // Every normal points away from the middle of the tube.
        return Lathe(profile, 64).Smooth(p =>
        {
            var axis = new Vector3(p.X, 0, p.Z);
            var l = axis.Length();
            return l > 0 ? p - axis / l * radius : p;
        });
    }

    /// <summary>Normals from the surface's own shape: <paramref name="away"/>(position) points outward from it.</summary>
    Mesh3D Smooth(Func<Vector3, Vector3> away)
    {
        for (var i = 0; i < Positions.Count; i++)
        {
            var v = away(Positions[i]);
            var l = v.Length();
            Normals[i] = l > 0 ? v / l : Vector3.Zero;
        }
        return this;
    }

    /// <summary>A box, centered. An image covers each face whole, upright on the sides.</summary>
    public static Mesh3D Cuboid(float width, float height, float depth)
    {
        float x = width / 2, y = height / 2, z = depth / 2;
        Vector3 V(float a, float b, float c) => new(a * x, b * y, c * z);
        var mesh = new Mesh3D();
        mesh.Quad(V(-1, -1, 1), V(1, -1, 1), V(1, 1, 1), V(-1, 1, 1), Vector3.UnitZ, Whole);
        mesh.Quad(V(1, -1, -1), V(-1, -1, -1), V(-1, 1, -1), V(1, 1, -1), -Vector3.UnitZ, Whole);
        mesh.Quad(V(1, -1, 1), V(1, -1, -1), V(1, 1, -1), V(1, 1, 1), Vector3.UnitX, Whole);
        mesh.Quad(V(-1, -1, -1), V(-1, -1, 1), V(-1, 1, 1), V(-1, 1, -1), -Vector3.UnitX, Whole);
        mesh.Quad(V(-1, 1, 1), V(1, 1, 1), V(1, 1, -1), V(-1, 1, -1), Vector3.UnitY, Whole);
        mesh.Quad(V(-1, -1, -1), V(1, -1, -1), V(1, -1, 1), V(-1, -1, 1), -Vector3.UnitY, Whole);
        return mesh;
    }

    /// <summary>
    /// A box with rounded edges and corners (a die, a soap bar, a phone, a cushion), centered; <paramref name="radius"/>
    /// in the box's units, at most half its smallest side. An image covers each face whole, upright on the sides, as on
    /// <see cref="Cuboid"/>; with <paramref name="atlas"/> each face takes its own cell of one image split 3 x 2, in the
    /// order +X, -X, +Y on the top row and -Y, +Z, -Z on the bottom row (a die's six faces in one image).
    /// </summary>
    public static Mesh3D RoundedCuboid(float width, float height, float depth, float radius, bool atlas = false)
    {
        var e = new Vector3(width / 2, height / 2, depth / 2);
        var r = Math.Clamp(radius, 0, MathF.Min(e.X, MathF.Min(e.Y, e.Z)));
        var inner = e - new Vector3(r);
        const int steps = 6; // per 45 degrees of an edge's curve
        var mesh = new Mesh3D();

        // a face's coordinates along one axis: the curve at each edge in even angles, flat between
        static float[] Along(float half, float r)
        {
            var c = new float[2 * steps + 2];
            for (var k = 0; k <= steps; k++)
            {
                var off = (half - r) + r * MathF.Tan((steps - k) / (float)steps * MathF.PI / 4);
                c[k] = -off;
                c[2 * steps + 1 - k] = off;
            }
            return c;
        }

        // face normal, right and up as seen from outside (as Cuboid lays its images)
        (Vector3 N, Vector3 U, Vector3 V)[] faces =
        {
            (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY), (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY),
            (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ), (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ),
            (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY), (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY),
        };
        static float Abs(Vector3 axis, Vector3 v) => MathF.Abs(Vector3.Dot(axis, v));
        for (var f = 0; f < faces.Length; f++)
        {
            var (n, u, v) = faces[f];
            float en = Abs(n, e), eu = Abs(u, e), ev = Abs(v, e);
            var cu = Along(eu, r);
            var cv = Along(ev, r);
            var at = (uint)mesh.Positions.Count;
            foreach (var t in cv)
            foreach (var s in cu)
            {
                var p = n * en + u * s + v * t;
                var core = Vector3.Clamp(p, -inner, inner);
                var dir = p - core;
                dir = dir.LengthSquared() > 0 ? Vector3.Normalize(dir) : n;
                mesh.Positions.Add(core + dir * r);
                mesh.Normals.Add(dir);
                var uv = new Vector2((s / eu + 1) / 2, 1 - (t / ev + 1) / 2);
                mesh.Uvs.Add(atlas ? new Vector2((f % 3 + uv.X) / 3, (f / 3 + uv.Y) / 2) : uv);
            }
            var row = (uint)cu.Length;
            for (uint j = 0; j + 1 < cv.Length; j++)
            for (uint i = 0; i + 1 < row; i++)
            {
                var a = at + j * row + i;
                mesh.Indices.AddRange(new[] { a, a + 1, a + 1 + row, a, a + 1 + row, a + row });
            }
        }
        return mesh;
    }

    /// <summary>
    /// A 2D path pushed into depth (a star, a heart, a check mark, a logo, a digit, text), <paramref name="depth"/>
    /// thick, facing the viewer, centered on the path's bounds; path units, y down as in Skia. The path's fill type
    /// decides what is solid, as Skia fills it (nonzero or even-odd): a contour around a hole (the inside of an O, a D,
    /// a ring) cuts it through the front and the back and gives it its own inner walls. An image lies on the front over
    /// the path's bounds (mirrored on the back) and runs once around each contour's walls.
    /// </summary>
    public static Mesh3D Extrude(SKPath path, float depth)
    {
        var bounds = path.Bounds;
        var center = new Vector2(bounds.MidX, bounds.MidY);
        var evenOdd = path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd;
        var all = Contours(path)
            .Select(c => c.Select(p => new Vector2(p.X - center.X, center.Y - p.Y)).ToList())
            .Where(c => c.Count >= 3 && MathF.Abs(SignedArea(c)) > 1e-9f)
            .ToList();
        // Which side of each contour is filled: winding of the others at its first point, plus its own turn just
        // inside it. Solid inside only = an outline, outside only = a hole's edge; the same on both sides = no edge at
        // all (a contour inside another, turning the same way).
        bool Filled(int w) => evenOdd ? w % 2 != 0 : w != 0;
        var outlines = new List<List<Vector2>>();
        var holes = new List<List<Vector2>>();
        for (var i = 0; i < all.Count; i++)
        {
            var c = all[i].ToList();
            var around = 0;
            for (var j = 0; j < all.Count; j++)
            {
                if (j != i)
                    around += Winding(all[i][0], all[j]);
            }
            var area = SignedArea(c);
            var turn = area > 0 ? 1 : -1;
            bool inside = Filled(around + turn), outside = Filled(around);
            if (inside && !outside)
            {
                // Counter-clockwise: each wall's outward side is to its right.
                if (area < 0)
                    c.Reverse();
                outlines.Add(c);
            }
            else if (!inside && outside)
            {
                // Clockwise: the hole's walls face into the hole.
                if (area > 0)
                    c.Reverse();
                holes.Add(c);
            }
        }
        // Each hole belongs to the smallest outline around it.
        var owned = outlines.Select(_ => new List<int>()).ToList();
        for (var h = 0; h < holes.Count; h++)
        {
            var owner = -1;
            for (var o = 0; o < outlines.Count; o++)
            {
                if (Winding(holes[h][0], outlines[o]) != 0 && (owner < 0 || SignedArea(outlines[o]) < SignedArea(outlines[owner])))
                    owner = o;
            }
            if (owner >= 0)
                owned[owner].Add(h);
        }
        var mesh = new Mesh3D();
        float front = depth / 2, back = -depth / 2;
        var size = Vector2.Max(new Vector2(bounds.Width, bounds.Height), new Vector2(1e-6f));
        // The outline follows the 2D shape: at each corner, between its two edges' normals.
        static Vector3[] Corners(List<Vector2> c)
        {
            var n = c.Count;
            Vector2 EdgeNormal(int i)
            {
                var e = c[(i + 1) % n] - c[i];
                return NormalizeOrZero(new Vector2(e.Y, -e.X));
            }
            var corner = new Vector3[n];
            for (var i = 0; i < n; i++)
            {
                var v = NormalizeOrZero(EdgeNormal((i + n - 1) % n) + EdgeNormal(i));
                corner[i] = new Vector3(v.X, v.Y, 0);
            }
            return corner;
        }
        for (var o = 0; o < outlines.Count; o++)
        {
            var rings = new List<List<Vector2>> { outlines[o] };
            rings.AddRange(owned[o].Select(h => holes[h]));
            var points = rings.SelectMany(r => r).ToList();
            var order = Bridged(rings);
            var triangles = EarClip(order.Select(k => points[k]).ToList());
            var outlineOf = rings.SelectMany(Corners).ToList();
            foreach (var (z, normal, flip) in new[] { (front, Vector3.UnitZ, false), (back, -Vector3.UnitZ, true) })
            {
                var at = (uint)mesh.Positions.Count;
                for (var k = 0; k < points.Count; k++)
                {
                    var p = points[k];
                    mesh.Positions.Add(new Vector3(p.X, p.Y, z));
                    mesh.Normals.Add(normal);
                    mesh.Outline.Add(outlineOf[k]);
                    mesh.Uvs.Add(new Vector2(p.X / size.X + 0.5f, 0.5f - p.Y / size.Y));
                }
                foreach (var (ta, tb, tc) in triangles)
                {
                    uint a = (uint)order[(int)ta], b = (uint)order[(int)tb], c = (uint)order[(int)tc];
                    mesh.Indices.Add(at + a);
                    mesh.Indices.Add(at + (flip ? c : b));
                    mesh.Indices.Add(at + (flip ? b : c));
                }
            }
            foreach (var ring in rings)
            {
                var n = ring.Count;
                var corner = Corners(ring);
                var perimeter = 0f;
                for (var i = 0; i < n; i++)
                    perimeter += Vector2.Distance(ring[i], ring[(i + 1) % n]);
                perimeter = MathF.Max(perimeter, 1e-6f);
                var along = 0f;
                for (var i = 0; i < n; i++)
                {
                    var a = ring[i];
                    var b = ring[(i + 1) % n];
                    var edge = b - a;
                    if (edge.LengthSquared() < 1e-12f)
                        continue;
                    var normal = Vector3.Normalize(new Vector3(edge.Y, -edge.X, 0));
                    float u0 = along / perimeter, u1 = (along + edge.Length()) / perimeter;
                    along += edge.Length();
                    mesh.Quad(new Vector3(a.X, a.Y, back), new Vector3(b.X, b.Y, back), new Vector3(b.X, b.Y, front), new Vector3(a.X, a.Y, front), normal,
                        new[] { new Vector2(u0, 1), new Vector2(u1, 1), new Vector2(u1, 0), new Vector2(u0, 0) });
                    var ca = corner[i];
                    var cb = corner[(i + 1) % n];
                    mesh.Outline.Add(ca);
                    mesh.Outline.Add(cb);
                    mesh.Outline.Add(cb);
                    mesh.Outline.Add(ca);
                }
            }
        }
        return mesh;
    }

    /// <summary>How many times <paramref name="polygon"/> turns around <paramref name="p"/> (counter-clockwise positive); 0 = outside.</summary>
    internal static int Winding(Vector2 p, IReadOnlyList<Vector2> polygon)
    {
        var n = polygon.Count;
        var w = 0;
        for (var i = 0; i < n; i++)
        {
            Vector2 a = polygon[i], b = polygon[(i + 1) % n];
            var side = Cross(a, b, p);
            if (a.Y <= p.Y)
            {
                if (b.Y > p.Y && side > 0)
                    w++;
            }
            else if (b.Y <= p.Y && side < 0)
                w--;
        }
        return w;
    }

    /// <summary>
    /// One polygon walking <paramref name="rings"/> (an outline, counter-clockwise, then its holes, clockwise) as
    /// indices into their points laid end to end: each hole joined to the outline by a slit from its rightmost point to
    /// the nearest point it sees, walked there and back, so ear clipping fills around it.
    /// </summary>
    static List<int> Bridged(List<List<Vector2>> rings)
    {
        var starts = new List<int> { 0 };
        foreach (var r in rings)
            starts.Add(starts[^1] + r.Count);
        Vector2 Point(int k)
        {
            var r = starts.FindLastIndex(s => s <= k);
            return rings[r][k - starts[r]];
        }
        var order = Enumerable.Range(0, rings[0].Count).ToList();
        // Holes from the right: a later hole's slit never crosses an earlier one's walk.
        var holes = Enumerable.Range(1, rings.Count - 1).OrderByDescending(h => rings[h].Max(p => p.X)).ToList();
        static bool Crosses(Vector2 p, Vector2 q, Vector2 a, Vector2 b)
        {
            var shared = Vector2.DistanceSquared(a, p) < 1e-12f || Vector2.DistanceSquared(a, q) < 1e-12f
                         || Vector2.DistanceSquared(b, p) < 1e-12f || Vector2.DistanceSquared(b, q) < 1e-12f;
            return !shared && Cross(p, q, a) * Cross(p, q, b) < 0 && Cross(a, b, p) * Cross(a, b, q) < 0;
        }
        for (var done = 0; done < holes.Count; done++)
        {
            var h = holes[done];
            var hole = rings[h];
            var m = 0;
            for (var i = 1; i < hole.Count; i++)
            {
                if (hole[i].X > hole[m].X)
                    m = i;
            }
            var from = hole[m];
            bool EdgesClear(Vector2 to)
            {
                for (var i = 0; i < order.Count; i++)
                {
                    if (Crosses(from, to, Point(order[i]), Point(order[(i + 1) % order.Count])))
                        return false;
                }
                for (var k = done; k < holes.Count; k++)
                {
                    var ring = rings[holes[k]];
                    for (var i = 0; i < ring.Count; i++)
                    {
                        if (Crosses(from, to, ring[i], ring[(i + 1) % ring.Count]))
                            return false;
                    }
                }
                return true;
            }
            bool MidInside(Vector2 to)
            {
                var mid = (from + to) / 2;
                if (Winding(mid, rings[0]) == 0)
                    return false;
                for (var r = 1; r < rings.Count; r++)
                {
                    if (Winding(mid, rings[r]) != 0)
                        return false;
                }
                return true;
            }
            var candidates = Enumerable.Range(0, order.Count).OrderBy(i => Vector2.DistanceSquared(Point(order[i]), from)).ToList();
            // ponytail: no point seen (a degenerate path): the nearest one, which may leave a sliver.
            var at = candidates[0];
            foreach (var i in candidates)
            {
                var to = Point(order[i]);
                if (EdgesClear(to) && MidInside(to))
                {
                    at = i;
                    break;
                }
            }
            var walk = Enumerable.Range(0, hole.Count + 1).Select(i => starts[h] + (m + i) % hole.Count).ToList();
            walk.Add(order[at]);
            order.InsertRange(at + 1, walk);
        }
        return order;
    }

    /// <summary>The number of triangles.</summary>
    public int TriangleCount => Indices.Count / 3;

    static Vector2 NormalizeOrZero(Vector2 v)
    {
        var l = v.Length();
        return l > 0 && float.IsFinite(l) ? v / l : Vector2.Zero;
    }

    /// <summary>The path's contours as polygons: lines as they are, curves in short straight steps.</summary>
    internal static List<List<Vector2>> Contours(SKPath path)
    {
        var result = new List<List<Vector2>>();
        var current = new List<Vector2>();
        using var it = path.CreateRawIterator();
        var pts = new SKPoint[4];
        SKPathVerb verb;
        static Vector2 V(SKPoint p) => new(p.X, p.Y);
        while ((verb = it.Next(pts)) != SKPathVerb.Done)
        {
            switch (verb)
            {
                case SKPathVerb.Move:
                    if (current.Count > 2)
                        result.Add(current);
                    current = new List<Vector2> { V(pts[0]) };
                    break;
                case SKPathVerb.Line:
                    current.Add(V(pts[1]));
                    break;
                case SKPathVerb.Quad:
                case SKPathVerb.Conic:
                {
                    var a = current.Count > 0 ? current[^1] : V(pts[0]);
                    Vector2 b = V(pts[1]), c = V(pts[2]);
                    for (var i = 1; i <= 12; i++)
                    {
                        var t = i / 12f;
                        current.Add(a * (1 - t) * (1 - t) + b * 2 * t * (1 - t) + c * t * t);
                    }
                    break;
                }
                case SKPathVerb.Cubic:
                {
                    var a = current.Count > 0 ? current[^1] : V(pts[0]);
                    Vector2 b = V(pts[1]), c = V(pts[2]), d = V(pts[3]);
                    for (var i = 1; i <= 16; i++)
                    {
                        var t = i / 16f;
                        var u = 1 - t;
                        current.Add(a * u * u * u + b * 3 * u * u * t + c * 3 * u * t * t + d * t * t * t);
                    }
                    break;
                }
                case SKPathVerb.Close:
                    if (current.Count > 2)
                        result.Add(current);
                    current = new List<Vector2>();
                    break;
            }
        }
        if (current.Count > 2)
            result.Add(current);
        // A closing point equal to the first one is dropped.
        foreach (var c in result)
        {
            if (c.Count > 3 && Vector2.DistanceSquared(c[0], c[^1]) < 1e-8f)
                c.RemoveAt(c.Count - 1);
        }
        return result;
    }

    internal static float SignedArea(IReadOnlyList<Vector2> polygon)
    {
        var sum = 0f;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    static float Cross(Vector2 o, Vector2 a, Vector2 b)
    {
        var u = a - o;
        var v = b - o;
        return u.X * v.Y - u.Y * v.X;
    }

    /// <summary>Triangles of a simple counter-clockwise polygon, by clipping ears.</summary>
    internal static List<(uint A, uint B, uint C)> EarClip(IReadOnlyList<Vector2> polygon)
    {
        // Inside, or on the cut c to a (cutting there would pinch the outline): blocks an ear. A point on the outline's
        // own edges a b, b c does not, nor one on top of a corner (a hole's slit).
        static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c) =>
            Vector2.DistanceSquared(a, p) >= 1e-12f && Vector2.DistanceSquared(b, p) >= 1e-12f && Vector2.DistanceSquared(c, p) >= 1e-12f
            && Cross(a, b, p) > 1e-9f && Cross(b, c, p) > 1e-9f && Cross(c, a, p) >= -1e-9f;
        var left = Enumerable.Range(0, polygon.Count).ToList();
        var result = new List<(uint, uint, uint)>();
        var guard = 0;
        while (left.Count > 3 && guard < polygon.Count * polygon.Count)
        {
            guard++;
            var n = left.Count;
            // A point on top of its neighbour or on the straight line through both encloses nothing and is never an
            // ear: it leaves without a triangle.
            var flat = -1;
            for (var i = 0; i < n && flat < 0; i++)
            {
                Vector2 a = polygon[left[(i + n - 1) % n]], b = polygon[left[i]], c = polygon[left[(i + 1) % n]];
                if (MathF.Abs(Cross(a, b, c)) <= 1e-9f && Vector2.Dot(b - a, c - b) >= 0)
                    flat = i;
            }
            if (flat >= 0)
            {
                left.RemoveAt(flat);
                continue;
            }
            var ear = -1;
            for (var i = 0; i < n && ear < 0; i++)
            {
                int ia = left[(i + n - 1) % n], ib = left[i], ic = left[(i + 1) % n];
                Vector2 a = polygon[ia], b = polygon[ib], c = polygon[ic];
                if (Cross(a, b, c) <= 1e-9f)
                    continue;
                var blocked = false;
                foreach (var j in left)
                {
                    if (j == ia || j == ib || j == ic)
                        continue;
                    if (Inside(polygon[j], a, b, c))
                    {
                        blocked = true;
                        break;
                    }
                }
                if (!blocked)
                    ear = i;
            }
            // None found (a pinched outline): the most convex corner goes anyway, so no hole is left.
            if (ear < 0)
            {
                var best = float.NegativeInfinity;
                for (var i = 0; i < n; i++)
                {
                    var c = Cross(polygon[left[(i + n - 1) % n]], polygon[left[i]], polygon[left[(i + 1) % n]]);
                    if (c >= best)
                    {
                        best = c;
                        ear = i;
                    }
                }
            }
            result.Add(((uint)left[(ear + n - 1) % n], (uint)left[ear], (uint)left[(ear + 1) % n]));
            left.RemoveAt(ear);
        }
        if (left.Count == 3)
            result.Add(((uint)left[0], (uint)left[1], (uint)left[2]));
        return result;
    }
}

/// <summary>
/// A 3D model made in code: named, colored parts, each a <see cref="Mesh3D"/> with its own place (At, Turned, Scaled)
/// and optionally hung under another part (Inside), for <see cref="SkiaModel3D"/> and <see cref="SkiaScene3D.Model(string, Model3D)"/>.
/// A part is a node and a material of its own name, so SetNode* and SetMaterialColor drive it like a part of a model
/// file. The calls after <see cref="Part"/> change the part just added.
/// </summary>
public sealed class Model3D
{
    sealed class PartInfo
    {
        public string Name;
        public Mesh3D Mesh;
        public Color Color;
        public Vector3 Translation = Vector3.Zero;
        public Quaternion Rotation = Quaternion.Identity;
        public Vector3 Scale = Vector3.One;
        public string Parent;
        public Vector3 Emissive;
        public float Metallic, Roughness = 1;
    }

    readonly List<PartInfo> _parts = new();
    Scene3D _scene;

    /// <summary>Adds a part: a mesh in one color. Its name is its node's and its material's.</summary>
    public Model3D Part(string name, Mesh3D mesh, Color color)
    {
        _parts.Add(new PartInfo { Name = name, Mesh = mesh, Color = color });
        _scene = null;
        return this;
    }

    Model3D Last(Action<PartInfo> change)
    {
        if (_parts.Count > 0)
            change(_parts[^1]);
        _scene = null;
        return this;
    }

    /// <summary>Places the last part (in its parent's units).</summary>
    public Model3D At(float x, float y, float z) => Last(p => p.Translation = new Vector3(x, y, z));

    /// <summary>Turns the last part: degrees around x, y, z (in that order).</summary>
    public Model3D Turned(float x, float y, float z) => Last(p => p.Rotation = Math3D.Euler(x, y, z));

    /// <summary>Scales the last part.</summary>
    public Model3D Scaled(float x, float y, float z) => Last(p => p.Scale = new Vector3(x, y, z));

    /// <summary>Hangs the last part under another one by name: it moves, turns and hides with it.</summary>
    public Model3D Inside(string parent) => Last(p => p.Parent = parent);

    /// <summary>
    /// Makes the last part give off light in <paramref name="color"/>, <paramref name="strength"/> times as bright (glTF
    /// emissiveFactor and KHR_materials_emissive_strength): a lamp, a screen, embers. Over 1 it is brighter than white,
    /// which <see cref="Bloom"/> turns into a glow.
    /// </summary>
    public Model3D Emissive(Color color, float strength) => Last(p =>
    {
        var linear = Math3D.Linear(color);
        p.Emissive = new Vector3(linear.X, linear.Y, linear.Z) * MathF.Max(strength, 0);
    });

    /// <summary>
    /// The last part's surface, as glTF says it: <paramref name="metallic"/> 0 (paint, plastic, stone) to 1 (bare metal, in
    /// its own color), <paramref name="roughness"/> 0 (polished, mirrors what is around it) to 1 (matte, the default).
    /// </summary>
    public Model3D Surface(float metallic, float roughness) => Last(p =>
    {
        p.Metallic = Math.Clamp(metallic, 0, 1);
        p.Roughness = Math.Clamp(roughness, 0, 1);
    });

    /// <summary>The scene of these parts, made once and shared by every control that shows this model.</summary>
    internal Scene3D ToScene()
    {
        if (_scene != null)
            return _scene;
        var nodes = new Node3D[_parts.Count];
        var meshes = new Primitive3D[_parts.Count][];
        var materials = new Material3D[_parts.Count];
        for (var i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            var parent = p.Parent == null ? -1 : _parts.FindIndex(q => q.Name == p.Parent);
            nodes[i] = new Node3D
            {
                Name = p.Name,
                Parent = parent == i ? -1 : parent,
                Rest = new NodeTransform(p.Translation, p.Rotation, p.Scale),
                Mesh = i,
            };
            var n = p.Mesh.Positions.Count;
            meshes[i] = new[]
            {
                new Primitive3D
                {
                    Positions = p.Mesh.Positions.ToArray(),
                    Normals = p.Mesh.Normals.ToArray(),
                    // Only a mesh that gave one for every vertex keeps its own outline directions.
                    OutlineNormals = p.Mesh.Outline.Count == n ? p.Mesh.Outline.ToArray() : null,
                    Tangents = p.Mesh.Tangents.Count == n ? p.Mesh.Tangents.ToArray() : Array.Empty<Vector4>(),
                    Uvs = p.Mesh.Uvs.Count == n ? p.Mesh.Uvs.ToArray() : new Vector2[n],
                    Indices = p.Mesh.Indices.ToArray(),
                    Material = i,
                }
            };
            var color = p.Color ?? Colors.White;
            materials[i] = new Material3D
            {
                Name = p.Name,
                Color = Math3D.Linear(color),
                Blend = color.Alpha < 1,
                Emissive = p.Emissive,
                Metallic = p.Metallic,
                Roughness = p.Roughness,
            };
        }
        return _scene = Scene3D.Assemble(nodes, meshes, materials);
    }
}
