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
    }
}
