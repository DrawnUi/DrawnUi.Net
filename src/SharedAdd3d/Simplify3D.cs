// Port of meshoptimizer's edge-collapse simplifier (meshopt_simplifyWithAttributes, options 0, no vertex lock),
// MIT, Copyright (c) 2016-2025 Arseny Kapoulkine; through the pure Rust port meshopt-pure 1.3.0, which DrawnUI for
// Rust's levels of detail use: the same input gives the same triangles in both engines.
// This work is based on:
// Michael Garland and Paul S. Heckbert. Surface simplification using quadric error metrics. 1997
// Michael Garland. Quadric-based polygonal surface simplification. 1999
// Peter Lindstrom. Out-of-Core Simplification of Large Polygonal Models. 2000
// Matthias Teschner et al. Optimized Spatial Hashing for Collision Detection of Deformable Objects. 2003
// Hugues Hoppe. New Quadric Metric for Simplifying Meshes with Appearance Attributes. 1999
// Hugues Hoppe, Steve Marschner. Efficient Minimization of New Quadric Metric for Simplifying Meshes with Appearance Attributes. 2000

namespace DrawnUi.Add3d;

internal static class Simplify3D
{
    const uint None = ~0u;
    const byte Manifold = 0, Border = 1, Seam = 2, Complex = 3, Fringe = 4, Locked = 5;
    const int MaxAttributes = 32;

    static readonly bool[,] CanCollapseTable =
    {
        { true, true, true, true, true, true },
        { false, true, false, false, true, true },
        { false, false, true, false, false, true },
        { false, false, false, true, true, true },
        { false, false, false, false, true, false },
        { false, false, false, false, false, false },
    };

    static readonly bool[,] HasOppositeTable =
    {
        { true, true, true, true, true, true },
        { true, false, true, false, false, false },
        { true, true, true, false, false, true },
        { true, false, false, false, false, false },
        { true, false, false, false, false, false },
        { true, false, true, false, false, false },
    };

    static bool CanCollapse(byte k0, byte k1) => CanCollapseTable[k0, k1];
    static bool HasOpposite(byte k0, byte k1) => HasOppositeTable[k0, k1];

    struct V3 { public float X, Y, Z; public V3(float x, float y, float z) { X = x; Y = y; Z = z; } }

    struct Quadric { public float A00, A11, A22, A10, A20, A21, B0, B1, B2, C, W; }

    struct Grad { public float Gx, Gy, Gz, Gw; }

    struct Collapse { public uint V0, V1, Value; public float Error => BitConverter.UInt32BitsToSingle(Value); }

    struct Edge { public uint Next, Prev; }

    sealed class Adjacency
    {
        public readonly uint[] Offsets;
        public readonly Edge[] Data;

        public Adjacency(int indexCount, int vertexCount)
        {
            Offsets = new uint[vertexCount + 1];
            Data = new Edge[indexCount];
        }

        public ReadOnlySpan<Edge> Edges(uint v) => Data.AsSpan((int)Offsets[v], (int)(Offsets[v + 1] - Offsets[v]));

        public void Update(ReadOnlySpan<uint> indices, int vertexCount, uint[] remap)
        {
            Array.Clear(Offsets);
            foreach (var i in indices)
                Offsets[(remap != null ? remap[i] : i) + 1]++;
            uint offset = 0;
            for (var v = 1; v <= vertexCount; v++)
            {
                var count = Offsets[v];
                Offsets[v] = offset;
                offset += count;
            }
            for (var t = 0; t + 2 < indices.Length; t += 3)
            {
                uint a = indices[t], b = indices[t + 1], c = indices[t + 2];
                if (remap != null)
                    (a, b, c) = (remap[a], remap[b], remap[c]);
                Data[Offsets[a + 1]++] = new Edge { Next = b, Prev = c };
                Data[Offsets[b + 1]++] = new Edge { Next = c, Prev = a };
                Data[Offsets[c + 1]++] = new Edge { Next = a, Prev = b };
            }
            Offsets[0] = 0;
        }
    }

    static int HashBuckets(int count)
    {
        var buckets = 1;
        while (buckets < count + count / 4)
            buckets *= 2;
        return buckets;
    }

    /// <summary>The largest side of the box around the positions (xyz per vertex): what <see cref="Simplify"/>'s error is relative to.</summary>
    public static float Scale(ReadOnlySpan<float> positions)
    {
        Span<float> lo = stackalloc float[] { float.MaxValue, float.MaxValue, float.MaxValue };
        Span<float> hi = stackalloc float[] { -float.MaxValue, -float.MaxValue, -float.MaxValue };
        for (var i = 0; i + 2 < positions.Length; i += 3)
            for (var j = 0; j < 3; j++)
            {
                lo[j] = MathF.Min(lo[j], positions[i + j]);
                hi[j] = MathF.Max(hi[j], positions[i + j]);
            }
        return MathF.Max(0, MathF.Max(hi[0] - lo[0], MathF.Max(hi[1] - lo[1], hi[2] - lo[2])));
    }

    /// <summary>
    /// The triangles of <paramref name="indices"/> collapsed toward <paramref name="target"/> indices, keeping the
    /// surface's shape and its attributes (<paramref name="attributes"/>: <paramref name="weights"/>.Length per vertex,
    /// each scaled by its weight). <paramref name="error"/>: how far the surface moved, relative to <see cref="Scale"/>.
    /// </summary>
    public static uint[] Simplify(uint[] indices, float[] positions, float[] attributes, float[] weights, int target, float targetError, out float error)
    {
        var vertexCount = positions.Length / 3;
        var indexCount = indices.Length;
        var result = (uint[])indices.Clone();

        var adjacency = new Adjacency(indexCount, vertexCount);
        adjacency.Update(result, vertexCount, null);

        var remap = new uint[vertexCount];
        var wedge = new uint[vertexCount];
        BuildPositionRemap(remap, wedge, positions);

        var kind = new byte[vertexCount];
        var loop = new uint[vertexCount];
        var loopback = new uint[vertexCount];
        Classify(kind, loop, loopback, adjacency, remap, wedge);

        var vp = new V3[vertexCount];
        Rescale(vp, positions);

        // Attributes with a weight, scaled by it.
        var stride = weights.Length;
        Span<int> used = stackalloc int[MaxAttributes];
        var n = 0;
        for (var i = 0; i < stride && n < MaxAttributes; i++)
            if (weights[i] > 0)
                used[n++] = i;
        var va = new float[vertexCount * n];
        for (var i = 0; i < vertexCount; i++)
            for (var k = 0; k < n; k++)
                va[i * n + k] = attributes[i * stride + used[k]] * weights[used[k]];

        var vq = new Quadric[vertexCount];
        var aq = n != 0 ? new Quadric[vertexCount] : Array.Empty<Quadric>();
        var ag = n != 0 ? new Grad[vertexCount * n] : Array.Empty<Grad>();

        FillFaceQuadrics(vq, result, vp, remap);
        FillVertexQuadrics(vq, vp, remap);
        FillEdgeQuadrics(vq, result, vp, remap, kind, loop, loopback);
        if (n != 0)
            FillAttributeQuadrics(aq, ag, result, vp, va, n);

        var capacity = BoundEdgeCollapses(adjacency, indexCount, kind);
        var collapses = new Collapse[capacity];
        var order = new uint[capacity];
        var collapseRemap = new uint[vertexCount];
        var collapseLocked = new bool[vertexCount];

        var resultCount = indexCount;
        float resultError = 0, vertexError = 0;
        var errorLimit = targetError * targetError;

        while (resultCount > target)
        {
            var current = result.AsSpan(0, resultCount);
            adjacency.Update(current, vertexCount, remap);
            var count = PickEdgeCollapses(collapses, current, remap, kind, loop, loopback);
            if (count == 0)
                break;
            RankEdgeCollapses(collapses.AsSpan(0, count), vp, vq, va, aq, ag, n, remap, wedge, kind, loop, loopback);
            SortEdgeCollapses(order.AsSpan(0, count), collapses.AsSpan(0, count));
            var goal = (resultCount - target) / 3;
            for (var i = 0; i < vertexCount; i++)
                collapseRemap[i] = (uint)i;
            Array.Clear(collapseLocked);
            var done = PerformEdgeCollapses(collapseRemap, collapseLocked, collapses.AsSpan(0, count), order.AsSpan(0, count), remap, wedge, kind, loop, loopback, vp, adjacency, goal, errorLimit, ref resultError);
            if (done == 0)
                break;
            UpdateQuadrics(collapseRemap, vq, aq, ag, n, vp, remap, ref vertexError);
            RemapEdgeLoops(loop, collapseRemap);
            RemapEdgeLoops(loopback, collapseRemap);
            resultCount = RemapIndexBuffer(result.AsSpan(0, resultCount), collapseRemap, remap);
        }

        error = MathF.Sqrt(resultError);
        Array.Resize(ref result, resultCount);
        return result;
    }

    static uint PositionHash(float[] p, uint i)
    {
        uint x = BitConverter.SingleToUInt32Bits(p[i * 3]), y = BitConverter.SingleToUInt32Bits(p[i * 3 + 1]), z = BitConverter.SingleToUInt32Bits(p[i * 3 + 2]);
        x = x == 0x8000_0000 ? 0 : x;
        y = y == 0x8000_0000 ? 0 : y;
        z = z == 0x8000_0000 ? 0 : z;
        x ^= x >> 17;
        y ^= y >> 17;
        z ^= z >> 17;
        return unchecked(x * 73856093 ^ y * 19349663 ^ z * 83492791);
    }

    static void BuildPositionRemap(uint[] remap, uint[] wedge, float[] p)
    {
        var vertexCount = remap.Length;
        var table = new uint[HashBuckets(vertexCount)];
        Array.Fill(table, None);
        var mod = (uint)table.Length - 1;
        for (uint i = 0; i < vertexCount; i++)
        {
            var bucket = PositionHash(p, i) & mod;
            for (uint probe = 0; probe <= mod; probe++)
            {
                var item = table[bucket];
                if (item == None || p[item * 3] == p[i * 3] && p[item * 3 + 1] == p[i * 3 + 1] && p[item * 3 + 2] == p[i * 3 + 2])
                    break;
                bucket = (bucket + probe + 1) & mod;
            }
            if (table[bucket] == None)
                table[bucket] = i;
            remap[i] = table[bucket];
        }
        for (var i = 0; i < vertexCount; i++)
            wedge[i] = (uint)i;
        for (var i = 0; i < vertexCount; i++)
            if (remap[i] != i)
            {
                var r = remap[i];
                wedge[i] = wedge[r];
                wedge[r] = (uint)i;
            }
    }

    static bool HasEdge(Adjacency adjacency, uint a, uint b)
    {
        foreach (var e in adjacency.Edges(a))
            if (e.Next == b)
                return true;
        return false;
    }

    static void Classify(byte[] result, uint[] loop, uint[] loopback, Adjacency adjacency, uint[] remap, uint[] wedge)
    {
        var vertexCount = result.Length;
        Array.Fill(loop, None);
        Array.Fill(loopback, None);
        var openinc = loopback;
        var openout = loop;
        for (uint vertex = 0; vertex < vertexCount; vertex++)
            foreach (var edge in adjacency.Edges(vertex))
            {
                var target = edge.Next;
                if (target == vertex)
                {
                    openinc[vertex] = vertex;
                    openout[vertex] = vertex;
                }
                else if (!HasEdge(adjacency, target, vertex))
                {
                    openinc[target] = openinc[target] == None ? vertex : target;
                    openout[vertex] = openout[vertex] == None ? target : vertex;
                }
            }

        for (var i = 0; i < vertexCount; i++)
        {
            var iu = (uint)i;
            if (remap[i] == iu)
            {
                if (wedge[i] == iu)
                {
                    uint openi = openinc[i], openo = openout[i];
                    result[i] = openi == None && openo == None ? Manifold
                        : openi != None && openo != None && remap[openi] == remap[openo] && openi != iu ? Seam
                        : openi != iu && openo != iu ? Border
                        : Locked;
                }
                else if (wedge[wedge[i]] == iu)
                {
                    var w = wedge[i];
                    uint openiv = openinc[i], openov = openout[i], openiw = openinc[w], openow = openout[w];
                    result[i] = openiv != None && openiv != iu && openov != None && openov != iu
                        && openiw != None && openiw != w && openow != None && openow != w
                        && remap[openiv] == remap[openow] && remap[openov] == remap[openiw] && remap[openiv] != remap[openov]
                        ? Seam
                        : Locked;
                }
                else
                    result[i] = Locked;
            }
            else
                result[i] = result[remap[i]];
        }
    }

    static void Rescale(V3[] result, float[] p)
    {
        float lx = float.MaxValue, ly = float.MaxValue, lz = float.MaxValue, hx = -float.MaxValue, hy = -float.MaxValue, hz = -float.MaxValue;
        for (var i = 0; i < result.Length; i++)
        {
            float x = p[i * 3], y = p[i * 3 + 1], z = p[i * 3 + 2];
            lx = lx > x ? x : lx; ly = ly > y ? y : ly; lz = lz > z ? z : lz;
            hx = hx < x ? x : hx; hy = hy < y ? y : hy; hz = hz < z ? z : hz;
        }
        var extent = 0f;
        extent = hx - lx < extent ? extent : hx - lx;
        extent = hy - ly < extent ? extent : hy - ly;
        extent = hz - lz < extent ? extent : hz - lz;
        var scale = extent == 0 ? 0 : 1 / extent;
        for (var i = 0; i < result.Length; i++)
            result[i] = new V3((p[i * 3] - lx) * scale, (p[i * 3 + 1] - ly) * scale, (p[i * 3 + 2] - lz) * scale);
    }

    static float Normalize(ref V3 v)
    {
        var length = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        if (length > 0)
        {
            v.X /= length;
            v.Y /= length;
            v.Z /= length;
        }
        return length;
    }

    static void Add(ref Quadric q, in Quadric r)
    {
        q.A00 += r.A00; q.A11 += r.A11; q.A22 += r.A22;
        q.A10 += r.A10; q.A20 += r.A20; q.A21 += r.A21;
        q.B0 += r.B0; q.B1 += r.B1; q.B2 += r.B2;
        q.C += r.C; q.W += r.W;
    }

    static void Add(ref Grad g, in Grad r)
    {
        g.Gx += r.Gx; g.Gy += r.Gy; g.Gz += r.Gz; g.Gw += r.Gw;
    }

    static float Eval(in Quadric q, in V3 v)
    {
        var rx = (q.B0 + q.A10 * v.Y) * 2;
        var ry = (q.B1 + q.A21 * v.Z) * 2;
        var rz = (q.B2 + q.A20 * v.X) * 2;
        rx += q.A00 * v.X;
        ry += q.A11 * v.Y;
        rz += q.A22 * v.Z;
        return q.C + rx * v.X + ry * v.Y + rz * v.Z;
    }

    static float Error(in Quadric q, in V3 v)
    {
        var r = Eval(q, v);
        var s = q.W == 0 ? 0 : 1 / q.W;
        return MathF.Abs(r) * s;
    }

    static float ErrorAttr(in Quadric q, ReadOnlySpan<Grad> g, in V3 v, ReadOnlySpan<float> va)
    {
        var r = Eval(q, v);
        for (var k = 0; k < g.Length; k++)
        {
            var gk = g[k];
            var gv = v.X * gk.Gx + v.Y * gk.Gy + v.Z * gk.Gz + gk.Gw;
            r += va[k] * (va[k] * q.W - 2 * gv);
        }
        return MathF.Abs(r);
    }

    static Quadric FromPlane(float a, float b, float c, float d, float w)
    {
        float aw = a * w, bw = b * w, cw = c * w, dw = d * w;
        return new Quadric { A00 = a * aw, A11 = b * bw, A22 = c * cw, A10 = a * bw, A20 = a * cw, A21 = b * cw, B0 = a * dw, B1 = b * dw, B2 = c * dw, C = d * dw, W = w };
    }

    static Quadric FromPoint(float x, float y, float z, float w) =>
        new() { A00 = w, A11 = w, A22 = w, B0 = -x * w, B1 = -y * w, B2 = -z * w, C = (x * x + y * y + z * z) * w, W = w };

    static V3 Sub(in V3 a, in V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    static V3 Cross(in V3 a, in V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    static Quadric FromTriangle(in V3 p0, in V3 p1, in V3 p2, float weight)
    {
        var normal = Cross(Sub(p1, p0), Sub(p2, p0));
        var area = Normalize(ref normal);
        var distance = normal.X * p0.X + normal.Y * p0.Y + normal.Z * p0.Z;
        return FromPlane(normal.X, normal.Y, normal.Z, -distance, MathF.Sqrt(area) * weight);
    }

    static Quadric FromTriangleEdge(in V3 p0, in V3 p1, in V3 p2, float weight)
    {
        var p10 = Sub(p1, p0);
        var lengthsq = p10.X * p10.X + p10.Y * p10.Y + p10.Z * p10.Z;
        var length = MathF.Sqrt(lengthsq);
        var p20 = Sub(p2, p0);
        var p20p = p20.X * p10.X + p20.Y * p10.Y + p20.Z * p10.Z;
        var perp = new V3(p20.X * lengthsq - p10.X * p20p, p20.Y * lengthsq - p10.Y * p20p, p20.Z * lengthsq - p10.Z * p20p);
        Normalize(ref perp);
        var distance = perp.X * p0.X + perp.Y * p0.Y + perp.Z * p0.Z;
        return FromPlane(perp.X, perp.Y, perp.Z, -distance, length * weight);
    }

    static Quadric FromAttributes(Span<Grad> g, in V3 p0, in V3 p1, in V3 p2, ReadOnlySpan<float> va0, ReadOnlySpan<float> va1, ReadOnlySpan<float> va2)
    {
        var v0 = Sub(p1, p0);
        var v1 = Sub(p2, p0);
        var normal = Cross(v0, v1);
        var w = MathF.Sqrt(normal.X * normal.X + normal.Y * normal.Y + normal.Z * normal.Z) * 0.5f;
        var d00 = v0.X * v0.X + v0.Y * v0.Y + v0.Z * v0.Z;
        var d01 = v0.X * v1.X + v0.Y * v1.Y + v0.Z * v1.Z;
        var d11 = v1.X * v1.X + v1.Y * v1.Y + v1.Z * v1.Z;
        var denom = d00 * d11 - d01 * d01;
        var denomr = denom == 0 ? 0 : 1 / denom;
        var gx1 = (d11 * v0.X - d01 * v1.X) * denomr;
        var gx2 = (d00 * v1.X - d01 * v0.X) * denomr;
        var gy1 = (d11 * v0.Y - d01 * v1.Y) * denomr;
        var gy2 = (d00 * v1.Y - d01 * v0.Y) * denomr;
        var gz1 = (d11 * v0.Z - d01 * v1.Z) * denomr;
        var gz2 = (d00 * v1.Z - d01 * v0.Z) * denomr;
        var q = new Quadric { W = w };
        for (var k = 0; k < g.Length; k++)
        {
            float a0 = va0[k], a1 = va1[k], a2 = va2[k];
            var gx = gx1 * (a1 - a0) + gx2 * (a2 - a0);
            var gy = gy1 * (a1 - a0) + gy2 * (a2 - a0);
            var gz = gz1 * (a1 - a0) + gz2 * (a2 - a0);
            var gw = a0 - p0.X * gx - p0.Y * gy - p0.Z * gz;
            q.A00 += w * (gx * gx);
            q.A11 += w * (gy * gy);
            q.A22 += w * (gz * gz);
            q.A10 += w * (gy * gx);
            q.A20 += w * (gz * gx);
            q.A21 += w * (gz * gy);
            q.B0 += w * (gx * gw);
            q.B1 += w * (gy * gw);
            q.B2 += w * (gz * gw);
            q.C += w * (gw * gw);
            g[k] = new Grad { Gx = w * gx, Gy = w * gy, Gz = w * gz, Gw = w * gw };
        }
        return q;
    }

    static void FillFaceQuadrics(Quadric[] vq, uint[] indices, V3[] vp, uint[] remap)
    {
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            uint i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
            var q = FromTriangle(vp[i0], vp[i1], vp[i2], 1);
            Add(ref vq[remap[i0]], q);
            Add(ref vq[remap[i1]], q);
            Add(ref vq[remap[i2]], q);
        }
    }

    static void FillVertexQuadrics(Quadric[] vq, V3[] vp, uint[] remap)
    {
        // A very small weight: better triangulation and numerical stability, shape and error unchanged.
        for (var i = 0; i < vq.Length; i++)
        {
            if (remap[i] != i)
                continue;
            var p = vp[i];
            Add(ref vq[i], FromPoint(p.X, p.Y, p.Z, vq[i].W * 1e-7f));
        }
    }

    static void FillEdgeQuadrics(Quadric[] vq, uint[] indices, V3[] vp, uint[] remap, byte[] kind, uint[] loop, uint[] loopback)
    {
        ReadOnlySpan<int> next = stackalloc int[] { 1, 2, 0, 1 };
        for (var t = 0; t + 2 < indices.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                uint i0 = indices[t + e], i1 = indices[t + next[e]];
                byte k0 = kind[i0], k1 = kind[i1];
                if (k0 == Manifold || k1 == Manifold)
                    continue;
                if (k0 != Border && k0 != Seam && k0 != Fringe && k1 != Border && k1 != Seam && k1 != Fringe)
                    continue;
                if ((k0 == Border || k0 == Seam) && loop[i0] != i1)
                    continue;
                if ((k1 == Border || k1 == Seam) && loopback[i1] != i0)
                    continue;
                if ((k0 == Fringe || k1 == Fringe) && (k0 == Complex || k1 == Complex))
                    continue;
                var i2 = indices[t + next[e + 1]];
                var weight = k0 == Seam || k1 == Seam ? 0.5f : 10f;
                var q = FromTriangleEdge(vp[i0], vp[i1], vp[i2], weight);
                var qt = FromTriangle(vp[i0], vp[i1], vp[i2], weight);
                qt.W = 0;
                Add(ref q, qt);
                Add(ref vq[remap[i0]], q);
                Add(ref vq[remap[i1]], q);
            }
    }

    static void FillAttributeQuadrics(Quadric[] aq, Grad[] ag, uint[] indices, V3[] vp, float[] va, int n)
    {
        Span<Grad> g = stackalloc Grad[n];
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            int i0 = (int)indices[t], i1 = (int)indices[t + 1], i2 = (int)indices[t + 2];
            var qa = FromAttributes(g, vp[i0], vp[i1], vp[i2], va.AsSpan(i0 * n, n), va.AsSpan(i1 * n, n), va.AsSpan(i2 * n, n));
            foreach (var i in stackalloc[] { i0, i1, i2 })
            {
                Add(ref aq[i], qa);
                for (var k = 0; k < n; k++)
                    Add(ref ag[i * n + k], g[k]);
            }
        }
    }

    static bool HasTriangleFlip(in V3 a, in V3 b, in V3 c, in V3 d)
    {
        var eb = Sub(b, a);
        var nbc = Cross(eb, Sub(c, a));
        var nbd = Cross(eb, Sub(d, a));
        var ndp = nbc.X * nbd.X + nbc.Y * nbd.Y + nbc.Z * nbd.Z;
        var abc = nbc.X * nbc.X + nbc.Y * nbc.Y + nbc.Z * nbc.Z;
        var abd = nbd.X * nbd.X + nbd.Y * nbd.Y + nbd.Z * nbd.Z;
        return ndp <= 0.25f * MathF.Sqrt(abc * abd);
    }

    static bool HasTriangleFlipsCollapse(Adjacency adjacency, V3[] vp, uint[] collapseRemap, uint i0, uint i1)
    {
        foreach (var e in adjacency.Edges(i0))
        {
            uint a = collapseRemap[e.Next], b = collapseRemap[e.Prev];
            if (a == i1 || b == i1 || a == b)
                continue;
            if (HasTriangleFlip(vp[a], vp[b], vp[i0], vp[i1]))
                return true;
        }
        return false;
    }

    static uint ComplexTarget(uint v, uint target, uint[] remap, uint[] loop, uint[] loopback)
    {
        var r = remap[target];
        uint lv = loop[v], lbv = loopback[v];
        return lv != None && remap[lv] == r ? lv : lbv != None && remap[lbv] == r ? lbv : target;
    }

    static (uint, uint) SeamPair(uint i0, uint i1, uint[] wedge, uint[] loop, uint[] loopback)
    {
        var s0 = wedge[i0];
        var s1 = loop[i0] == i1 ? loopback[s0] : loop[s0];
        return (s0, s1 != None ? s1 : wedge[i1]);
    }

    static int BoundEdgeCollapses(Adjacency adjacency, int indexCount, byte[] kind)
    {
        var dual = 0;
        for (var i = 0; i < kind.Length; i++)
            if (kind[i] == Manifold || kind[i] == Seam)
                dual += (int)(adjacency.Offsets[i + 1] - adjacency.Offsets[i]);
        return indexCount - dual / 2 + 3;
    }

    static int PickEdgeCollapses(Collapse[] collapses, ReadOnlySpan<uint> indices, uint[] remap, byte[] kind, uint[] loop, uint[] loopback)
    {
        var count = 0;
        for (var t = 0; t + 2 < indices.Length; t += 3)
        {
            if (count + 3 > collapses.Length)
                break;
            for (var e = 0; e < 3; e++)
            {
                uint i0 = indices[t + e], i1 = indices[t + (e + 1) % 3];
                if (remap[i0] == remap[i1])
                    continue;
                byte k0 = kind[i0], k1 = kind[i1];
                if (!(CanCollapse(k0, k1) | CanCollapse(k1, k0)))
                    continue;
                if (HasOpposite(k0, k1) && remap[i1] > remap[i0])
                    continue;
                if ((k0 == Border || k0 == Seam) && k1 != Manifold && loop[i0] != i1)
                    continue;
                if ((k1 == Border || k1 == Seam) && k0 != Manifold && loopback[i1] != i0)
                    continue;
                collapses[count++] = CanCollapse(k0, k1) & CanCollapse(k1, k0)
                    ? new Collapse { V0 = i0, V1 = i1, Value = 1 }
                    : CanCollapse(k0, k1) ? new Collapse { V0 = i0, V1 = i1 } : new Collapse { V0 = i1, V1 = i0 };
            }
        }
        return count;
    }

    static void RankEdgeCollapses(Span<Collapse> collapses, V3[] vp, Quadric[] vq, float[] va, Quadric[] aq, Grad[] ag, int n,
        uint[] remap, uint[] wedge, byte[] kind, uint[] loop, uint[] loopback)
    {
        float Attr(uint v, uint t) => ErrorAttr(aq[v], ag.AsSpan((int)v * n, n), vp[t], va.AsSpan((int)t * n, n));
        for (var c = 0; c < collapses.Length; c++)
        {
            uint i0 = collapses[c].V0, i1 = collapses[c].V1;
            var bidi = collapses[c].Value != 0;
            var ei = Error(vq[remap[i0]], vp[i1]);
            var ej = bidi ? Error(vq[remap[i1]], vp[i0]) : float.MaxValue;
            if (n != 0)
            {
                ei += Attr(i0, i1);
                ej += bidi ? Attr(i1, i0) : 0;
                if (kind[i0] == Seam)
                {
                    var (s0, s1) = SeamPair(i0, i1, wedge, loop, loopback);
                    ei += Attr(s0, s1);
                    ej += bidi ? Attr(s1, s0) : 0;
                }
                else
                {
                    var k0 = kind[i0];
                    if (k0 == Complex || k0 == Fringe)
                        for (var v = wedge[i0]; v != i0; v = wedge[v])
                            ei += Attr(v, ComplexTarget(v, i1, remap, loop, loopback));
                    var k1 = kind[i1];
                    if ((k1 == Complex || k1 == Fringe) && bidi)
                        for (var v = wedge[i1]; v != i1; v = wedge[v])
                            ej += Attr(v, ComplexTarget(v, i0, remap, loop, loopback));
                }
            }
            var rev = bidi & (ej < ei);
            collapses[c].V0 = rev ? i1 : i0;
            collapses[c].V1 = rev ? i0 : i1;
            collapses[c].Value = BitConverter.SingleToUInt32Bits(ej < ei ? ej : ei);
        }
    }

    static void SortEdgeCollapses(Span<uint> order, ReadOnlySpan<Collapse> collapses)
    {
        const int bits = 12, bins = 2048 + 512;
        static int Key(in Collapse c) => (int)Math.Min((c.Value << 1) >> (32 - bits), bins - 1);
        Span<uint> histogram = stackalloc uint[bins];
        histogram.Clear();
        foreach (var c in collapses)
            histogram[Key(c)]++;
        uint sum = 0;
        for (var i = 0; i < bins; i++)
        {
            var count = histogram[i];
            histogram[i] = sum;
            sum += count;
        }
        for (var i = 0; i < collapses.Length; i++)
            order[(int)histogram[Key(collapses[i])]++] = (uint)i;
    }

    static int PerformEdgeCollapses(uint[] collapseRemap, bool[] collapseLocked, ReadOnlySpan<Collapse> collapses, ReadOnlySpan<uint> order,
        uint[] remap, uint[] wedge, byte[] kind, uint[] loop, uint[] loopback, V3[] vp, Adjacency adjacency, int triangleGoal, float errorLimit, ref float resultError)
    {
        var count = collapses.Length;
        int edgeCollapses = 0, triangleCollapses = 0, edgeGoal = triangleGoal / 2;
        foreach (var o in order)
        {
            var c = collapses[(int)o];
            if (c.Error > errorLimit || triangleCollapses >= triangleGoal)
                break;
            var errorGoal = edgeGoal < count ? 1.5f * collapses[(int)order[edgeGoal]].Error : float.MaxValue;
            if (c.Error > errorGoal && c.Error > resultError && triangleCollapses > triangleGoal / 6)
                break;
            uint i0 = c.V0, i1 = c.V1, r0 = remap[i0], r1 = remap[i1];
            var k = kind[i0];
            if (collapseLocked[r0] | collapseLocked[r1])
                continue;
            if (HasTriangleFlipsCollapse(adjacency, vp, collapseRemap, r0, r1))
            {
                edgeGoal++;
                continue;
            }
            if (k == Complex || k == Fringe)
            {
                collapseRemap[i0] = i1;
                for (var v = wedge[i0]; v != i0; v = wedge[v])
                    collapseRemap[v] = ComplexTarget(v, i1, remap, loop, loopback);
            }
            else if (k == Seam)
            {
                var (s0, s1) = SeamPair(i0, i1, wedge, loop, loopback);
                collapseRemap[i0] = i1;
                collapseRemap[s0] = s1;
            }
            else
                collapseRemap[i0] = i1;
            collapseLocked[r0] = true;
            collapseLocked[r1] = true;
            triangleCollapses += k == Border ? 1 : 2;
            edgeCollapses++;
            resultError = resultError < c.Error ? c.Error : resultError;
        }
        return edgeCollapses;
    }

    static void UpdateQuadrics(uint[] collapseRemap, Quadric[] vq, Quadric[] aq, Grad[] ag, int n, V3[] vp, uint[] remap, ref float vertexError)
    {
        for (var i = 0; i < collapseRemap.Length; i++)
        {
            var target = collapseRemap[i];
            if (target == i)
                continue;
            int i0 = i, i1 = (int)target;
            int r0 = (int)remap[i0], r1 = (int)remap[i1];
            if (i0 == r0)
                Add(ref vq[r1], vq[r0]);
            if (n != 0)
            {
                Add(ref aq[i1], aq[i0]);
                for (var k = 0; k < n; k++)
                    Add(ref ag[i1 * n + k], ag[i0 * n + k]);
                if (i0 == r0)
                {
                    var derr = Error(vq[r0], vp[r1]);
                    vertexError = vertexError < derr ? derr : vertexError;
                }
            }
        }
    }

    static int RemapIndexBuffer(Span<uint> indices, uint[] collapseRemap, uint[] remap)
    {
        var write = 0;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            uint v0 = collapseRemap[indices[i]], v1 = collapseRemap[indices[i + 1]], v2 = collapseRemap[indices[i + 2]];
            uint r0 = remap[v0], r1 = remap[v1], r2 = remap[v2];
            if (r0 != r1 && r0 != r2 && r1 != r2)
            {
                indices[write] = v0;
                indices[write + 1] = v1;
                indices[write + 2] = v2;
                write += 3;
            }
        }
        return write;
    }

    static void RemapEdgeLoops(uint[] loop, uint[] collapseRemap)
    {
        for (var i = 0; i < loop.Length; i++)
            if (loop[i] != None)
            {
                var l = loop[i];
                var r = collapseRemap[l];
                loop[i] = i == r ? (loop[l] != None ? collapseRemap[loop[l]] : None) : r;
            }
    }
}
