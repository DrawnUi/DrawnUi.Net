using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using WorldSmoke;
using Xunit;

namespace DrawnUi.Add3d;

/// <summary>
/// The OpenGL reference of the depth of field and post pass pictures the phone draws with Vulkan (World3DSmoke
/// <c>--ez post true</c>). DRAWNUI_POST_PICTURES names a folder to keep them in.
/// </summary>
[Collection("Post GL")]
public class PostSceneTests
{
    [Fact]
    public void Every_effect_changes_the_picture()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(64, 64),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var context = GRContext.CreateGl();
        var folder = Environment.GetEnvironmentVariable("DRAWNUI_POST_PICTURES");
        var seen = new List<(string Name, SKBitmap Picture)>();
        foreach (var (name, control) in PostScene.Pictures())
        {
            var png = PostScene.Draw(control, context);
            Assert.NotNull(png);
            if (!string.IsNullOrEmpty(folder))
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), png);
            var picture = SKBitmap.Decode(png);
            foreach (var (other, before) in seen)
                Assert.True(Difference(picture, before) > 1, $"{name} looks like {other}");
            seen.Add((name, picture));
        }
    }

    /// <summary>Android's depth step (Renderer3D.Prepass) changes how a frame is drawn, never what it shows.</summary>
    [Fact]
    public void Depth_step_keeps_the_picture()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(64, 64),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var context = GRContext.CreateGl();
        var was = Renderer3D.Prepass;
        try
        {
            List<(string Name, SKBitmap Picture)> All(bool prepass)
            {
                Renderer3D.Prepass = prepass;
                return PostScene.Pictures().Select(p => (p.Item1, SKBitmap.Decode(PostScene.Draw(p.Item2, context)))).ToList();
            }

            foreach (var ((name, plain), (_, stepped)) in All(false).Zip(All(true)))
                Assert.True(Difference(plain, stepped) < 0.05, $"{name} differs by {Difference(plain, stepped)}");
        }
        finally
        {
            Renderer3D.Prepass = was;
        }
    }

    /// <summary>The mean difference of a color channel, 0 to 255.</summary>
    static double Difference(SKBitmap a, SKBitmap b)
    {
        double sum = 0;
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
            {
                var (p, q) = (a.GetPixel(x, y), b.GetPixel(x, y));
                sum += Math.Abs(p.Red - q.Red) + Math.Abs(p.Green - q.Green) + Math.Abs(p.Blue - q.Blue);
            }

        return sum / (3.0 * a.Width * a.Height);
    }
}
