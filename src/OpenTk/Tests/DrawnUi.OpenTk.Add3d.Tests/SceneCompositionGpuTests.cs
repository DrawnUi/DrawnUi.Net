using System.Numerics;
using System.Reflection;
using DrawnUi.Draw;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

// A composed SkiaScene3D on a real GL context: free camera, an object attached to another object's node.
[Collection("Post GL")]
public class SceneCompositionGpuTests
{
    [Fact]
    public void Attached_object_moves_with_its_parent_on_screen()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128, 128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        var layer = new SkiaScene3D()
            .Model("watch", new Model3D()
                .Part("case", Mesh3D.Sphere(0.6f), Colors.White)
                .Part("lug", Mesh3D.Sphere(0.05f), Colors.White).Inside("case").At(0, 1, 0))
            .Model("strap", new Model3D().Part("band", Mesh3D.Sphere(0.4f), Colors.Red));
        layer.Camera = new Camera3D(new Vector3(0, 0, 8), Vector3.Zero, 40, 0.1f, 100);
        Assert.True(layer.AddXyz("w", "watch", new Vector3(-1.5f, 0, 0)));
        Assert.True(layer.AddXyz("s", "strap", Vector3.Zero));
        Assert.True(layer.Attach("s", "w", "lug"));
        var render = typeof(SkiaScene3D).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!;
        float RedX()
        {
            // The image belongs to the layer's target; the renderer left raw GL state behind for Skia.
            var image = (SKImage)render.Invoke(layer, new object[] { gr, 128, 128, 1f })!;
            Assert.NotNull(image);
            gr.ResetContext();
            using var bitmap = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            float sum = 0, n = 0;
            for (var y = 0; y < 128; y++)
                for (var x = 0; x < 128; x++)
                {
                    var c = bitmap.GetPixel(x, y);
                    if (c.Red > 120 && c.Green < 60 && c.Blue < 60) { sum += x; n++; }
                }
            Assert.True(n > 20, $"red pixels: {n}");
            return sum / n;
        }
        var left = RedX();
        Assert.True(layer.SetTransform("w", new Vector3(1.5f, 0, 0), Vector3.Zero, Vector3.One));
        var right = RedX();
        Assert.True(left < 64 && right > 64, $"strap at x={left} then x={right}");
        // A hidden parent hides what is attached to it; showing it brings the child back.
        Assert.True(layer.SetVisible("w", false));
        Assert.Throws<Xunit.Sdk.TrueException>(() => RedX());
        Assert.True(layer.SetVisible("w", true));
        Assert.True(RedX() > 64);
    }
    [Fact]
    public void Selection_outline_limits_outline_to_one_object_or_node()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128, 128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        var layer = new SkiaScene3D()
            .Model("pair", new Model3D()
                .Part("body", Mesh3D.Sphere(0.5f), Colors.White)
                .Part("knob", Mesh3D.Sphere(0.3f), Colors.White).At(0, 0.8f, 0));
        layer.Camera = new Camera3D(new Vector3(0, 0, 9), Vector3.Zero, 40, 0.1f, 100);
        layer.OutlineWidth = 3;
        layer.OutlineColor = Colors.Lime;
        Assert.True(layer.AddXyz("left", "pair", new Vector3(-1.5f, 0, 0)));
        Assert.True(layer.AddXyz("right", "pair", new Vector3(1.5f, 0, 0)));
        var render = typeof(SkiaScene3D).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!;
        (int Left, int Right) Green()
        {
            var image = (SKImage)render.Invoke(layer, new object[] { gr, 128, 128, 1f })!;
            gr.ResetContext();
            using var bitmap = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            int l = 0, r = 0;
            for (var y = 0; y < 128; y++)
                for (var x = 0; x < 128; x++)
                {
                    var c = bitmap.GetPixel(x, y);
                    if (c.Green > 150 && c.Red < 90 && c.Blue < 90) { if (x < 64) l++; else r++; }
                }
            return (l, r);
        }
        // The simpler meshes for far away are made on other threads: all pictures are compared with the same meshes.
        layer.PrepareLevelsAsync("pair").Wait();
        var all = Green();
        Assert.True(all.Left > 20 && all.Right > 20, $"global outline {all}");
        Assert.True(layer.SetSelectionOutline("right", null, 3, Colors.Lime));
        var whole = Green();
        Assert.True(whole.Left == 0 && whole.Right > 20, $"selected object {whole}");
        Assert.True(layer.SetSelectionOutline("right", "knob", 3, Colors.Lime));
        var knob = Green();
        Assert.True(knob.Left == 0 && knob.Right > 5 && knob.Right < whole.Right, $"selected node {knob} vs {whole}");
        Assert.False(layer.SetSelectionOutline("right", "missing", 3, Colors.Lime));
        Assert.False(layer.SetSelectionOutline("nobody", null, 3, Colors.Lime));
        Assert.False(layer.SetSelectionOutline("right", null, 0, Colors.Lime));
        Assert.Equal(knob, Green());
        Assert.True(layer.Remove("right"));
        var restored = Green();
        Assert.True(restored.Left > 20 && restored.Right == 0, $"after removal {restored}");
        Assert.True(layer.AddXyz("right", "pair", new Vector3(1.5f, 0, 0)));
        Assert.True(layer.SetSelectionOutline("left", null, 3, Colors.Lime));
        Assert.True(layer.SetSelectionOutline(null, null, 0, null));
        var back = Green();
        Assert.True(Math.Abs(back.Left - all.Left) < 20 && Math.Abs(back.Right - all.Right) < 20, $"cleared {back} vs {all}");
    }

    [Fact]
    public void A_level_of_detail_draws_its_own_vertices()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128, 128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3, 3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        var render = typeof(SkiaScene3D).GetMethod("Render", BindingFlags.NonPublic | BindingFlags.Instance)!;

        (SkiaScene3D Layer, Scene3D Scene) Ball()
        {
            var layer = new SkiaScene3D().Model("ball", new Model3D().Part("ball", Mesh3D.Sphere(0.6f), Colors.Orange));
            layer.Camera = new Camera3D(new Vector3(0, 0, 30), Vector3.Zero, 40, 0.1f, 100);
            Assert.True(layer.AddXyz("a", "ball", new Vector3(-3, 0, 0)));
            Assert.True(layer.AddXyz("b", "ball", new Vector3(3, 2, 0)));
            var models = (System.Collections.IList)typeof(SkiaScene3D).GetField("_models", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(layer)!;
            return (layer, (Scene3D)SceneOf(models[0]!));
        }

        static object SceneOf(object entry) =>
            entry.GetType().GetProperty("Scene")?.GetValue(entry) ?? entry.GetType().GetField("Scene")!.GetValue(entry)!;

        byte[] Draw(SkiaScene3D layer)
        {
            var image = (SKImage)render.Invoke(layer, new object[] { gr, 128, 128, 1f })!;
            gr.ResetContext();
            using var bitmap = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        var (layer, scene) = Ball();
        var full = Draw(Ball().Layer);
        layer.PrepareLevelsAsync("ball").Wait();
        var small = Draw(layer);
        Assert.NotEqual(full, small);

        // The same picture as a model made of that level alone.
        Assert.Contains(scene.Meshes[0][0].Levels, level =>
        {
            var (alone, whole) = Ball();
            whole.Meshes[0][0] = level.Surface;
            return Draw(alone).AsSpan().SequenceEqual(small);
        });
    }
}
