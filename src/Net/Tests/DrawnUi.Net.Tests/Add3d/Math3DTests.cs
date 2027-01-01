using System.Numerics;
using DrawnUi.Add3d;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>The add-on's float matrix product gives what <see cref="Matrix4x4"/>'s operator gives.</summary>
public class Math3DTests
{
    /// <summary>Equal but for float rounding (the vector code adds in another order).</summary>
    static void Close(float expected, float actual) =>
        Assert.True(MathF.Abs(expected - actual) <= 1e-5f * MathF.Max(1, MathF.Abs(expected)), $"{expected} vs {actual}");

    [Fact]
    public void Multiply_matches_the_matrix_operator()
    {
        var random = new Random(3);
        Matrix4x4 Any()
        {
            var m = new Matrix4x4();
            for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                m[r, c] = (float)(random.NextDouble() * 4 - 2);
            return m;
        }

        for (var i = 0; i < 100; i++)
        {
            var a = Any();
            var b = Any();
            Math3D.Multiply(in a, in b, out var r);
            var expected = a * b;
            for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++)
                Close(expected[row, col], r[row, col]);
        }
    }

    [Fact]
    public void Written_out_transforms_match_the_framework()
    {
        var random = new Random(5);
        float Next() => (float)(random.NextDouble() * 4 - 2);
        void Same(Vector4 expected, Vector4 actual)
        {
            for (var i = 0; i < 4; i++)
                Assert.True(MathF.Abs(expected[i] - actual[i]) <= 1e-5f * 32, $"{expected} vs {actual}");
        }

        for (var i = 0; i < 100; i++)
        {
            var m = new Matrix4x4(Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next(), Next());
            var v = new Vector4(Next(), Next(), Next(), Next());
            var (a, b) = (new Vector3(v.X, v.Y, v.Z), new Vector3(Next(), Next(), Next()));
            var (p, q) = (Quaternion.Normalize(new Quaternion(a, 0.3f)), Quaternion.Normalize(new Quaternion(b, 1)));
            Same(Vector4.Transform(v, m), Math3D.Transform(v, m));
            Same(new Vector4(Vector3.Transform(a, m), 0), new Vector4(Math3D.Transform(a, m), 0));
            Same(new Vector4(Vector3.TransformNormal(a, m), 0), new Vector4(Math3D.TransformNormal(a, m), 0));
            Same(new Vector4(Vector3.Lerp(a, b, 0.3f), 0), new Vector4(Math3D.Lerp(a, b, 0.3f), 0));
            var turn = new Matrix3x2(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);
            Same(new Vector4(Vector2.Transform(new(v.X, v.Y), turn), 0, 0), new Vector4(Math3D.Transform(new Vector2(v.X, v.Y), turn), 0, 0));
            var (expected, actual) = (p * q, Math3D.Multiply(p, q));
            Same(new Vector4(expected.X, expected.Y, expected.Z, expected.W), new Vector4(actual.X, actual.Y, actual.Z, actual.W));
        }
    }

    [Fact]
    public void A_posed_scene_is_the_same_as_with_the_matrix_operator()
    {
        var scene = Scene3D.Shared(Add3dAssets.Dragon, out _);
        var local = new NodeTransform[scene.Nodes.Length];
        scene.Rest(local);
        var place = Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(3, -2, 1);
        var world = new Matrix4x4[scene.Nodes.Length];
        scene.World(local, world, place);
        foreach (var i in scene.Order)
        {
            var own = local[i].ToMatrix();
            var parent = scene.Nodes[i].Parent;
            var expected = own * (parent >= 0 ? world[parent] : place);
            for (var row = 0; row < 4; row++)
            for (var col = 0; col < 4; col++)
                Close(expected[row, col], world[i][row, col]);
        }
    }

    [Fact]
    public void The_hdr_cap_never_takes_more_samples_than_asked()
    {
        const uint mali = 1 | 4, upTo4 = 1 | 2 | 4, upTo2 = 1 | 2;
        Assert.Equal(1, Math3D.SampleChoice(mali, 2, true)); // the HDR cap of 2 on a GPU with 1 and 4 only
        Assert.Equal(4, Math3D.SampleChoice(mali, 2, false)); // an app's own 2x stays as before
        Assert.Equal(2, Math3D.SampleChoice(upTo4, 2, true));
        Assert.Equal(4, Math3D.SampleChoice(mali, 4, false));
        Assert.Equal(2, Math3D.SampleChoice(upTo2, 4, false));
        Assert.Equal(1, Math3D.SampleChoice(upTo4, 0, false));
    }

    /// <summary>
    /// Culling may only drop what its pass draws nowhere: for the scene pass (the camera, pose * vp) and a shadow map's
    /// pass (the light, pose * field * vp, as the vertex shader places it), a surface with any vertex inside the pass's
    /// clip volume is kept. Random cameras, lights, fields and poses (port of Rust's culling test).
    /// </summary>
    [Fact]
    public void Culling_keeps_every_surface_its_pass_draws()
    {
        var scene = new Model3D().Part("barrel", Mesh3D.Cylinder(0.3f, 1), DrawnUi.Draw.Colors.White).ToScene();
        var node = Array.FindIndex(scene.Nodes, n => n.Mesh >= 0);
        var primitive = scene.Meshes[scene.Nodes[node].Mesh][0];
        var random = new Random(7);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        Quaternion Turn() => Quaternion.CreateFromYawPitchRoll(R(-3, 3), R(-3, 3), R(-3, 3));
        Vector3 Place(float s) => new(R(-s, s), R(-s, s), R(-s, s));
        int drawnCount = 0, culled = 0;
        for (var n = 0; n < 4000; n++)
        {
            var field = Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Place(6));
            var pose = Matrix4x4.CreateScale(R(0.5f, 2)) * Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Place(6));
            var shadow = R(0, 1) < 0.5f;
            var view = Matrix4x4.CreateLookAt(Place(12) + new Vector3(0, 0, 15), Vector3.Zero, Vector3.UnitY);
            var vp = view * (shadow ? Math3D.OrthographicGl(-4, 4, -4, 4, 1, 40) : Math3D.PerspectiveGl(0.8f, 1.5f, 0.5f, 60));
            var poses = Enumerable.Repeat(pose, scene.Nodes.Length).ToArray();
            var item = new RenderItem { Scene = scene, Pose = poses, Hidden = new bool[poses.Length], Field = field };
            var toClip = (shadow ? pose * field : pose) * vp;
            var drawn = primitive.Positions.Any(p =>
            {
                var c = Vector4.Transform(new Vector4(p, 1), toClip);
                return c.W > 0 && MathF.Abs(c.X) <= c.W && MathF.Abs(c.Y) <= c.W && MathF.Abs(c.Z) <= c.W;
            });
            var keep = new Frustum3D(vp).MayShow(item, node, primitive, shadow);
            Assert.True(!drawn || keep, $"culled a surface its {(shadow ? "shadow" : "scene")} pass draws");
            if (drawn)
                drawnCount++;
            else if (!keep)
                culled++;
        }
        // Both cases happen: surfaces drawn, and surfaces culled (the test sees both sides).
        Assert.True(drawnCount > 200 && culled > 200, $"drawn {drawnCount}, culled {culled}");
    }

    /// <summary>
    /// The same for a skinned mesh placed by two joints that move apart: every vertex a weighted mean of its joints' moves
    /// of it (as the vertex shader skins), the surface kept wherever one lands inside the pass, and characters off screen
    /// culled (port of Rust's skinned culling test).
    /// </summary>
    [Fact]
    public void Culling_keeps_every_skinned_surface_its_pass_draws()
    {
        var scene = new Model3D().Part("body", Mesh3D.Cylinder(0.3f, 1), DrawnUi.Draw.Colors.White).ToScene();
        var node = Array.FindIndex(scene.Nodes, n => n.Mesh >= 0);
        var primitive = scene.Meshes[scene.Nodes[node].Mesh][0];
        int[] joints = { scene.Nodes.Length, scene.Nodes.Length + 1 };
        scene.Nodes = scene.Nodes.Concat(new[] { new Node3D { Name = "hips" }, new Node3D { Name = "hand" } }).ToArray();
        scene.Skins = new[] { new Skin3D { Joints = joints, InverseBind = new[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -0.8f, 0) } } };
        scene.Nodes[node].Skin = 0;
        primitive.Joints = primitive.Positions.Select(_ => new Vector4(0, 1, 0, 0)).ToArray();
        primitive.Weights = primitive.Positions.Select(v => { var w = Math.Clamp(v.Y + 0.5f, 0, 1); return new Vector4(1 - w, w, 0, 0); }).ToArray();
        var random = new Random(11);
        float R(float a, float b) => a + (b - a) * random.NextSingle();
        Quaternion Turn() => Quaternion.CreateFromYawPitchRoll(R(-3, 3), R(-3, 3), R(-3, 3));
        Vector3 Place(float s) => new(R(-s, s), R(-s, s), R(-s, s));
        int drawnCount = 0, culled = 0;
        for (var n = 0; n < 4000; n++)
        {
            Frustum3D.NewFrame();
            var field = Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Place(6));
            var poses = Enumerable.Repeat(Matrix4x4.Identity, scene.Nodes.Length).ToArray();
            // The node's own place is ignored for a skinned mesh: only its joints count.
            poses[node] = Matrix4x4.CreateTranslation(Place(30));
            var hips = Matrix4x4.CreateScale(R(0.5f, 2)) * Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Place(6));
            poses[joints[0]] = hips;
            poses[joints[1]] = Matrix4x4.CreateFromQuaternion(Turn()) * Matrix4x4.CreateTranslation(Place(3)) * hips;
            var shadow = R(0, 1) < 0.5f;
            var view = Matrix4x4.CreateLookAt(Place(12) + new Vector3(0, 0, 15), Vector3.Zero, Vector3.UnitY);
            var vp = view * (shadow ? Math3D.OrthographicGl(-4, 4, -4, 4, 1, 40) : Math3D.PerspectiveGl(0.8f, 1.5f, 0.5f, 60));
            var item = new RenderItem { Scene = scene, Pose = poses, Hidden = new bool[poses.Length], Field = field };
            var moves = new[] { scene.Skins[0].InverseBind[0] * poses[joints[0]], scene.Skins[0].InverseBind[1] * poses[joints[1]] };
            var drawn = primitive.Positions.Zip(primitive.Weights).Any(pw =>
            {
                var world = Vector4.Transform(new Vector4(pw.First, 1), moves[0]) * pw.Second.X + Vector4.Transform(new Vector4(pw.First, 1), moves[1]) * pw.Second.Y;
                var c = Vector4.Transform(world, (shadow ? field : Matrix4x4.Identity) * vp);
                return c.W > 0 && MathF.Abs(c.X) <= c.W && MathF.Abs(c.Y) <= c.W && MathF.Abs(c.Z) <= c.W;
            });
            var keep = new Frustum3D(vp).MayShow(item, node, primitive, shadow);
            Assert.True(!drawn || keep, $"culled a skinned surface its {(shadow ? "shadow" : "scene")} pass draws");
            if (drawn)
                drawnCount++;
            else if (!keep)
                culled++;
        }
        Assert.True(drawnCount > 200 && culled > 200, $"drawn {drawnCount}, culled {culled}");
    }

    /// <summary>A slot's children, iMaterialImage and the environment never share a GL texture unit (children from 1, environment rough bands on 8).</summary>
    [Fact]
    public void Slot_children_stay_under_the_environment_units()
    {
        const uint childUnits = 7, envRoughUnit = 8;
        for (var images = 0; images < 10; images++)
            foreach (var material in new[] { false, true })
            {
                var units = Math3D.ChildImages(images, material, childUnits);
                Assert.True(units <= images);
                // Images on 1..units, the empty unit after them, then iMaterialImage.
                Assert.True(1 + units + (material ? 1u : 0u) < envRoughUnit, $"{images} images, material {material}");
            }
        Assert.Equal(6u, Math3D.ChildImages(6, false, childUnits));
        Assert.Equal(5u, Math3D.ChildImages(6, true, childUnits));
        Assert.Equal(5u, Math3D.ChildImages(5, true, childUnits));
    }
}
