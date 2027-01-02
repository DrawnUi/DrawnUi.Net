using System.Runtime.CompilerServices;
using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>
/// Levels of detail: simpler versions of a model's primitives for when it is small on screen, made off the frame
/// once the model is drawn (<see cref="Simplify3D"/>). Same as DrawnUI for Rust's lod.rs.
/// </summary>
internal static class Lod3D
{
    /// <summary>One simpler version of a primitive: its triangles with the vertices they use, and how far, at most, its surface moved, in mesh units.</summary>
    public sealed class Level
    {
        public Primitive3D Surface;
        public float Error;
    }

    /// <summary>
    /// These triangles of a rigid primitive with only the vertices they use, in the order they use them. GPUs shade
    /// vertices in blocks of neighbours: a few picked out of the full model's shade most of the others for nothing
    /// (Mali-G57: 2000 barrels in 19 ms instead of 31).
    /// </summary>
    static Primitive3D Pick(Primitive3D p, uint[] triangles)
    {
        var at = new Dictionary<uint, uint>();
        var used = new List<uint>();
        var indices = Array.ConvertAll(triangles, v =>
        {
            if (!at.TryGetValue(v, out var i))
            {
                at[v] = i = (uint)used.Count;
                used.Add(v);
            }
            return i;
        });

        T[] Of<T>(T[] data) => data?.Length == p.Positions.Length ? used.ConvertAll(v => data[v]).ToArray() : data;
        return new Primitive3D
        {
            Positions = Of(p.Positions),
            Normals = Of(p.Normals),
            Uvs = Of(p.Uvs),
            OutlineNormals = Of(p.OutlineDirections()),
            Tangents = Of(p.Tangents),
            Colors = Of(p.Colors),
            NormalMetalUvs = Of(p.NormalMetalUvs),
            EmissionOcclusionUvs = Of(p.EmissionOcclusionUvs),
            Indices = indices,
            Material = p.Material,
        };
    }

    /// <summary>Levels per primitive, each about half the triangles of the one before.</summary>
    const int Levels = 3;
    /// <summary>Primitives with fewer triangles get no levels (they cost little as they are).</summary>
    const int MinTriangles = 256;
    /// <summary>How much the shading inputs count against moving the surface: normals, texture coordinates.</summary>
    static readonly float[] Weights = { 0.5f, 0.5f, 0.5f, 1, 1 };

    static readonly ConditionalWeakTable<Scene3D, Lazy<Task>> Started = new();

    /// <summary>
    /// Starts making the levels of the scene's primitives on a worker, once per scene. Skinned primitives get none:
    /// their joints move vertices the simplifier does not see.
    /// </summary>
    public static void Start(Scene3D scene) => _ = PrepareAsync(scene);

    public static Task PrepareAsync(Scene3D scene) =>
        Started.GetValue(scene, static s => new Lazy<Task>(() => BuildLevels(s))).Value;

    static Task BuildLevels(Scene3D scene)
    {
        var jobs = new List<Primitive3D>();
        foreach (var mesh in scene.Meshes)
            foreach (var p in mesh)
                if (p.TargetCount == 0 && p.Joints.Length == 0 && p.Indices.Length / 3 >= MinTriangles && p.Normals?.Length == p.Positions.Length)
                    jobs.Add(p);
        if (jobs.Count == 0)
            return Task.CompletedTask;
        return Task.Run(async () =>
            {
                foreach (var p in jobs)
                    try
                    {
                        p.Levels = Make(p);
                        // One primitive at a time: where there is one thread (the browser), frames run between them.
                        await Task.Yield();
                    }
                    catch (Exception e)
                    {
                        if (Add3dSettings.LogEnabled)
                            DrawnUi.Draw.Super.Log($"add3d: levels of detail failed: {e.Message}");
                    }
            });
    }

    static Level[] Make(Primitive3D p)
    {
        var n = p.Positions.Length;
        var positions = new float[n * 3];
        var attributes = new float[n * 5];
        for (var i = 0; i < n; i++)
        {
            var (v, nm) = (p.Positions[i], p.Normals[i]);
            var uv = p.Uvs != null && i < p.Uvs.Length ? p.Uvs[i] : default;
            (positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]) = (v.X, v.Y, v.Z);
            (attributes[i * 5], attributes[i * 5 + 1], attributes[i * 5 + 2], attributes[i * 5 + 3], attributes[i * 5 + 4]) = (nm.X, nm.Y, nm.Z, uv.X, uv.Y);
        }
        var scale = Simplify3D.Scale(positions);
        var made = new List<Level>(Levels);
        var from = p.Indices;
        while (made.Count < Levels)
        {
            // Target half the previous triangle count, but measure against the original mesh.
            // Restarting from an intermediate mesh loses its quadrics and sums worst-case
            // errors from unrelated edges, often keeping an unnecessarily dense level.
            var target = from.Length / 2 / 3 * 3;
            if (target / 3 < MinTriangles / 2)
                break;
            var indices = Simplify3D.Simplify(p.Indices, positions, attributes, Weights, target, 1, out var error);
            // The simplifier stopped early (borders, seams): under a quarter fewer triangles.
            if (indices.Length * 4 > from.Length * 3)
                break;
            // Choose walks levels in order. Numerical noise must not lower a later threshold.
            var previous = made.Count == 0 ? 0 : made[^1].Error;
            made.Add(new Level { Surface = Pick(p, indices), Error = MathF.Max(previous, error * scale) });
            from = indices;
        }
        return made.ToArray();
    }

    /// <summary>
    /// Which of <paramref name="levels"/> a surface draws (0 = the original, k = levels[k - 1]): the simplest whose error
    /// stays under a pixel on screen. <paramref name="pixels"/> turns mesh units into pixels where the surface is;
    /// <paramref name="held"/> is the level it drew last, kept until the next one is clearly fine or this one no longer is.
    /// </summary>
    public static int Choose(Level[] levels, float pixels, int held)
    {
        float Px(int l) => l == 0 ? 0 : levels[l - 1].Error * pixels;
        var l = Math.Min(held, levels.Length);
        while (l > 0 && Px(l) >= 1)
            l--;
        while (l < levels.Length && Px(l + 1) < 0.8f)
            l++;
        return l;
    }

    /// <summary>
    /// Which level a shadow map draws: the simplest whose error stays within twice <paramref name="bias"/>, the way a
    /// lit point moves off its surface before the shadow test (<see cref="Caster.Bias"/>). A mesh further off stands out
    /// of the surface drawn on screen and shadows it. Twice: an error also counts normals and texture coordinates, the
    /// surface itself moves less (five models at four sizes match a map in full detail; at three times, dark patches show).
    /// <paramref name="scale"/> turns mesh units into the bias's.
    /// It does not depend on the camera, so a map kept while only the camera moves stays right.
    /// </summary>
    public static int ChooseShadow(Level[] levels, float scale, float bias)
    {
        var l = 0;
        while (l < levels.Length && levels[l].Error * scale <= bias * 2)
            l++;
        return l;
    }

    // ponytail: levels held by (scene, object key, node, primitive), never pruned: a few bytes per surface ever drawn.
    [ThreadStatic] static Dictionary<(Scene3D, int, int, int), int> _held;

    // The interpreter boxes each member of a ValueTuple when hashing and comparing it.
    sealed class SurfaceComparer : IEqualityComparer<(Scene3D Scene, int Key, int Node, int Primitive)>
    {
        public bool Equals((Scene3D Scene, int Key, int Node, int Primitive) x, (Scene3D Scene, int Key, int Node, int Primitive) y) =>
            ReferenceEquals(x.Scene, y.Scene) && x.Key == y.Key && x.Node == y.Node && x.Primitive == y.Primitive;

        public int GetHashCode((Scene3D Scene, int Key, int Node, int Primitive) x) =>
            Math3D.Mix(Math3D.Mix(Math3D.Mix(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Scene), x.Key), x.Node), x.Primitive);
    }

    /// <summary>DRAWNUI_3D_DEBUG=nolod draws every surface in full (as DrawnUI for Rust's flag).</summary>
    static readonly bool Off = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("nolod") == true;

    /// <summary>
    /// The level a surface draws in a pass (0 = in full), measured with the frame's camera (<paramref name="vp"/>, its
    /// size in pixels). <paramref name="bias"/> &gt; 0: a shadow map's pass, see <see cref="ChooseShadow"/>.
    /// </summary>
    public static int Of(in RenderItem item, int node, Primitive3D p, int prim, in Matrix4x4 vp, int w, int h, float bias)
    {
        var levels = p.Levels;
        if (Off || levels == null || levels.Length == 0 || item.Scene.Nodes[node].Skin >= 0)
            return 0;
        ref readonly var pose = ref item.Pose[node];
        var scale = Math3D.MaxScale(pose);
        if (bias > 0)
            return ChooseShadow(levels, scale, bias);
        // Orthographic cameras have constant clip W, independent of the object's position.
        var clipW = vp.M44;
        if (vp.M14 != 0 || vp.M24 != 0 || vp.M34 != 0)
        {
            var c = Math3D.Transform(p.Sphere.Center, pose);
            clipW += c.X * vp.M14 + c.Y * vp.M24 + c.Z * vp.M34;
        }
        var perUnit = 0.5f * MathF.Max(w * Math3D.Length3(vp.M11, vp.M21, vp.M31), h * Math3D.Length3(vp.M12, vp.M22, vp.M32)) / MathF.Max(MathF.Abs(clipW), 1e-6f);
        _held ??= new(new SurfaceComparer());
        var key = (item.Scene, item.Key, node, prim);
        var level = Choose(levels, perUnit * scale, _held.TryGetValue(key, out var h0) ? h0 : 0);
        _held[key] = level;
        return level;
    }
}
