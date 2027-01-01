using System.Collections;
using System.Numerics;
using System.Reflection;
using DrawnUi.Draw;
using DrawnUi.OpenTk;
using DrawnUi.Views;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>PrepareShaders builds the programs the control then draws with.</summary>
[Collection("Post GL")]
public class PrepareShadersTests
{
    const string Glow = "uniform float2 iResolution;\nhalf4 main(float2 p) { return half4(0.1, 0.2, half(p.x / iResolution.x) * 0.3, 0.3); }";

    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    static string Key(object k)
    {
        var s = k as Slots ?? ((ValueTuple<Slots, bool>)k).Item1;
        var texts = string.Join("", s.Texts.Select((t, i) => t == null ? "" : ((Slot)i) + " "));
        return $"[{texts}lit {s.Lit} cut {s.Cut} skinned {s.Skinned} shadows {s.Shadows} grid {s.ShadowGrid}]";
    }

    static List<string> Built(GRContext gr)
    {
        var all = new List<string>();
        var table = typeof(Renderer3D).GetField("Renderers", Hidden)!.GetValue(null)!;
        object[] args = { gr, null };
        if (!(bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, args)!)
            return all;
        foreach (var name in new[] { "_programs", "_mirrorPrograms", "_morphPrograms" })
            foreach (DictionaryEntry e in (IDictionary)typeof(Renderer3D).GetField(name, Hidden)!.GetValue(args[1])!)
                all.Add(name + Key(e.Key));
        return all;
    }

    (List<string> Prepared, List<string> Added) Run(ShaderSet[] sets, Func<SkiaModel3D> make)
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(200, 200),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        Super.Init();
        var canvas = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            Content = new SkiaLayer(),
        };
        using var host = new CanvasHost(canvas);
        host.Initialize();
        host.Resize(200, 200);
        host.Render();
        var warm = canvas.PrepareShaders(sets);
        for (var i = 0; i < 20 && !warm.IsDone; i++)
            host.Render();
        Assert.True(warm.IsDone);
        var before = Built(canvas.GetGRContext());
        canvas.Content = make();
        for (var i = 0; i < 30; i++)
        {
            canvas.Update();
            host.Render();
            Thread.Sleep(5);
        }
        var after = Built(canvas.GetGRContext());
        var added = after.Except(before).ToList();
        return (before, added);
    }

    static SkiaModel3D Ball() => new(new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red))
    {
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill,
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_prepared_model_builds_nothing_in_its_first_frame(bool lit)
    {
        var (prepared, added) = Run([new ShaderSet().Glow(Glow).Lit(lit)], () =>
        {
            var ball = Ball();
            ball.GlowShader = Glow;
            if (lit)
                ball.Lights = [Light.Directional(new Vector3(0, -1, -1), Colors.White, 1)];
            return ball;
        });

        // The model's own program, nothing it does not draw with.
        Assert.Single(prepared);
        Assert.Empty(added);
    }
}
