namespace PkgTest;

using System.Numerics;
using DrawnUi.Add3d;

/// <summary>
/// One page with everything the 3D add-on draws: a model with shadows, a scene with walking characters, and a 3D world.
/// In the world the cube and the ball are red without their own shader code and green with it; that code has comments in it.
/// The line on top says what went wrong, or "all ok" with the numbers of the last world frame.
/// </summary>
public static class MirrorPage
{
    // The comments are the point: after a uniform, with a semicolon inside, and between the lines.
    const string Hook = """
        #define MATERIAL_SURFACE // turn the hook on
        uniform vec3 tint; // the color; green here
        uniform float amount, extra; // how much of it
        /* the standard light follows after this */
        void materialSurface(vec3 pos, vec2 uv, vec4 attr, vec4 instance, inout vec3 albedo, inout vec3 n, inout vec3 coat) { // {
            float stripe = step(0.5, fract(pos.y * 4.0)); // stripes
            albedo = mix(albedo, tint * (0.5 + 0.5 * stripe), amount + extra);
        }
        """;

    static void Build(World3DGl w)
    {
        w.Add(Mesh3D.Cuboid(9, .1f, 7), new(.35f, .37f, .4f), roughness: .5f);
        w.Add(Mesh3D.RoundedCuboid(1.4f, 1.4f, 1.4f, .12f), new(.8f, .04f, .03f), roughness: .45f);
        w.Add(Mesh3D.Sphere(.8f), new(.8f, .04f, .03f), metallic: .2f, roughness: .3f, coat: .8f);
        w.Add(Mesh3D.Torus(.7f, .2f), new(.9f, .7f, .3f), metallic: 1, roughness: .25f);
        for (int i = 1; i <= 2; i++)
        {
            w.SetMaterialHooks(i, Hook);
            w.SetUniform(i, "tint", .05f, .7f, .15f);
            w.SetUniform(i, "amount", 1);
            w.SetUniform(i, "extra", 0);
        }

        w.SetLighting(new(-.5f, 1, .6f), new(2.6f), new(.3f, .36f, .45f), new(.12f), new(.1f, .17f, .26f), 1024, 5);
    }

    /// <summary>This page, or <see cref="WorldPage"/> with false or CHECK_PAGE=world in the environment.</summary>
    public static SkiaControl Create(bool on)
    {
        if (!on || Environment.GetEnvironmentVariable("CHECK_PAGE") == "world")
            return WorldPage.Create();

        var status = new SkiaLabel("starting") { TextColor = Colors.White, FontSize = 13, Margin = new Thickness(12, 0) };
        var model = new SkiaModel3D(Add3dGallery.Theme.Sofa) { Yaw = 25, Pitch = 12, Shadows = true, HorizontalOptions = LayoutOptions.Fill, HeightRequest = 220 };
        var scene = new SkiaScene3D { Tilt = 30, HorizontalOptions = LayoutOptions.Fill, HeightRequest = 130 }.Model("slime", Add3dGallery.Theme.Mob);
        for (int i = 0; i < 4; i++)
        {
            scene.Add("mob" + i, "slime", 60 + i * 80, 100, 70);
            scene.Play("mob" + i, "CharacterArmature|Walk");
        }

        var world = new SkiaWorld3D
        {
            HorizontalOptions = LayoutOptions.Fill,
            HeightRequest = 260,
            Build = Build,
            Camera = new(new(0, 3.2f, 6.4f), new(0, .5f, 0), 45, .1f, 60),
        };
        int frames = 0;
        World3DGl.FrameStats? stats = null; // read where the world draws, its numbers belong to that thread
        world.Frame = (s, t) =>
        {
            s.Transforms[0] = Matrix4x4.CreateTranslation(0, -.05f, 0);
            s.Transforms[1] = Matrix4x4.CreateRotationY(.5f) * Matrix4x4.CreateTranslation(-2.1f, .7f, 0);
            s.Transforms[2] = Matrix4x4.CreateTranslation(0, .8f, 0);
            s.Transforms[3] = Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateRotationY(t) * Matrix4x4.CreateTranslation(2.1f, .9f, 0);
            Interlocked.Increment(ref frames);
            stats = s.World?.Stats;
            s.Update();
        };

        async Task Report()
        {
            for (int i = 0; i < 20; i++)
            {
                await Task.Delay(1000);
                string problems = string.Join(" ", new[]
                {
                    model.Error is { Length: > 0 } e ? "model: " + e : null,
                    model.ShaderError is { Length: > 0 } s ? "shader: " + s : null,
                    stats is not { Batches: > 0 } ? "world: not drawn" : null,
                }.Where(x => x != null));
                status.Text = $"DrawnUI {typeof(SkiaControl).Assembly.GetName().Version} · {(problems == "" ? "all ok" : problems)} · world {stats?.Batches} draws, {stats?.ShadowBatches} shadow draws, {frames} frames";
                Console.WriteLine("CHECK " + status.Text);
            }
        }

        _ = Report();
        return new SkiaStack
        {
            BackgroundColor = Colors.DarkSlateGray,
            VerticalOptions = LayoutOptions.Fill,
            Padding = new Thickness(0, 44, 0, 0),
            Children = { status, model, scene, world },
        };
    }
}
