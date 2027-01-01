using System.Numerics;
using System.Reflection;
using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using SkiaSharp;
#if ANDROID
using Color = Microsoft.Maui.Graphics.Color;
using Colors = Microsoft.Maui.Graphics.Colors;
#endif

namespace WorldSmoke;

/// <summary>
/// One still scene with depth of field and custom post passes, the same pixels asked from every renderer: the OpenTK
/// test draws the OpenGL reference, the phone draws it with Vulkan and with OpenGL ES (compare_post.py).
/// </summary>
public static class PostScene
{
    /// <summary>Width and height of every picture.</summary>
    public const int Size = 512;

    // Depth edges in red, a line across the scene (from depth to world position) in green.
    const string Edges = """
        uniform float2 iResolution;
        uniform float uSweep;
        half4 post(float2 uv, half4 color) {
            float depth = dui_depth(uv);
            if (depth > 10000.0) return half4(0.0);
            float2 dx = float2(1.0 / iResolution.x, 0.0);
            float2 dy = float2(0.0, 1.0 / iResolution.y);
            float ex = abs(dui_depth(uv + dx) + dui_depth(uv - dx) - 2.0 * depth);
            float ey = abs(dui_depth(uv + dy) + dui_depth(uv - dy) - 2.0 * depth);
            float cut = dui_world(uv).x - uSweep;
            return half4(smoothstep(0.02, 0.2, max(ex, ey)), exp(-abs(cut) * 40.0), 0.0, 1.0);
        }
        """;

    // At half size: every tap reads the pass before.
    const string Blur = """
        uniform float2 iResolution;
        half4 post(float2 uv, half4 color) {
            float2 a = float2(1.4, 0.0) / iResolution;
            float2 b = float2(0.0, 1.4) / iResolution;
            return color * 0.2 + 0.2 * (dui_previous(uv + a) + dui_previous(uv - a) + dui_previous(uv + b) + dui_previous(uv - b));
        }
        """;

    // The sharp edges by name, the soft ones from the pass before, the scene as it came in.
    const string Finish = """
        uniform float uSweep;
        half4 post(float2 uv, half4 color) {
            if (dui_depth(uv) > 10000.0) return color;
            float2 soft = dui_previous(uv).rg;
            float edge = dui_input(uv).r;
            float left = step(dui_world(uv).x, uSweep);
            float gray = dot(color.rgb, float3(0.2126, 0.7152, 0.0722));
            float3 result = mix(color.rgb, float3(0.1, 0.35, 0.6) * (0.3 + gray), left);
            result += float3(0.6, 0.9, 1.0) * edge + float3(0.2, 0.4, 0.6) * soft.x + float3(1.0, 0.45, 0.1) * soft.y;
            // uv starts at the bottom left on every renderer: darker toward the bottom.
            result *= 0.6 + 0.4 * uv.y;
            return half4(result * color.a, color.a);
        }
        """;

    static readonly DepthOfField Lens = new(4.2f, .3f, .12f, .03f);

    internal static PostChain3D Chain() => new(
        new PostPass3D("edges", Edges),
        new PostPass3D("soft", Blur, 2),
        new PostPass3D("softer", Blur, 2),
        new PostPass3D("finish", Finish, Input: "edges"));

    static readonly Camera3D Eye = new(new Vector3(1.2f, 1.6f, 5), new Vector3(0, .1f, 0), 40, .1f, 60);

    static Model3D Shapes() => new Model3D()
        .Part("floor", Mesh3D.Cuboid(9, .1f, 14), Color.FromArgb("#8A94A6")).At(0, -.65f, -3)
        .Part("near", Mesh3D.RoundedCuboid(.7f, .7f, .7f, .1f), Color.FromArgb("#D94A38")).At(.9f, -.2f, 2.1f).Turned(0, 25, 0)
        .Part("middle", Mesh3D.Sphere(.6f), Color.FromArgb("#E8B23A"))
        .Part("ring", Mesh3D.Torus(.45f, .14f), Color.FromArgb("#3A9B6B")).At(-1.4f, 0, -1.6f).Turned(70, 0, 20).Emissive(Color.FromArgb("#3AFFA0"), 1.5f)
        .Part("far", Mesh3D.Cylinder(.5f, 1.6f), Color.FromArgb("#5B6BD6")).At(1.3f, .2f, -5);

    static SkiaModel3D Model(DepthOfField? lens, PostChain3D chain, Bloom? bloom = null)
    {
        var model = new SkiaModel3D(Shapes())
        {
            Camera = Eye,
            Antialias = false,
            DepthOfField = lens,
            PostChain = chain,
            Bloom = bloom,
        };
        model.SetShaderUniform("uSweep", .1f);
        return model;
    }

    static SkiaScene3D Layer()
    {
        var layer = new SkiaScene3D()
            .Model("shapes", Shapes())
            .Model("ball", new Model3D().Part("ball", Mesh3D.Sphere(.3f), Color.FromArgb("#F2F2F2")));
        layer.Camera = Eye;
        layer.Antialias = false;
        layer.DepthOfField = Lens;
        layer.PostChain = Chain();
        layer.SetShaderUniform("uSweep", .1f);
        layer.AddXyz("shapes", "shapes", Vector3.Zero);
        layer.AddXyz("ball", "ball", new Vector3(-.8f, -.3f, 1.4f));
        return layer;
    }

    /// <summary>The numbered pictures. The first has no effect: the others must differ from it.</summary>
    public static (string Name, SkiaControl Control)[] Pictures() =>
    [
        ("1-model-plain", Model(null, null)),
        ("2-model-lens", Model(Lens, null)),
        ("3-model-passes", Model(null, Chain())),
        ("4-model-lens-passes", Model(Lens, Chain())),
        ("5-model-lens-passes-bloom", Model(Lens, Chain(), new Bloom(.8f, .4f, .7f))),
        ("6-scene-lens-passes", Layer()),
    ];

    /// <summary>The control's 3D image at <see cref="Size"/> as PNG, straight from its renderer. Call it on the canvas's drawing thread. Null while the renderer is not ready.</summary>
    public static byte[] Draw(SkiaControl control, GRContext context)
    {
        var render = control.GetType().GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(GRContext), typeof(int), typeof(int), typeof(float)])
            ?? throw new MissingMethodException(control.GetType().Name, "Render");
        // A new look shows once the driver has built its programs: the finished picture is the one to compare.
        bool Waiting()
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var target = control.GetType().GetField("_target", any)?.GetValue(control) ?? throw new MissingFieldException(control.GetType().Name, "_target");
            var ready = target.GetType().GetField("Ready", any)?.GetValue(target) ?? target.GetType().GetProperty("Ready", any)?.GetValue(target)
                ?? throw new MissingMemberException(target.GetType().Name, "Ready");
            return (bool)ready.GetType().GetProperty("Waiting", any)!.GetValue(ready)!;
        }

        // The simpler meshes for far away are made on other threads: every picture is drawn with the same meshes.
        if (control is SkiaModel3D model)
        {
            var scene = typeof(SkiaModel3D).GetField("_scene", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(model);
            var levels = typeof(SkiaModel3D).Assembly.GetType("DrawnUi.Add3d.Lod3D", true)!.GetMethod("PrepareAsync", BindingFlags.Public | BindingFlags.Static)!;
            ((Task)levels.Invoke(null, [scene])!).Wait();
        }
        else if (control is SkiaScene3D layer)
            Task.WaitAll(layer.PrepareLevelsAsync("shapes"), layer.PrepareLevelsAsync("ball"));

        SKImage image;
        var frames = 0;
        var started = Environment.TickCount64;
        do
        {
            if (frames++ > 0)
                Thread.Sleep(5);
            image = render.Invoke(control, [context, Size, Size, 1f]) as SKImage;
        }
        while (Waiting() && Environment.TickCount64 - started < 20_000);
        if (Waiting())
            throw new TimeoutException($"{control.GetType().Name} still waits for its programs after {frames} frames.");
        if (image == null)
            return null;
        context.ResetContext();
        using var bitmap = new SKBitmap(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (!image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
            throw new InvalidOperationException("The picture could not be read back.");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
