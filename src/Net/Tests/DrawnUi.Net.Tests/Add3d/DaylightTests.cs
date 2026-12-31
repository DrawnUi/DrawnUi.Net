using System.Numerics;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests.Add3d;

/// <summary>The SkSL slot translator, the light uniforms and the shadow casters: the CPU side of the daylight block.</summary>
public class DaylightTests
{
    [Fact]
    public void Ordinary_GL_pass_omits_mirror_clipping_but_keeps_material_cutout()
    {
        var slots = Slots.Empty.WithCut(true);
        var (_, ordinary, _) = Programs3D.SlotTexts(slots, instancing: true, mirrorClip: false);
        var (_, mirror, _) = Programs3D.SlotTexts(slots, instancing: true, mirrorClip: true);

        const string clip = "if (u_mirror_fade.x > 0.0)";
        Assert.DoesNotContain(clip, ordinary);
        Assert.Contains(clip, mirror);
        Assert.Contains("#define DUI_CUT", ordinary);
        Assert.Contains("if (c.a < u_cut) discard;", ordinary);
        Assert.Equal(mirror, Programs3D.SlotTexts(slots, instancing: true).Fs);
    }

    [Fact]
    public void Slot_hoists_uniforms_and_renames_its_names()
    {
        var decls = new List<Decl>();
        var code = Shaders3D.SlotCode(Slot.Glow, """
            uniform float iTime;
            uniform shader iImage1;
            uniform float2 uA, uB[3];
            float wave(float x) { return sin(x + iTime); }
            half4 main(float2 p) { return iImage1.eval(p) * wave(p.x); }
            """, decls);

        Assert.Equal(new[] { "iTime", "iImage1", "uA", "uB" }, decls.Select(d => d.Name));
        Assert.Equal("[3]", decls.Single(d => d.Name == "uB").Array);
        Assert.Contains("#define main dui_glow\n", code);
        Assert.Contains("#define wave dui_glow_wave\n", code);
        Assert.Contains("#undef wave\n", code);
        Assert.Contains("dui_eval(iImage1, p)", code);
        // The uniforms are blanked out of the body, lines kept.
        Assert.DoesNotContain("uniform", code);
        Assert.Equal("uniform sampler2D iImage1;\n", Shaders3D.GlslDeclarations(decls.Where(d => d.Name == "iImage1")));
    }

    [Fact]
    public void Slots_compare_by_content_and_material_slots_override()
    {
        var a = Slots.Empty.Set(Slot.Glow, "g").Set(Slot.Color, "c");
        var b = Slots.Empty.Set(Slot.Color, "c").Set(Slot.Glow, "g");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        var material = Slots.Empty.Set(Slot.Color, "m");
        var over = a.With(material);
        Assert.Equal("g", over[Slot.Glow]);
        Assert.Equal("m", over[Slot.Color]);
        // asked per surface per frame: the same answer object again
        Assert.Same(over, a.With(material));
        Assert.NotEqual(a, a.WithLit(true));
    }

    [Fact]
    public void Light_uniforms_skip_the_sky_and_carry_it_apart()
    {
        var lights = new[]
        {
            Light.Directional(new Vector3(0, 0, -1), Colors.White, 2),
            Light.Sky(Colors.Blue, Colors.Gray),
            Light.Spot(new Vector3(0, 0, 5), new Vector3(0, 0, -1), Colors.Red, 1, 10, 10, 20),
        };
        var u = Lights.Uniforms(lights).ToDictionary(p => p.Name, p => p.Values);
        Assert.Equal(2, u["iLightCount"][0]);
        Assert.Equal(2, u["iLightKind"][1]);
        // white, intensity 2, linear
        Assert.Equal(2, u["iLightColor"][0], 3);
        Assert.Equal(1, u["iSkyTop"][2], 3);
    }

    [Fact]
    public void Shadows_cast_from_the_first_sun_and_spot_or_the_own_light()
    {
        var lo = new Vector3(-1);
        var hi = new Vector3(1);
        var own = Shadows3D.Of(Array.Empty<Light>(), Shadows3D.OwnLight, lo, hi, 0.5f, 0.35f, Matrix4x4.Identity, 400, 300);
        Assert.Single(own.Casters);
        Assert.Equal(-1, own.Casters[0].Light);
        Assert.Equal(1024, own.Map);

        var lights = new[]
        {
            Light.Sky(Colors.Blue, Colors.Gray),
            Light.Point(Vector3.Zero, Colors.White),
            Light.Directional(new Vector3(0, 0, -1), Colors.White),
            Light.Directional(new Vector3(1, 0, -1), Colors.White),
            Light.Spot(new Vector3(0, 0, 5), new Vector3(0, 0, -1), Colors.White, 1, 10, 10, 20),
        };
        var s = Shadows3D.Of(lights, Shadows3D.OwnLight, lo, hi, 1, 0, Matrix4x4.Identity, 100, 100);
        // light indices count lights without the sky: point 0, sun 1, second sun 2, spot 3
        Assert.Equal(new[] { 1, 3 }, s.Casters.Select(c => c.Light));
        Assert.Equal(512, s.Map);
        Assert.Equal(3, s.Soft, 3);
        // the scene's center lands inside the sun's depth map
        var c = Vector4.Transform(new Vector4(0, 0, 0, 1), s.Casters[0].ViewProj);
        Assert.InRange(c.X / c.W, -1, 1);
        Assert.InRange(c.Z / c.W, -1, 1);
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(5, 10)]
    // ranges that end before the model starts, down to next to nothing
    [InlineData(5, 3)]
    [InlineData(5, 1)]
    [InlineData(5, 0.001f)]
    [InlineData(200, 10)]
    // inside the model
    [InlineData(0.2f, 0)]
    [InlineData(0.2f, 1)]
    public void A_spots_map_has_its_near_end_well_before_its_far_end(float height, float range)
    {
        var spot = Light.Spot(new Vector3(0, 0, height), new Vector3(0, 0, -1), Colors.White, 1, range, 10, 20);
        var s = Shadows3D.Of(new[] { spot }, Shadows3D.OwnLight, new Vector3(-1), new Vector3(1), 0, 0, Matrix4x4.Identity, 400, 300);
        var m = s.Casters[0].ViewProj;
        float Depth(float along)
        {
            var p = Vector4.Transform(new Vector4(0, 0, height - along, 1), m);
            return p.Z / p.W;
        }

        var far = range > 0 ? range : height + MathF.Sqrt(3) * 8;
        Assert.Equal(1, Depth(far), 2);
        Assert.InRange(Depth(far * 0.101f), -1, 0.999f);
        Assert.True(Depth(far * 0.2f) < Depth(far * 0.4f) && Depth(far * 0.4f) < Depth(far));
    }

    [Fact]
    public void A_part_that_leaves_the_model_toward_the_spot_still_casts()
    {
        var spot = Light.Spot(new Vector3(0, 0, 9), new Vector3(0, 0, -1), Colors.White, 1, 0, 10, 20);
        var s = Shadows3D.Of(new[] { spot }, Shadows3D.OwnLight, new Vector3(-1), new Vector3(1), 0, 0, Matrix4x4.Identity, 400, 300);
        // two thirds of the way from the model to the light
        var p = Vector4.Transform(new Vector4(0, 0, 6.5f, 1), s.Casters[0].ViewProj);
        Assert.InRange(p.Z / p.W, -1, 1);
    }

    [Fact]
    public void Only_surfaces_that_can_come_out_transparent_cut()
    {
        var scene = new Scene3D { Images = new[] { new Image3D(2, 1, [9, 9, 9, 255, 9, 9, 9, 0]) } };
        Material3D M(float alpha, bool blend = false, float mask = -1, int texture = -1) =>
            new() { Color = new Vector4(1, 1, 1, alpha), Blend = blend, Mask = mask, Texture = texture };
        var plain = Slots.Empty;
        Assert.Equal(0f, Shaders3D.CutOf(M(1), default, scene, plain));
        Assert.Equal(0f, Shaders3D.CutOf(null, default, scene, plain));
        Assert.Equal(0.5f, Shaders3D.CutOf(M(1, mask: 0.5f), default, scene, plain));
        Assert.Equal(0.02f, Shaders3D.CutOf(M(0.5f, blend: true), default, scene, plain));
        Assert.Equal(0.02f, Shaders3D.CutOf(M(0.01f), default, scene, plain));
        // a texel at alpha 0 cuts
        Assert.Equal(0.02f, Shaders3D.CutOf(M(1, texture: 0), default, scene, plain));
        Assert.Equal(0.02f, Shaders3D.CutOf(M(1), new MaterialOverride { HasColor = true, Color = Vector4.Zero }, scene, plain));
        Assert.Equal(0.02f, Shaders3D.CutOf(M(1), default, scene, plain.Set(Slot.Alpha, "half4 main(float2 p) { return half4(1); }")));
        // the cutting program is its own key, asked again: the same object
        Assert.NotEqual(plain, plain.WithCut(true));
        Assert.Same(plain.WithCut(true), plain.WithCut(true));
        Assert.Same(plain, plain.WithCut(true).WithCut(false));
    }

    [Fact]
    public void The_sun_is_seen_where_its_rays_come_from()
    {
        var viewProj = Matrix4x4.CreateLookAt(new Vector3(0, 0, 10), Vector3.Zero, Vector3.UnitY)
            * Matrix4x4.CreatePerspectiveFieldOfView(50 * MathF.PI / 180, 1, 0.1f, 100);
        Light[] Sun(Vector3 direction) => [Light.Sky(Colors.White, Colors.Black), Light.Directional(direction, Colors.White)];
        var shafts = new LightShafts();
        // rays toward +z and a little down: the sun ahead of the camera, a little up
        var s = Shafts.Of(shafts, Sun(new Vector3(0, -0.2f, 1)), Matrix4x4.Identity, viewProj);
        Assert.True(s.Seen, "the sun ahead is seen");
        Assert.True(MathF.Abs(s.Sun.X - 0.5f) < 1e-3f && s.Sun.Y > 0.55f && s.Sun.Y < 0.9f, $"above the middle: {s.Sun}");
        Assert.True(MathF.Abs(s.Color.X - 0.6f) < 1e-3f && MathF.Abs(s.Color.Y - 0.6f) < 1e-3f && MathF.Abs(s.Color.Z - 0.6f) < 1e-3f, $"white at strength 0.6: {s.Color}");
        // the lights' space turned: the matrix to the world brings the direction back
        var t = Shafts.Of(shafts, Sun(new Vector3(0, 1, -0.2f)), Shaders3D.SwapYZ, viewProj);
        Assert.True(t.Seen && MathF.Abs(t.Sun.Y - s.Sun.Y) < 1e-4f, $"the same sun in z-up lights: {t.Sun}");
        Assert.False(Shafts.Of(shafts, Sun(new Vector3(0, -0.2f, -1)), Matrix4x4.Identity, viewProj).Seen, "behind the camera");
        Assert.False(Shafts.Of(shafts, [Light.Sky(Colors.White, Colors.Black)], Matrix4x4.Identity, viewProj).Seen, "no sun");
        Assert.Equal((480, 270), Shafts.Size(1920, 1080));
    }

    [Fact]
    public void New_effects_take_their_defaults()
    {
        Assert.Equal(new Bloom(1, 0.4f, 1), new Bloom());
        Assert.Equal(new MotionBlur(0.5f, 8), new MotionBlur());
        Assert.Equal(new AmbientOcclusion(0.05f, 1), new AmbientOcclusion());
        Assert.Equal(new LightShafts(0.6f, 0.8f, 0.06f), new LightShafts());
        Assert.Equal(0.9f, new LightShafts(0.9f).Strength);
        Assert.Equal(0.8f, new LightShafts(0.9f).Length);
        Assert.Equal(new MirrorFloor(0.35f, 0.5f), new MirrorFloor());
    }

    [Fact]
    public void The_floor_mirrors_the_model_under_it()
    {
        // A model from z 1 to 3 in ground space (z up), ground space turned to y up in the world (as DrawnUI for Rust's test).
        var toWorld = Matrix4x4.CreateRotationX(-MathF.PI / 2);
        var m = Mirror.Of(new MirrorFloor(), new Vector3(-1, -1, 1), new Vector3(1, 1, 3), toWorld);
        var top = Vector3.Transform(new Vector3(0.5f, 0, 3), toWorld);
        var seen = Vector3.Transform(top, m.Matrix);
        Assert.True((seen - Vector3.Transform(new Vector3(0.5f, 0, -1), toWorld)).Length() < 1e-5f, $"mirrored under the floor: {seen}");
        float Height(Vector3 p) => Vector4.Dot(m.Plane, new Vector4(p, 1));
        Assert.True(MathF.Abs(Height(top) - 2) < 1e-5f && Height(seen) < 0, $"heights {Height(top)} {Height(seen)}");
        // Gone at half the model's height (2): 1 / 1.
        Assert.True(MathF.Abs(m.Fade.X - 0.35f) < 1e-6f && MathF.Abs(m.Fade.Y - 1) < 1e-5f, $"{m.Fade}");
        // A camera above the floor sees the reflection, one below it does not.
        Matrix4x4 Camera(float y) => Matrix4x4.CreateLookAt(new Vector3(0, y, 8), new Vector3(0, 2, 0), Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(0.8f, 1, 0.1f, 100);
        Assert.True(m.ViewProj(Camera(4), out _));
        Assert.False(m.ViewProj(Camera(0.5f), out _));
        Assert.False(Mirror.Of(new MirrorFloor(0, 0.5f), Vector3.Zero, Vector3.One, Matrix4x4.Identity).ViewProj(Camera(4), out _));
    }

    [Fact]
    public void A_layers_mirror_floor_is_its_ground_under_every_object()
    {
        // SkiaScene3D's ground at a 15 degree tilt: (x, y) on the ground is the world (x, -y, y), height along the tilted up.
        var t = Math3D.Radians(15);
        var groundToWorld = new Matrix4x4(1, 0, 0, 0, 0, -1, 1, 0, 0, MathF.Cos(t), MathF.Sin(t), 0, 0, 0, 0, 1);
        Vector3 lo = new(10, 10, 0), hi = new(600, 400, 30);
        var m = Mirror.Of(new MirrorFloor(), lo, hi, groundToWorld);
        foreach (var (x, y) in new[] { (10f, 10f), (600f, 400f), (300f, 50f) })
        {
            var foot = Vector3.Transform(new Vector3(x, y, 0), groundToWorld);
            Assert.True(MathF.Abs(Vector4.Dot(m.Plane, new Vector4(foot, 1))) < 1e-3f, $"the foot at ({x}, {y}) is off the floor");
            // An object's top shows under the floor, in its own foot's place.
            var top = Vector3.Transform(new Vector3(x, y, 20), groundToWorld);
            var seen = Vector3.Transform(top, m.Matrix);
            Assert.True((seen - Vector3.Transform(new Vector3(x, y, -20), groundToWorld)).Length() < 1e-3f, $"mirrored: {seen}");
            Assert.True(Vector4.Dot(m.Plane, new Vector4(top, 1)) > 0 && Vector4.Dot(m.Plane, new Vector4(seen, 1)) < 0);
        }
    }

    [Fact]
    public void A_shadow_reach_puts_the_sun_map_around_what_the_camera_sees()
    {
        // As DrawnUI for Rust's test: a world 200 wide, a camera at its middle looking along x.
        Vector3 lo = new(-100, -100, 0), hi = new(100, 100, 10), own = new(0.3f, 0.2f, 1);
        var camera = Matrix4x4.CreateLookAt(new Vector3(0, 0, 2), new Vector3(10, 0, 2), Vector3.UnitZ) * Math3D.PerspectiveGl(Math3D.Radians(60), 1.5f, 0.1f, 1000);
        Shadows3D Of(float reach, int width = 800, int height = 600) => Shadows3D.Of(Array.Empty<Light>(), own, lo, hi, 0.5f, 0, Matrix4x4.Identity, width, height, reach, camera);
        static bool Inside(Matrix4x4 vp, Vector3 p)
        {
            var c = Vector4.Transform(new Vector4(p, 1), vp);
            return MathF.Abs(c.X / c.W) <= 1 && MathF.Abs(c.Y / c.W) <= 1 && MathF.Abs(c.Z / c.W) <= 1;
        }
        Matrix4x4 whole = Of(0).Casters[0].ViewProj, near = Of(30).Casters[0].ViewProj;
        Assert.True(Inside(whole, new Vector3(90, 90, 0)) && Inside(whole, new Vector3(20, 0, 0)));
        Assert.True(Inside(near, new Vector3(20, 0, 0)) && Inside(near, new Vector3(1, 0, 0)), "what the camera sees near it");
        Assert.True(!Inside(near, new Vector3(90, 90, 0)) && !Inside(near, new Vector3(-60, 0, 0)), "far parts and behind the camera are left out");
        Assert.True(Inside(near, new Vector3(20, 0, 10)), "the tallest caster toward the sun stays in the map's depth");
        Assert.Equal(whole, Of(5000).Casters[0].ViewProj);
        Assert.Equal((2048, 1024), (Of(0, 1600, 900).Map, Of(30, 1600, 900).Map));
    }
}
