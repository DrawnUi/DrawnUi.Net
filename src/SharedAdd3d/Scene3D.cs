#nullable disable
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.CompilerServices;

namespace DrawnUi.Add3d;

internal sealed class Node3D
{
    public string Name = "";
    public int Parent = -1;
    public NodeTransform Rest;
    public int Mesh = -1;
    public int Skin = -1;
}

internal sealed class Primitive3D
{
    public Vector3[] Positions;
    public Vector4[] Colors;

    /// <summary>It has vertex colors, or maps with texture coordinates of their own.</summary>
    public bool HasOwnStreams => Colors != null || NormalMetalUvs != null;

    public int TargetCount;
    // Vertex-major XYZ deltas for position, normal and tangent. Matches shared DUI_MORPH.
    public Vector4[] Deltas;
    public Vector3 Position(int v, in MorphWeights3D weights)
    {
        var at = Positions[v];
        for (int j = 0; j < TargetCount; j++)
        {
            var d = Deltas[(v * TargetCount + j) * 3];
            at += weights[j] * new Vector3(d.X, d.Y, d.Z);
        }
        return at;
    }
    public Vector3[] Normals;
    (Vector3, float)? _sphere;

    /// <summary>The sphere around this primitive at rest (its box's middle and half diagonal), in the mesh's own space; made the first time.</summary>
    public (Vector3 Center, float Radius) Sphere => _sphere ??= Positions.Length == 0 ? (Vector3.Zero, 0)
        : Positions.Aggregate((Lo: new Vector3(float.MaxValue), Hi: new Vector3(float.MinValue)), (b, v) => (Vector3.Min(b.Lo, v), Vector3.Max(b.Hi, v)), b => ((b.Lo + b.Hi) * 0.5f, (b.Hi - b.Lo).Length() * 0.5f));
    /// <summary>The directions an outline pushes each vertex along, given by a shape made in code; null = <see cref="OutlineDirections"/> makes them.</summary>
    public Vector3[] OutlineNormals;

    /// <summary>
    /// The outline directions: given, else the normals averaged per position, made the first time a GPU uploads this
    /// primitive and kept, so every control showing the scene and every GPU context reads the same array.
    /// </summary>
    // A race between two render threads only makes the same array twice; either is kept.
    public Vector3[] OutlineDirections() => OutlineNormals ??= Scene3D.AveragedNormals(Positions, Normals);
    public Vector2[] Uvs;
    public Vector4[] NormalMetalUvs, EmissionOcclusionUvs;
    /// <summary>Joint indices as floats, empty when not skinned.</summary>
    public Vector4[] Joints = Array.Empty<Vector4>();
    public Vector4[] Weights = Array.Empty<Vector4>();
    /// <summary>glTF TANGENT (xyz, w = the bitangent's sign); empty = none, the normal map takes its frame from the texture coordinates.</summary>
    public Vector4[] Tangents = Array.Empty<Vector4>();
    public uint[] Indices;
    /// <summary>Its levels of detail once made (<see cref="Lod3D"/>), simplest last; null until then or without any.</summary>
    public volatile Lod3D.Level[] Levels;
    public int Material = -1;

    /// <summary>The triangles' box tree for rays (taps, points hidden behind the model), made at the first ray; rigid primitives only.</summary>
    public RayTree Tree;
}

internal sealed class Material3D
{
    public string Name = "";
    /// <summary>Linear RGBA.</summary>
    public Vector4 Color = Vector4.One;
    public int Texture = -1;
    /// <summary>glTF roughnessFactor: 1 = matte (no highlight), toward 0 = glossy.</summary>
    public Vector2 Clearcoat, Anisotropy;
    public Vector3 Transmission;
    public float Roughness = 1;
    public bool DoubleSided;
    public bool Blend;
    /// <summary>glTF MASK: the alpha under which the surface is cut away; -1 for other modes.</summary>
    public float Mask = -1;
    /// <summary>glTF metallicFactor (1 when a file leaves it out; 0 for shapes made in code).</summary>
    public float Metallic;
    /// <summary>The maps besides the base color, images by index in <see cref="Scene3D.Images"/>, -1 = none: tangent-space
    /// normals (times <see cref="NormalScale"/>), metallic (blue) and roughness (green), light given off (sRGB, times
    /// <see cref="Emissive"/>), ambient occlusion (red, <see cref="OcclusionStrength"/> of it shows).</summary>
    public int NormalMap = -1, MetalRoughMap = -1, EmissiveMap = -1, OcclusionMap = -1;
    public float NormalScale = 1, OcclusionStrength = 1;
    /// <summary>Light the surface gives off, linear.</summary>
    public Vector3 Emissive;
    /// <summary>glTF KHR_materials_unlit: the base color as it is (light already in it, as a photoscan's), no light,
    /// shadow or glow; tone and fog still apply.</summary>
    public bool Unlit;
}

/// <summary>
/// One picture's pixels. A decoded one keeps them in native memory: they only wait to be copied to the GPU, and
/// a few hundred MB of them in managed arrays is more than the garbage collector can hold on iOS 27 (dotnet/runtime#136569).
/// </summary>
internal sealed unsafe class Image3D
{
    readonly byte[] _managed;
    readonly byte* _native;
    readonly int _length;

    /// <summary>Small pictures made in code: unpremultiplied RGBA, 4 bytes a pixel.</summary>
    public Image3D(int width, int height, byte[] rgba)
    {
        Width = width;
        Height = height;
        _managed = rgba;
        _length = rgba.Length;
    }

    /// <summary>Room for the pixels, to be filled through <see cref="Rgba"/>.</summary>
    public Image3D(int width, int height)
    {
        Width = width;
        Height = height;
        _length = checked(width * height * 4);
        _native = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)_length);
        GC.AddMemoryPressure(_length);
    }

    ~Image3D()
    {
        if (_native == null)
            return;
        System.Runtime.InteropServices.NativeMemory.Free(_native);
        GC.RemoveMemoryPressure(_length);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Unpremultiplied RGBA. Valid while this image is: keep it alive (GC.KeepAlive) past the last use of the span.</summary>
    public Span<byte> Rgba => _native != null ? new Span<byte>(_native, _length) : _managed;

    int _minAlpha = -1;

    /// <summary>Its lowest alpha (255 for none): whether a texel can cut a surface away. Read once.</summary>
    public int MinAlpha
    {
        get
        {
            if (_minAlpha >= 0)
                return _minAlpha;
            var min = 255;
            var rgba = Rgba;
            var i = 3;
            // Sixteen bytes at a time, the colors raised to 255: what is left is the alphas' minimum.
            var wide = MemoryMarshal.Cast<byte, Vector128<byte>>(rgba);
            if (Vector128.IsHardwareAccelerated && wide.Length > 0)
            {
                var colors = Vector128.Create(0x00FFFFFFu).AsByte();
                var low = Vector128<byte>.AllBitsSet;
                foreach (var texels in wide)
                    low = Vector128.Min(low, texels | colors);
                for (var k = 3; k < 16; k += 4)
                    min = Math.Min(min, low.GetElement(k));
                i += wide.Length * 16;
            }

            for (; i < rgba.Length && min > 0; i += 4)
                min = Math.Min(min, rgba[i]);
            GC.KeepAlive(this);
            return _minAlpha = min;
        }
    }
}

internal sealed class Skin3D
{
    public int[] Joints;
    public Matrix4x4[] InverseBind;
}

internal enum ChannelPath
{
    Translation,
    Rotation,
    Weights,
    Scale
}

internal sealed class Channel3D
{
    public int Node;
    public ChannelPath Path;
    public bool Step, Cubic;
    public int Width;
    public float[] Times;
    /// <summary>3 or 4 floats per key.</summary>
    public float[] Values;
}

internal sealed class Animation3D
{
    public string Name = "";
    public float Duration;
    public Channel3D[] Channels;
}

/// <summary>
/// A glTF scene on the CPU: read from a .glb, posed by its animations, hit by rays. One read per bytes, shared by every
/// control that shows them.
/// </summary>
internal sealed partial class Scene3D
{
    public Node3D[] Nodes;
    public Primitive3D[][] Meshes;
    public Material3D[] Materials;
    public Image3D[] Images = Array.Empty<Image3D>();
    public Skin3D[] Skins = Array.Empty<Skin3D>();
    public bool HasMorphs;
    public Animation3D[] Animations = Array.Empty<Animation3D>();
    /// <summary>Node indices with every parent before its children.</summary>
    public int[] Order;
    /// <summary>What the logs call it: its url, else the glTF scene's name.</summary>
    public string Name = "a glTF model";

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Skin3D, object> TooManyJoints = new();

    /// <summary>Says once per skin that it has more joints than the renderer moves: the joints past <paramref name="cap"/> stay at rest.</summary>
    internal bool OverJoints(int skin, int cap)
    {
        var s = Skins[skin];
        if (s.Joints.Length <= cap || !TooManyJoints.TryAdd(s, null))
            return false;
        if (Add3dSettings.LogEnabled)
            DrawnUi.Draw.Super.Log($"[SkiaModel3D] {Name} has a skin of {s.Joints.Length} joints, this GPU moves {cap}: the joints past them stay at rest");

        return true;
    }
    /// <summary>The scene's box at rest.</summary>
    public Vector3 BoundsMin, BoundsMax;
    /// <summary>The box around the model at rest and through all its animations: what a viewer's camera fits.</summary>
    public Vector3 PlayMin, PlayMax;
    (Vector3 Min, Vector3 Max)[] _animationBounds;
    /// <summary>The most joints any skin has.</summary>
    public int MaxJoints;

    /// <summary>Files read, by their bytes: every control showing the same array shares one scene, and the GPU keeps one copy.</summary>
    static readonly ConditionalWeakTable<byte[], Scene3D> SharedScenes = new();

    /// <summary>The scene of these bytes, read once while the bytes live; null and why when they cannot be read.</summary>
    public static Scene3D Shared(byte[] bytes, out string error)
    {
        error = null;
        if (bytes == null)
        {
            error = "no bytes";
            return null;
        }
        if (SharedScenes.TryGetValue(bytes, out var scene))
            return scene;
        try
        {
            scene = Load(bytes);
        }
        catch (Exception e)
        {
            error = e.Message;
            return null;
        }
        SharedScenes.AddOrUpdate(bytes, scene);
        return scene;
    }

    /// <summary>A scene from parts made in code (Model3D): no skins, no animations, no images.</summary>
    public static Scene3D Assemble(Node3D[] nodes, Primitive3D[][] meshes, Material3D[] materials)
    {
        var scene = new Scene3D { Nodes = nodes, Meshes = meshes, Materials = materials };
        scene.Finish();
        return scene;
    }

    /// <summary>The kinds of surfaces drawn, each once: the material, moved by joints, with animated shapes. Each kind takes one program.</summary>
    internal (int Material, bool Skinned, Primitive3D Surface)[] Looks => _looks ??= Nodes
        .Where(n => n.Mesh >= 0 && n.Mesh < Meshes.Length)
        .SelectMany(n => Meshes[n.Mesh].Select(p => (p.Material, Skinned: n.Skin >= 0 && n.Skin < Skins.Length && p.Joints.Length > 0, Surface: p)))
        .DistinctBy(l => (l.Material, l.Skinned, l.Surface.TargetCount > 0, l.Surface.HasOwnStreams))
        .ToArray();

    (int, bool, Primitive3D)[] _looks;

    /// <summary>Order, joint count and rest bounds, after the parts are in.</summary>
    void Finish()
    {
        var depth = new int[Nodes.Length];
        for (var i = 0; i < Nodes.Length; i++)
        {
            var d = 0;
            for (var p = Nodes[i].Parent; p >= 0 && d <= Nodes.Length; p = Nodes[p].Parent)
                d++;
            depth[i] = d;
        }
        Order = Enumerable.Range(0, Nodes.Length).OrderBy(i => depth[i]).ToArray();
        MaxJoints = Skins.Length == 0 ? 0 : Skins.Max(s => s.Joints.Length);
        (BoundsMin, BoundsMax) = RestBounds(-1);
        _animationBounds = new (Vector3, Vector3)[Animations.Length];
        _profiles = new Profile3D[Animations.Length];
        (PlayMin, PlayMax) = (BoundsMin, BoundsMax);
        Extent(-1, _restProfile = NewProfile());
        for (var a = 0; a < Animations.Length; a++)
        {
            // The outline comes with the box: every pose is worked out once, here, not again in the frame that first
            // shows the model.
            _animationBounds[a] = Extent(a, _profiles[a] = NewProfile());
            (PlayMin, PlayMax) = Union((PlayMin, PlayMax), _animationBounds[a]);
        }
    }

    Task _outlines;

    /// <summary>What a worker prepares of the model is there: it can go to the GPU without work left for the frame.</summary>
    internal bool Prepared => _outlines is not { IsCompleted: false };

    /// <summary>
    /// The outline directions of every surface, which go to the GPU with it: on a worker when the model is read on the
    /// UI thread (a file given as bytes). The browser has one thread: there each surface makes its own as it is uploaded.
    /// </summary>
    internal void PrepareOutlines()
    {
        if (OperatingSystem.IsBrowser())
            return;
        // A small model takes less than handing it over.
        if (Thread.CurrentThread.IsThreadPoolThread || Meshes.Sum(m => m.Sum(p => p.Positions.Length)) < 4000)
            Outlines();
        else
            _outlines = Task.Run(Outlines);
    }

    void Outlines()
    {
        foreach (var mesh in Meshes)
            foreach (var surface in mesh)
                surface.OutlineDirections();
    }

    /// <summary>
    /// One normal per position, the average of the normals there: an outline pushed along them stays closed at hard
    /// edges (a coin's rim, a box's corner). Positions are matched to 1/10000 of a unit, through a hash table in
    /// pooled arrays (no per-vertex allocation, no boxing).
    /// </summary>
    internal static Vector3[] AveragedNormals(Vector3[] positions, Vector3[] normals)
    {
        var n = positions?.Length ?? 0;
        var result = new Vector3[n];
        if (n == 0 || normals == null || normals.Length != n)
            return result;
        var size = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(16, n * 2));
        var mask = size - 1;
        var slots = ArrayPool<int>.Shared.Rent(size);
        var keys = ArrayPool<int>.Shared.Rent(n * 3);
        var groupOf = ArrayPool<int>.Shared.Rent(n);
        var sums = ArrayPool<Vector3>.Shared.Rent(n);
        try
        {
            System.Array.Fill(slots, -1, 0, size);
            var groups = 0;
            for (var i = 0; i < n; i++)
            {
                var p = positions[i];
                int x = Quantize(p.X), y = Quantize(p.Y), z = Quantize(p.Z);
                var h = (int)((uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791) & (uint)mask);
                int g;
                while (true)
                {
                    g = slots[h];
                    if (g < 0)
                    {
                        g = groups++;
                        slots[h] = g;
                        keys[g * 3] = x;
                        keys[g * 3 + 1] = y;
                        keys[g * 3 + 2] = z;
                        sums[g] = Vector3.Zero;
                        break;
                    }
                    if (keys[g * 3] == x && keys[g * 3 + 1] == y && keys[g * 3 + 2] == z)
                        break;
                    h = (h + 1) & mask;
                }
                sums[g] += normals[i];
                groupOf[i] = g;
            }
            for (var i = 0; i < n; i++)
            {
                var s = sums[groupOf[i]];
                var l = s.Length();
                result[i] = l > 0 ? s / l : Vector3.Zero;
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(slots);
            ArrayPool<int>.Shared.Return(keys);
            ArrayPool<int>.Shared.Return(groupOf);
            ArrayPool<Vector3>.Shared.Return(sums);
        }
        return result;
    }

    /// <summary>A coordinate in 1/10000 of a unit, rounded half away from zero.</summary>
    static int Quantize(float v) => (int)(v * 10_000 + (v < 0 ? -0.5f : 0.5f));

    /// <summary>The animation with this name, -1 when none.</summary>
    public int AnimationNamed(string name)
    {
        for (var i = 0; i < Animations.Length; i++)
            if (Animations[i].Name == name)
                return i;
        return -1;
    }

    public int NodeNamed(string name)
    {
        for (var i = 0; i < Nodes.Length; i++)
            if (Nodes[i].Name == name)
                return i;
        return -1;
    }

    public int MaterialNamed(string name)
    {
        for (var i = 0; i < Materials.Length; i++)
            if (Materials[i].Name == name)
                return i;
        return -1;
    }

    /// <summary>Nodes hidden: those <paramref name="own"/> says, with everything under them.</summary>
    public void Hidden(ReadOnlySpan<bool> own, Span<bool> hidden)
    {
        foreach (var i in Order)
        {
            var p = Nodes[i].Parent;
            hidden[i] = own[i] || (p >= 0 && hidden[p]);
        }
    }

    /// <summary>The name of the material a node's primitive is drawn with ("" when none).</summary>
    public string MaterialOf(int node, int primitive)
    {
        var mesh = Nodes[node].Mesh;
        if (mesh < 0 || primitive >= Meshes[mesh].Length)
            return "";
        var m = Meshes[mesh][primitive].Material;
        return m >= 0 && m < Materials.Length ? Materials[m].Name : "";
    }

    /// <summary>Every node's own transform as the file gives it.</summary>
    public void Rest(Span<NodeTransform> local)
    {
        for (var i = 0; i < Nodes.Length; i++)
            local[i] = Nodes[i].Rest;
    }

    /// <summary>
    /// Writes an animation's values at its time into the nodes it moves; a looped one wraps, a once-only one stops at
    /// its end.
    /// </summary>
    public void Apply(in Track track, Span<NodeTransform> local)
    {
        if (track.Animation < 0 || track.Animation >= Animations.Length)
            return;
        var a = Animations[track.Animation];
        float t;
        if (a.Duration <= 0)
            t = 0;
        else if (track.Looped)
        {
            t = track.Time % a.Duration;
            if (t < 0)
                t += a.Duration;
        }
        else
            t = Math.Clamp(track.Time, 0, a.Duration);

        Span<float> v = stackalloc float[4];
        foreach (var c in a.Channels)
        {
            if (c.Node < 0 || c.Node >= local.Length)
                continue;
            ref var l = ref local[c.Node];
            switch (c.Path)
            {
                case ChannelPath.Weights:
                    Sample(c, t, c.Width, l.Morph);
                    break;
                case ChannelPath.Translation:
                    Sample(c, t, 3, v);
                    l.T = new Vector3(v[0], v[1], v[2]);
                    break;
                case ChannelPath.Rotation:
                    Sample(c, t, 4, v);
                    l.R = Quaternion.Normalize(new Quaternion(v[0], v[1], v[2], v[3]));
                    break;
                case ChannelPath.Scale:
                    Sample(c, t, 3, v);
                    l.S = new Vector3(v[0], v[1], v[2]);
                    break;
            }
        }
    }

    /// <summary>Every node's world matrix from the local transforms, then placed by <paramref name="place"/>.</summary>
    public void World(ReadOnlySpan<NodeTransform> local, Span<Matrix4x4> world, in Matrix4x4 place)
    {
        foreach (var i in Order)
        {
            var own = local[i].ToMatrix();
            var p = Nodes[i].Parent;
            if (p >= 0)
                Math3D.Multiply(in own, in world[p], out world[i]);
            else
                Math3D.Multiply(in own, in place, out world[i]);
        }
    }

    /// <summary>The world matrices with one looped animation at this time (bounds, tests).</summary>
    public Matrix4x4[] Pose(int animation, float time)
    {
        var local = new NodeTransform[Nodes.Length];
        Rest(local);
        if (animation >= 0)
            Apply(new Track(animation, time, true), local);
        var world = new Matrix4x4[Nodes.Length];
        World(local, world, Matrix4x4.Identity);
        return world;
    }

    /// <summary>
    /// Each joint's skinning matrix of a skin in this pose (inverse bind, then the joint's world), into
    /// <paramref name="joints"/>; returns how many.
    /// </summary>
    public int JointMatrices(int skin, ReadOnlySpan<Matrix4x4> pose, Span<Matrix4x4> joints)
    {
        var s = Skins[skin];
        var n = Math.Min(s.Joints.Length, joints.Length);
        for (var j = 0; j < n; j++)
            Math3D.Multiply(in s.InverseBind[j], in pose[s.Joints[j]], out joints[j]);
        return n;
    }

    /// <summary>A primitive's vertices in the scene as posed: skinned by its joints, else moved by its node.</summary>
    public void PosedPositions(int node, Primitive3D primitive, ReadOnlySpan<Matrix4x4> pose, Span<Vector3> result, MorphWeights3D[] morph = null)
    {
        var weights = morph == null ? Nodes[node].Rest.Morph : morph[node];
        var skin = Nodes[node].Skin;
        var skinned = skin >= 0 && skin < Skins.Length && primitive.Joints.Length == primitive.Positions.Length;
        if (!skinned)
        {
            var m = pose[node];
            for (var v = 0; v < primitive.Positions.Length; v++)
                result[v] = Math3D.Transform(primitive.Position(v, weights), m);
            return;
        }

        var joints = new Matrix4x4[Skins[skin].Joints.Length];
        var count = JointMatrices(skin, pose, joints);
        for (var v = 0; v < primitive.Positions.Length; v++)
        {
            var at = primitive.Position(v, weights);
            var j = primitive.Joints[v];
            var w = primitive.Weights[v];
            var sum = Vector3.Zero;
            Add(ref sum, j.X, w.X);
            Add(ref sum, j.Y, w.Y);
            Add(ref sum, j.Z, w.Z);
            Add(ref sum, j.W, w.W);
            result[v] = sum;

            void Add(ref Vector3 total, float joint, float weight)
            {
                var k = (int)joint;
                if (k >= 0 && k < count)
                    total += Math3D.Transform(at, joints[k]) * weight;
            }
        }
    }

    /// <summary>
    /// The nearest surface a ray meets: node, primitive, distance; false when none. Hidden nodes and materials are
    /// passed through.
    /// </summary>
    public bool RayHit(ReadOnlySpan<Matrix4x4> pose, ReadOnlySpan<bool> hidden, ReadOnlySpan<MaterialOverride> materials,
        Vector3 from, Vector3 dir, out int hitNode, out int hitPrimitive, out float distance) =>
        Ray(pose, hidden, materials, from, dir, float.MaxValue, false, out hitNode, out hitPrimitive, out distance, out _);

    /// <summary>
    /// The nearest surface a ray meets, as <see cref="RayHit(ReadOnlySpan{Matrix4x4}, ReadOnlySpan{bool}, ReadOnlySpan{MaterialOverride}, Vector3, Vector3, out int, out int, out float)"/>,
    /// with its normal there (world, facing the ray's start) and its texture coordinate.
    /// </summary>
    public bool RayHit(ReadOnlySpan<Matrix4x4> pose, ReadOnlySpan<bool> hidden, ReadOnlySpan<MaterialOverride> materials,
        Vector3 from, Vector3 dir, out int hitNode, out int hitPrimitive, out float distance, out Vector3 normal, out Vector2 uv, MorphWeights3D[] morph = null)
    {
        normal = default;
        uv = default;
        if (!Ray(pose, hidden, materials, from, dir, float.MaxValue, false, out hitNode, out hitPrimitive, out distance, out var triangle, morph))
            return false;
        var primitive = Meshes[Nodes[hitNode].Mesh][hitPrimitive];
        var idx = primitive.Indices;
        uint ia = idx[triangle * 3], ib = idx[triangle * 3 + 1], ic = idx[triangle * 3 + 2];
        Vector3 a, b, c;
        var skin = Nodes[hitNode].Skin;
        if (primitive.TargetCount > 0 || (skin >= 0 && skin < Skins.Length && primitive.Joints.Length == primitive.Positions.Length))
        {
            PosedPositions(hitNode, primitive, pose, _rayScratch, morph);
            (a, b, c) = (_rayScratch[ia], _rayScratch[ib], _rayScratch[ic]);
        }
        else
        {
            var m = pose[hitNode];
            (a, b, c) = (Math3D.Transform(primitive.Positions[ia], m), Math3D.Transform(primitive.Positions[ib], m), Math3D.Transform(primitive.Positions[ic], m));
        }
        var n = Vector3.Cross(b - a, c - a);
        n = n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitZ;
        normal = Vector3.Dot(n, dir) > 0 ? -n : n;
        // Barycentric weights of the hit point in the world triangle.
        var p = from + dir * distance;
        Vector3 e1 = b - a, e2 = c - a, ep = p - a;
        float d11 = Vector3.Dot(e1, e1), d12 = Vector3.Dot(e1, e2), d22 = Vector3.Dot(e2, e2), dp1 = Vector3.Dot(ep, e1), dp2 = Vector3.Dot(ep, e2);
        var det = d11 * d22 - d12 * d12;
        float wb = 0, wc = 0;
        if (MathF.Abs(det) > 1e-20f)
        {
            wb = (d22 * dp1 - d12 * dp2) / det;
            wc = (d11 * dp2 - d12 * dp1) / det;
        }
        var uvs = primitive.Uvs;
        if (uvs != null && uvs.Length == primitive.Positions.Length)
            uv = uvs[ia] * (1 - wb - wc) + uvs[ib] * wb + uvs[ic] * wc;
        return true;
    }

    /// <summary>
    /// Whether any surface lies on the ray closer than <paramref name="limit"/> (in units of <paramref name="dir"/>):
    /// stops at the first one found. Hidden nodes and materials are passed through.
    /// </summary>
    public bool RayBlocked(ReadOnlySpan<Matrix4x4> pose, ReadOnlySpan<bool> hidden, ReadOnlySpan<MaterialOverride> materials,
        Vector3 from, Vector3 dir, float limit) =>
        Ray(pose, hidden, materials, from, dir, limit, true, out _, out _, out _, out _);

    /// <summary>Posed positions of skinned parts during a ray test, reused (rays run on the UI thread).</summary>
    [ThreadStatic] static Vector3[] _rayScratch;

    bool Ray(ReadOnlySpan<Matrix4x4> pose, ReadOnlySpan<bool> hidden, ReadOnlySpan<MaterialOverride> materials,
        Vector3 from, Vector3 dir, float limit, bool anyHit, out int hitNode, out int hitPrimitive, out float distance, out int hitTriangle, MorphWeights3D[] morph = null)
    {
        hitNode = -1;
        hitPrimitive = -1;
        hitTriangle = -1;
        distance = limit;
        for (var i = 0; i < Nodes.Length; i++)
        {
            var mesh = Nodes[i].Mesh;
            if (mesh < 0 || mesh >= Meshes.Length || (hidden.Length > i && hidden[i]))
                continue;
            var skin = Nodes[i].Skin;
            var primitives = Meshes[mesh];
            for (var p = 0; p < primitives.Length; p++)
            {
                var primitive = primitives[p];
                if (primitive.Material >= 0 && primitive.Material < materials.Length && materials[primitive.Material].Hidden)
                    continue;
                if (primitive.TargetCount == 0 && !(skin >= 0 && skin < Skins.Length && primitive.Joints.Length == primitive.Positions.Length))
                {
                    // A rigid part: the ray goes into the part's own space instead of every vertex out of it, and through
                    // its box tree. A point along a ray keeps its parameter through an affine map, so distances compare.
                    if (!Matrix4x4.Invert(pose[i], out var inverse))
                        continue;
                    primitive.Tree ??= RayTree.Build(primitive.Positions, primitive.Indices);
                    if (primitive.Tree.Hit(primitive.Positions, primitive.Indices, Math3D.Transform(from, inverse),
                            Math3D.TransformNormal(dir, inverse), ref distance, anyHit, ref hitTriangle))
                    {
                        hitNode = i;
                        hitPrimitive = p;
                        if (anyHit)
                            return true;
                    }
                    continue;
                }
                // A skinned part: its vertices where the pose puts them, tested one by one.
                if (_rayScratch == null || _rayScratch.Length < primitive.Positions.Length)
                    _rayScratch = new Vector3[primitive.Positions.Length];
                PosedPositions(i, primitive, pose, _rayScratch, morph);
                var at = _rayScratch;
                var idx = primitive.Indices;
                var n = (uint)primitive.Positions.Length;
                for (var k = 0; k + 2 < idx.Length; k += 3)
                {
                    uint a = idx[k], b = idx[k + 1], c = idx[k + 2];
                    if (a >= n || b >= n || c >= n)
                        continue;
                    if (RayTriangle(from, dir, at[(int)a], at[(int)b], at[(int)c], out var t) && t < distance)
                    {
                        distance = t;
                        hitNode = i;
                        hitPrimitive = p;
                        hitTriangle = k / 3;
                        if (anyHit)
                            return true;
                    }
                }
            }
        }
        return hitNode >= 0;
    }

    /// <summary>Poses sampled along each animation for the bounds: the view fits what the model does, not only its rest.</summary>
    const int BoundsSamples = 8;

    static (Vector3, Vector3) Union((Vector3 Min, Vector3 Max) a, (Vector3 Min, Vector3 Max) b) =>
        (Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max));

    /// <summary>The box around the model through one animation (sampled), worked out as the model is read.</summary>
    public (Vector3 Min, Vector3 Max) AnimationBounds(int animation) => _animationBounds[animation];

    /// <summary>
    /// The box around the model at rest (<paramref name="animation"/> -1), or through one animation of the file (a
    /// chest's opening lid, a character's swing), sampled: a view fitted to it does not cut the model while it plays.
    /// </summary>
    (Vector3, Vector3) RestBounds(int animation) => Extent(animation, null);

    /// <summary>
    /// The box around the model at rest (<paramref name="animation"/> -1) or through one animation, sampled. With
    /// <paramref name="profile"/>, also the model's outline turned around its vertical axis: per height band, how far
    /// from the axis it reaches.
    /// </summary>
    (Vector3, Vector3) Extent(int animation, Profile3D profile)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        Vector3[] at = null;
        void Add(Matrix4x4[] pose)
        {
            for (var i = 0; i < Nodes.Length; i++)
            {
                var mesh = Nodes[i].Mesh;
                if (mesh < 0 || mesh >= Meshes.Length)
                    continue;
                foreach (var p in Meshes[mesh])
                {
                    if (at == null || at.Length < p.Positions.Length)
                        at = new Vector3[p.Positions.Length];
                    PosedPositions(i, p, pose, at);
                    for (var v = 0; v < p.Positions.Length; v++)
                    {
                        lo = Vector3.Min(lo, at[v]);
                        hi = Vector3.Max(hi, at[v]);
                        profile?.Add(at[v]);
                    }
                }
            }
        }
        if (animation < 0)
            Add(Pose(-1, 0));
        else
            for (var s = 0; s <= BoundsSamples; s++)
                Add(Pose(animation, Animations[animation].Duration * s / BoundsSamples * 0.999f));
        return lo.X > hi.X ? (new Vector3(-1), new Vector3(1)) : (lo, hi);
    }

    Profile3D _restProfile;
    Profile3D[] _profiles;

    /// <summary>The outline of the model turned around its vertical axis, at rest (-1) or through one animation.</summary>
    internal Profile3D ProfileOf(int animation)
    {
        return animation < 0 ? _restProfile : _profiles[animation];
    }

    Profile3D NewProfile()
    {
        var height = MathF.Max(BoundsMax.Y - BoundsMin.Y, 1e-3f);
        return new Profile3D(new Vector2((BoundsMin.X + BoundsMax.X) / 2, (BoundsMin.Z + BoundsMax.Z) / 2),
            BoundsMin.Y - height, BoundsMax.Y + height);
    }

    static readonly float Fov = Math3D.Radians(35);
    /// <summary>A little air around a fitted model: it never touches the edges of its view.</summary>
    const float Air = 1.1f;

    /// <summary>
    /// View and projection for a view nobody turns: the box from <paramref name="min"/> to <paramref name="max"/>
    /// (<paramref name="margin"/> scene units around it) fitted exactly as it is seen from this yaw and pitch.
    /// </summary>
    public Matrix4x4 CameraAsSeen(Vector3 min, Vector3 max, float yaw, float pitch, float zoom, float aspect, float margin)
    {
        var center = (min + max) * 0.5f;
        var half = (max - min) * 0.5f + new Vector3(MathF.Max(0, margin));
        var tanV = MathF.Tan(Fov * 0.5f);
        var tanH = tanV * aspect;
        var rotation = Turn(yaw, pitch);
        Vector3 right = Vector3.Transform(Vector3.UnitX, rotation), upward = Vector3.Transform(Vector3.UnitY, rotation),
            back = Vector3.Transform(Vector3.UnitZ, rotation);
        var fit = 1e-3f;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z);
            var near = Vector3.Dot(corner, back);
            fit = MathF.Max(fit, MathF.Max(near + MathF.Abs(Vector3.Dot(corner, right)) / tanH,
                near + MathF.Abs(Vector3.Dot(corner, upward)) / tanV));
        }
        return CameraAt(center, half.Length(), fit * Air * zoom, yaw, pitch, aspect);
    }

    /// <summary>
    /// How far the camera stands (before zoom) so a model's outline turned around the vertical (<see cref="Profile3D"/>
    /// points: reach from the axis, height) stays in view at any yaw and at every pitch from <paramref name="pitchFrom"/>
    /// to <paramref name="pitchTo"/>: across, each height band's widest turn; up and down, the band as seen tilted.
    /// </summary>
    public static float OutlineFit(List<Vector2> outline, float centerY, float pitchFrom, float pitchTo, float aspect, float margin)
    {
        var tanV = MathF.Tan(Fov * 0.5f);
        var tanH = tanV * aspect;
        var fit = 1e-3f;
        var steps = Math.Max(1, (int)MathF.Ceiling((pitchTo - pitchFrom) / 10));
        for (var k = 0; k <= steps; k++)
        {
            var tilt = Math3D.Radians(pitchFrom + (pitchTo - pitchFrom) * k / steps);
            float cos = MathF.Cos(tilt), sin = MathF.Sin(tilt);
            var acrossFactor = MathF.Sqrt(cos * cos + 1 / (tanH * tanH));
            foreach (var point in outline)
            {
                // a margin around the box widens the reach by up to the margin's diagonal
                var reach = point.X + margin * 1.415f;
                var y = point.Y - centerY;
                y += MathF.Sign(y) * margin;
                // up and down: the point swung to the front and to the back of the axis
                for (var side = -1; side <= 1; side += 2)
                {
                    var c = side * reach;
                    var near = c * cos + y * sin;
                    var up = y * cos - c * sin;
                    fit = MathF.Max(fit, near + MathF.Abs(up) / tanV);
                }
                // across: swung to the side, at its nearest
                fit = MathF.Max(fit, reach * acrossFactor + y * sin);
            }
        }
        return fit * Air;
    }

    // glam: from_rotation_y(yaw) * from_rotation_x(-pitch), applied to (0, 0, distance).
    static Quaternion Turn(float yaw, float pitch) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitY, Math3D.Radians(yaw))
        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, Math3D.Radians(-pitch));

    /// <summary>View and projection looking at <paramref name="center"/> from <paramref name="distance"/>, turned by yaw / pitch.</summary>
    public static Matrix4x4 CameraAt(Vector3 center, float radius, float distance, float yaw, float pitch, float aspect)
    {
        radius = MathF.Max(radius, 1e-3f);
        var eye = center + Vector3.Transform(new Vector3(0, 0, distance), Turn(yaw, pitch));
        var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
        var proj = Math3D.PerspectiveGl(Fov, aspect, MathF.Max(distance - radius * 2, distance * 0.01f), distance + radius * 2);
        return view * proj;
    }

    /// <summary>
    /// The ray through a point of the view (fx, fy from 0 to 1, from the top left): its start on the near plane and
    /// its direction.
    /// </summary>
    public static (Vector3 From, Vector3 Dir) Ray(in Matrix4x4 viewProj, float fx, float fy)
    {
        Matrix4x4.Invert(viewProj, out var inverse);
        float nx = fx * 2 - 1, ny = 1 - fy * 2;
        var near = Math3D.Project(inverse, new Vector3(nx, ny, -1));
        var far = Math3D.Project(inverse, new Vector3(nx, ny, 1));
        return (near, Vector3.Normalize(far - near));
    }

    /// <summary>Where a ray meets a triangle, both sides (Moller-Trumbore): the distance along the ray.</summary>
    public static bool RayTriangle(in Vector3 from, in Vector3 dir, in Vector3 a, in Vector3 b, in Vector3 c, out float t)
    {
        // Plain floats: a Debug web build interprets every vector operator as a call.
        t = 0;
        float e1x = b.X - a.X, e1y = b.Y - a.Y, e1z = b.Z - a.Z;
        float e2x = c.X - a.X, e2y = c.Y - a.Y, e2z = c.Z - a.Z;
        float px = dir.Y * e2z - dir.Z * e2y, py = dir.Z * e2x - dir.X * e2z, pz = dir.X * e2y - dir.Y * e2x;
        var det = e1x * px + e1y * py + e1z * pz;
        if (det > -1e-9f && det < 1e-9f)
            return false;
        var inv = 1 / det;
        float sx = from.X - a.X, sy = from.Y - a.Y, sz = from.Z - a.Z;
        var u = (sx * px + sy * py + sz * pz) * inv;
        if (u < 0 || u > 1)
            return false;
        float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
        var v = (dir.X * qx + dir.Y * qy + dir.Z * qz) * inv;
        if (v < 0 || u + v > 1)
            return false;
        t = (e2x * qx + e2y * qy + e2z * qz) * inv;
        return t > 0;
    }

    /// <summary>The value of a channel at <paramref name="t"/>, <paramref name="width"/> floats into <paramref name="result"/>.</summary>
    public static void Sample(Channel3D c, float t, int width, Span<float> result)
    {
        var keys = c.Times.Length;
        if (keys == 0 || c.Values.Length < (long)keys * width * (c.Cubic ? 3 : 1))
        {
            result[..width].Clear();
            return;
        }
        // The first key after t (partition point of k <= t).
        int lo = 0, hi = keys;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (c.Times[mid] <= t)
                lo = mid + 1;
            else
                hi = mid;
        }
        var next = lo;
        var values = c.Values.AsSpan();
        int stride = c.Cubic ? 3 * width : width;
        int first = c.Cubic ? width : 0;
        if (next == 0)
        {
            values.Slice(first, width).CopyTo(result);
            return;
        }
        if (next >= keys)
        {
            values.Slice((keys - 1) * stride + first, width).CopyTo(result);
            return;
        }
        int k0 = next - 1, k1 = next;
        if (c.Step)
        {
            values.Slice(k0 * width, width).CopyTo(result);
            return;
        }
        var span = MathF.Max(c.Times[k1] - c.Times[k0], 1e-6f);
        var f = Math.Clamp((t - c.Times[k0]) / span, 0, 1);
        var a = values.Slice(k0 * stride + first, width);
        var b = values.Slice(k1 * stride + first, width);
        if (c.Cubic)
        {
            var outgoing = values.Slice(k0 * stride + 2 * width, width);
            var incoming = values.Slice(k1 * stride, width);
            float f2 = f * f, f3 = f2 * f;
            for (int i = 0; i < width; i++)
                result[i] = (2*f3 - 3*f2 + 1)*a[i] + (f3 - 2*f2 + f)*span*outgoing[i]
                    + (3*f2 - 2*f3)*b[i] + (f3 - f2)*span*incoming[i];
            return;
        }
        if (c.Path == ChannelPath.Rotation)
        {
            var q = Quaternion.Slerp(new Quaternion(a[0], a[1], a[2], a[3]), new Quaternion(b[0], b[1], b[2], b[3]), f);
            result[0] = q.X;
            result[1] = q.Y;
            result[2] = q.Z;
            result[3] = q.W;
            return;
        }
        for (var i = 0; i < width; i++)
            result[i] = a[i] + (b[i] - a[i]) * f;
    }
}

/// <summary>
/// A model's outline turned around its vertical axis: for each height band, the farthest it reaches from the axis.
/// What a camera that may turn the model any way around the vertical must keep in view (tighter than the box: the
/// top of a head and the tip of a punch are not one corner).
/// </summary>
internal sealed class Profile3D
{
    const int Bands = 48;
    public readonly Vector2 Axis;
    readonly float _y0, _step;
    readonly float[] _reach = new float[Bands], _low = new float[Bands], _high = new float[Bands];

    public Profile3D(Vector2 axis, float y0, float y1)
    {
        Axis = axis;
        _y0 = y0;
        _step = MathF.Max(y1 - y0, 1e-3f) / Bands;
        Array.Fill(_reach, -1);
    }

    public void Add(Vector3 p)
    {
        var band = Math.Clamp((int)((p.Y - _y0) / _step), 0, Bands - 1);
        var reach = new Vector2(p.X - Axis.X, p.Z - Axis.Y).Length();
        if (_reach[band] < 0)
        {
            _reach[band] = reach;
            _low[band] = _high[band] = p.Y;
            return;
        }
        _reach[band] = MathF.Max(_reach[band], reach);
        _low[band] = MathF.Min(_low[band], p.Y);
        _high[band] = MathF.Max(_high[band], p.Y);
    }

    /// <summary>Its points (reach, height): each band's reach at the band's lowest and highest point.</summary>
    public void Points(List<Vector2> into)
    {
        for (var b = 0; b < Bands; b++)
        {
            if (_reach[b] < 0)
                continue;
            into.Add(new Vector2(_reach[b], _low[b]));
            into.Add(new Vector2(_reach[b], _high[b]));
        }
    }
}
