using System.Runtime.CompilerServices;
using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>
/// Levels of detail: simpler index lists of a model's primitives for when it is small on screen, made off the frame
/// once the model is drawn (<see cref="Simplify3D"/>). A level keeps the primitive's vertices and drops triangles, so
/// it draws from the same vertex buffers with its own indices. Same as DrawnUI for Rust's lod.rs.
/// </summary>
internal static class Lod3D
{
    /// <summary>One simpler version of a primitive: its triangles and how far, at most, its surface moved, in mesh units.</summary>
    public sealed class Level
    {
        public uint[] Indices;
        public float Error;
    }

    /// <summary>Levels per primitive, each about half the triangles of the one before.</summary>
    const int Levels = 3;
    /// <summary>Primitives with fewer triangles get no levels (they cost little as they are).</summary>
    const int MinTriangles = 256;
    /// <summary>How much the shading inputs count against moving the surface: normals, texture coordinates.</summary>
    static readonly float[] Weights = { 0.5f, 0.5f, 0.5f, 1, 1 };

    static readonly ConditionalWeakTable<Scene3D, object> Started = new();

    /// <summary>
    /// Starts making the levels of the scene's primitives on a worker, once per scene. Skinned primitives get none:
    /// their joints move vertices the simplifier does not see.
    /// </summary>
    public static void Start(Scene3D scene)
    {
        if (Started.TryGetValue(scene, out _))
            return;
        Started.Add(scene, null);
        var jobs = new List<Primitive3D>();
        foreach (var mesh in scene.Meshes)
            foreach (var p in mesh)
                if (p.Joints.Length == 0 && p.Indices.Length / 3 >= MinTriangles && p.Normals?.Length == p.Positions.Length)
                    jobs.Add(p);
        if (jobs.Count > 0)
            Task.Run(async () =>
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
            // About half the triangles of the level before, simplified from it (its error adds to that one's).
            var target = from.Length / 2 / 3 * 3;
            if (target / 3 < MinTriangles / 2)
                break;
            var indices = Simplify3D.Simplify(from, positions, attributes, Weights, target, 1, out var error);
            // The simplifier stopped early (borders, seams): under a quarter fewer triangles.
            if (indices.Length * 4 > from.Length * 3)
                break;
            made.Add(new Level { Indices = indices, Error = (made.Count > 0 ? made[^1].Error : 0) + error * scale });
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

    // ponytail: levels held by (scene, object key, node, primitive), never pruned: a few bytes per surface ever drawn.
    [ThreadStatic] static Dictionary<(Scene3D, int, int, int), int> _held;

    /// <summary>DRAWNUI_3D_DEBUG=nolod draws every surface in full (as DrawnUI for Rust's flag).</summary>
    static readonly bool Off = Environment.GetEnvironmentVariable("DRAWNUI_3D_DEBUG")?.Contains("nolod") == true;

    /// <summary>
    /// The level a surface draws in a pass (0 = in full), measured with the frame's camera (<paramref name="vp"/>, its
    /// size in pixels) in every pass; a shadow map takes one level simpler.
    /// </summary>
    public static int Of(in RenderItem item, int node, Primitive3D p, int prim, in Matrix4x4 vp, int w, int h, bool shadow)
    {
        var levels = p.Levels;
        if (Off || levels == null || levels.Length == 0 || item.Scene.Nodes[node].Skin >= 0)
            return 0;
        var pose = item.Pose[node];
        var at = Vector4.Transform(new Vector4(Vector3.Transform(p.Sphere.Center, pose), 1), vp);
        var scale = MathF.Max(new Vector3(pose.M11, pose.M12, pose.M13).Length(), MathF.Max(new Vector3(pose.M21, pose.M22, pose.M23).Length(), new Vector3(pose.M31, pose.M32, pose.M33).Length()));
        // System.Numerics: clip = point * vp, so clip x is vp's first column.
        var perUnit = 0.5f * MathF.Max(w * new Vector3(vp.M11, vp.M21, vp.M31).Length(), h * new Vector3(vp.M12, vp.M22, vp.M32).Length()) / MathF.Max(MathF.Abs(at.W), 1e-6f);
        _held ??= new();
        var key = (item.Scene, item.Key, node, prim);
        var level = Choose(levels, perUnit * scale, _held.TryGetValue(key, out var h0) ? h0 : 0);
        if (!shadow)
            _held[key] = level;
        return shadow ? Math.Min(level + 1, levels.Length) : level;
    }
}
