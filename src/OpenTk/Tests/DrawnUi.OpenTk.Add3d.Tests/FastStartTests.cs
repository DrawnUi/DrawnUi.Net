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

/// <summary>A driver busy building programs never holds a frame: what is new appears once it can be drawn, what is there stays.</summary>
[Collection("Post GL")]
public class FastStartTests
{
    const string Blue = "half4 main(float2 p) { return half4(0.0, 0.0, 1.0, 1.0); }";

    const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

    /// <summary>The other tests draw one frame and look at it.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void WholeFrames() => UploadTime.Whole = true;

    sealed class Screen : IDisposable
    {
        readonly NativeWindow _window;
        readonly CanvasHost _host;
        public readonly Canvas Canvas;

        public Screen(SkiaControl content)
        {
            Renderer3D.Busy ??= false;
            GLFWProvider.CheckForMainThread = false;
            _window = new NativeWindow(new NativeWindowSettings
            {
                StartVisible = false,
                StartFocused = false,
                ClientSize = new(200, 200),
                API = ContextAPI.OpenGL,
                APIVersion = new Version(3, 3),
                Profile = ContextProfile.Core,
            });
            _window.MakeCurrent();
            Super.Init();
            Canvas = new Canvas
            {
                RenderingMode = RenderingModeType.Accelerated,
                BackgroundColor = Colors.Black,
                Content = content,
            };
            _host = new CanvasHost(Canvas);
            _host.Initialize();
            _host.Resize(200, 200);
        }

        /// <summary>One frame, whoever asked for it.</summary>
        public void Frame() => _host.Render();

        /// <summary>Frames as long as the canvas asks for them, as an app at rest gets them; how many it took.</summary>
        public int UntilAtRest(int most = 400)
        {
            var n = 0;
            while (n < most && Canvas.IsDirty)
            {
                _host.Render();
                n++;
                Thread.Sleep(5);
            }

            return n;
        }

        /// <summary>What the window shows at a point.</summary>
        public SKColor At(int x, int y)
        {
            var surface = (SKSurface)typeof(CanvasHost).GetField("_surface", Any)!.GetValue(_host)!;
            using var image = surface.Snapshot();
            using var pixel = new SKBitmap(1, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(pixel.Info, pixel.GetPixels(), pixel.RowBytes, x, y));
            return pixel.GetPixel(0, 0);
        }

        /// <summary>The canvas's 3D renderer, once it has drawn.</summary>
        public object Renderer()
        {
            var table = typeof(Renderer3D).GetField("Renderers", Any)!.GetValue(null)!;
            object[] args = [Canvas.GetGRContext(), null];
            return (bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, args)! ? args[1] : null;
        }

        /// <summary>The programs handed to the driver, twins counted apart.</summary>
        public (int Copies, int Single) Programs()
        {
            var table = typeof(Renderer3D).GetField("Renderers", Any)!.GetValue(null)!;
            object[] args = [Canvas.GetGRContext(), null];
            if (!(bool)table.GetType().GetMethod("TryGetValue")!.Invoke(table, args)!)
                return default;
            var (copies, single) = (0, 0);
            foreach (DictionaryEntry e in (IDictionary)typeof(Renderer3D).GetField("_programs", Any)!.GetValue(args[1])!)
            {
                static bool Started(object p) => p != null && (long)p.GetType().GetField("Started")!.GetValue(p)! != 0;
                copies += Started(e.Value) ? 1 : 0;
                single += Started(e.Value!.GetType().GetField("Single")!.GetValue(e.Value)) ? 1 : 0;
            }

            return (copies, single);
        }

        public void Dispose()
        {
            Renderer3D.Busy = null;
            _host.Dispose();
            _window.Dispose();
        }
    }

    static SkiaModel3D Ball(Color color) => new(new Model3D().Part("ball", Mesh3D.Sphere(1), color))
    {
        HorizontalOptions = LayoutOptions.Fill,
        VerticalOptions = LayoutOptions.Fill,
        Look = Look.Flat,
    };

    static bool Red(SKColor c) => c.Red > 150 && c.Blue < 100;

    static bool IsBlue(SKColor c) => c.Blue > 150 && c.Red < 100;

    [Theory]
    [InlineData(SkiaCacheType.None, true)]
    [InlineData(SkiaCacheType.Image, true)]
    [InlineData(SkiaCacheType.Image, false)]
    [InlineData(SkiaCacheType.Operations, true)]
    public void A_model_appears_on_a_page_at_rest_once_its_program_is_built(SkiaCacheType cache, bool busy)
    {
        Renderer3D.Busy = busy;
        using var screen = new Screen(new SkiaLayer
        {
            UseCache = cache,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl> { Ball(Colors.Red) },
        });
        for (var i = 0; i < 10; i++)
        {
            screen.Frame();
            Assert.True(!busy || screen.Canvas.IsDirty, "the next frame is asked for");
        }

        Assert.Equal(!busy, Red(screen.At(100, 100)));
        Renderer3D.Busy = false;

        Assert.InRange(screen.UntilAtRest(), busy ? 1 : 0, 20);
        Assert.True(Red(screen.At(100, 100)), $"the ball: {screen.At(100, 100)}");
    }

    [Theory]
    [InlineData(SkiaCacheType.Image)]
    [InlineData(SkiaCacheType.ImageComposite)]
    [InlineData(SkiaCacheType.Operations)]
    public void A_cached_parent_shows_each_change_of_the_model(SkiaCacheType cache)
    {
        var ball = Ball(Colors.Red);
        using var screen = new Screen(new SkiaLayer
        {
            UseCache = cache,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Children = new List<SkiaControl> { ball },
        });
        screen.Frame();
        screen.UntilAtRest();
        foreach (var color in new[] { Colors.Blue, Colors.Red, Colors.Blue })
        {
            ball.SetMaterialColor("ball", color);
            screen.Frame();
            screen.UntilAtRest();
            Assert.True(color == Colors.Blue ? IsBlue(screen.At(100, 100)) : Red(screen.At(100, 100)), $"{screen.At(100, 100)}");
        }
    }

    [Fact]
    public void A_model_on_screen_stays_while_its_new_look_is_built()
    {
        var ball = Ball(Colors.Red);
        using var screen = new Screen(ball);
        screen.Frame();
        screen.UntilAtRest();
        Assert.True(Red(screen.At(100, 100)));

        Renderer3D.Busy = true;
        ball.ColorShader = Blue;
        for (var i = 0; i < 10; i++)
        {
            screen.Frame();
            Assert.True(Red(screen.At(100, 100)), $"frame {i}: {screen.At(100, 100)}");
        }

        Renderer3D.Busy = false;
        screen.UntilAtRest();
        Assert.True(IsBlue(screen.At(100, 100)), $"the new look: {screen.At(100, 100)}");
    }

    [Fact]
    public void A_model_on_screen_stays_while_an_effect_is_built()
    {
        var ball = Ball(Colors.Red);
        using var screen = new Screen(ball);
        screen.Frame();
        screen.UntilAtRest();

        Renderer3D.Busy = true;
        ball.Bloom = new Bloom(1);
        for (var i = 0; i < 5; i++)
        {
            screen.Frame();
            Assert.True(Red(screen.At(100, 100)), $"frame {i}: {screen.At(100, 100)}");
        }

        Renderer3D.Busy = false;
        Assert.InRange(screen.UntilAtRest(), 1, 20);
        Assert.True(screen.At(100, 100).Red > 150);
    }

    [Fact]
    public void A_new_object_appears_when_it_can_be_drawn_and_the_others_stay()
    {
        var scene = new SkiaScene3D { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Look = Look.Flat, Tilt = 0 };
        scene.Model("red", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red));
        scene.Model("other", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.White));
        scene.Add("a", "red", 50, 130, 60);
        using var screen = new Screen(scene);
        screen.Frame();
        screen.UntilAtRest();
        bool Lit(int x) => screen.At(x, 100) is var c && c.Red + c.Green + c.Blue > 150;
        Assert.True(Lit(50));

        Renderer3D.Busy = true;
        scene.Add("b", "other", 150, 130, 60);
        scene.SetMaterialColorShader("b", "ball", Blue);
        for (var i = 0; i < 5; i++)
        {
            screen.Frame();
            Assert.True(Lit(50), "the first one stays");
            Assert.False(Lit(150));
        }

        Renderer3D.Busy = false;
        Assert.InRange(screen.UntilAtRest(), 1, 20);
        Assert.True(Lit(50));
        Assert.True(Lit(150), "the new one came");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Only_the_object_that_changes_waits_for_its_new_look(int count)
    {
        var scene = new SkiaScene3D { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Look = Look.Flat, Tilt = 0 };
        scene.Model("red", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red));
        // several: drawn as copies of one model, the changed one on its own
        for (var i = 0; i < count; i++)
            scene.Add("a" + i, "red", 50, 130 - i, 60);
        scene.Model("other", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red));
        scene.Add("b", "other", 150, 130, 60);
        using var screen = new Screen(scene);
        screen.Frame();
        screen.UntilAtRest();
        Assert.True(Red(screen.At(50, 100)) && Red(screen.At(150, 100)));

        Renderer3D.Busy = true;
        scene.SetMaterialColorShader("b", "ball", Blue);
        for (var i = 0; i < 5; i++)
        {
            // everything moves on: the others, and the changed one in the look it had
            for (var k = 0; k < count; k++)
                scene.SetPosition("a" + k, 50, 130 - k - i * 15);
            scene.SetPosition("b", 150, 130 - i * 15);
            screen.Frame();
            Assert.True(Red(screen.At(50, 100 - i * 15)), $"frame {i}: {screen.At(50, 100 - i * 15)}");
            Assert.True(Red(screen.At(150, 100 - i * 15)), $"frame {i}: {screen.At(150, 100 - i * 15)}");
        }

        Assert.False(Red(screen.At(50, 120)));
        Assert.True(screen.Canvas.IsDirty, "the next frame is asked for");
        Renderer3D.Busy = false;
        Assert.InRange(screen.UntilAtRest(), 1, 20);
        Assert.True(Red(screen.At(50, 40)) && IsBlue(screen.At(150, 40)), $"{screen.At(50, 40)} {screen.At(150, 40)}");
    }

    [Fact]
    public void Only_programs_that_draw_are_built()
    {
        using (var screen = new Screen(Ball(Colors.Red)))
        {
            Renderer3D.Busy = false;
            screen.Frame();
            screen.UntilAtRest();
            Assert.Equal((0, 1), screen.Programs());
        }

        var crowd = new SkiaScene3D { HorizontalOptions = LayoutOptions.Fill, VerticalOptions = LayoutOptions.Fill, Look = Look.Flat };
        crowd.Model("red", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red));
        for (var i = 0; i < 4; i++)
            crowd.Add("m" + i, "red", 30 + i * 40, 100, 30);
        using (var screen = new Screen(crowd))
        {
            Renderer3D.Busy = false;
            screen.Frame();
            screen.UntilAtRest();
            Assert.Equal((1, 0), screen.Programs());
        }
    }

    [Fact]
    public void A_refused_shader_is_told_and_the_model_draws_without_it()
    {
        Renderer3D.Busy = false;
        var ball = Ball(Colors.Red);
        ball.ColorShader = "half4 main(float2 p) { return nonsense; }";
        using var screen = new Screen(ball);
        screen.Frame();
        Assert.InRange(screen.UntilAtRest(), 0, 200);
        Assert.NotNull(ball.ShaderError);
        Assert.True(Red(screen.At(100, 100)), $"{screen.At(100, 100)}");
    }

    /// <summary>A large picture of two colors.</summary>
    static unsafe Image3D Halves(int size, uint above, uint below)
    {
        var picture = new Image3D(size, size);
        fixed (byte* p = picture.Rgba)
        {
            new Span<uint>(p, size * size / 2).Fill(above);
            new Span<uint>(p + size * size * 2, size * size / 2).Fill(below);
        }

        GC.KeepAlive(picture);
        return picture;
    }

    /// <summary>
    /// ANGLE builds a shader for its first color target ahead and again inside a draw into anything else (seconds for a lit
    /// surface). So there surfaces write one target, shadow maps have programs of their own, and it all looks the same
    /// (drawn here on desktop OpenGL both ways: a process has one driver).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_angle_surfaces_write_one_target_and_look_the_same(bool smooth)
    {
        SKColor[] Picture(bool angle)
        {
            var scene = new Model3D()
                .Part("floor", Mesh3D.Cuboid(4, .2f, 4), Colors.White).At(0, -1, 0)
                .Part("ball", Mesh3D.Sphere(.7f), Colors.Orange).At(0, -.25f, 0)
                .Part("post", Mesh3D.Cuboid(.5f, 1.6f, .5f), Colors.SkyBlue).At(1, -.1f, .4f);
            var model = new SkiaModel3D(scene)
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Pitch = 25,
                Antialias = smooth,
            };
            using var screen = new Screen(model);
            screen.Frame();
            var renderer = screen.Renderer();
            typeof(Renderer3D).GetField("_angleD3d", Any)!.SetValue(renderer, angle);
            model.Shadows = true;
            model.AmbientOcclusion = new AmbientOcclusion(.5f, 1.5f);
            model.LightShafts = new LightShafts();
            screen.UntilAtRest();
            var target = typeof(SkiaModel3D).GetFields(Any).First(f => f.FieldType == typeof(RenderTarget)).GetValue(model)!;
            Assert.Equal(angle, (uint)target.GetType().GetField("Second", Any)!.GetValue(target)! == 0);
            var depth = (IDictionary)typeof(Renderer3D).GetField("_depthPrograms", Any)!.GetValue(renderer)!;
            Assert.Equal(angle, depth.Count > 0);
            foreach (DictionaryEntry e in depth)
                Assert.Null(e.Value!.GetType().GetProperty("Error")!.GetValue(e.Value));
            var surface = (SKSurface)typeof(CanvasHost).GetField("_surface", Any)!.GetValue(typeof(Screen).GetField("_host", Any)!.GetValue(screen))!;
            using var image = surface.Snapshot();
            using var pixels = new SKBitmap(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
            return pixels.Pixels;
        }

        var (one, two) = (Picture(true), Picture(false));
        static int Apart(SKColor a, SKColor b) => Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue)));
        var apart = one.Zip(two, Apart).ToArray();
        Assert.True(one.Distinct().Count() > 200, "a lit scene");
        Assert.True(apart.Average() < .5 && apart.Count(d => d > 8) < 200, $"most {apart.Max()}, over 8: {apart.Count(d => d > 8)}, mean {apart.Average():0.000}");
    }

    /// <summary>
    /// Motion blur on ANGLE: the surfaces' moves are drawn on their own, into the same image the surfaces write together
    /// with their color elsewhere. Solid, see-through, cut out, with a skeleton, several copies, over a mirror floor.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public unsafe void On_angle_the_moves_are_drawn_on_their_own_and_are_the_same(bool depth, bool mirror)
    {
        (float[] Moves, SKColor[] Picture) Draw(bool angle)
        {
            var holes = new Image3D(64, 64);
            for (var i = 0; i < 64 * 64; i++)
                new byte[] { 255, 160, 40, (byte)((i % 64 / 8 + i / 64 / 8) % 2 * 255) }.CopyTo(holes.Rgba.Slice(i * 4, 4));
            var scene = new SkiaScene3D
            {
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Tilt = 30,
                Antialias = false,
                MirrorFloor = mirror ? new MirrorFloor() : null,
            };
            scene.Model("ball", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.Red));
            scene.Model("glass", new Model3D().Part("ball", Mesh3D.Sphere(1), Colors.SkyBlue.WithAlpha(.4f)));
            scene.Model("crate", new Model3D().Part("crate", Mesh3D.Cuboid(1, 1, 1), Colors.White));
            scene.Model("mob", File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "mob.glb")));
            for (var i = 0; i < 3; i++)
                scene.Add("ball" + i, "ball", 30 + i * 30, 60, 30);
            scene.Add("glass", "glass", 60, 90, 50);
            scene.Add("crate", "crate", 140, 90, 50);
            scene.SetMaterialImage("crate", "crate", new Texture3D(holes));
            scene.Add("mob", "mob", 90, 180, 70);
            scene.SetPlaying(false);
            using var screen = new Screen(scene);
            screen.Frame();
            var renderer = screen.Renderer();
            typeof(Renderer3D).GetField("_angleD3d", Any)!.SetValue(renderer, angle);
            scene.MotionBlur = new MotionBlur();
            if (depth)
                scene.AmbientOcclusion = new AmbientOcclusion(.5f, 1.5f);
            screen.UntilAtRest();
            foreach (var (name, x, y) in new[] { ("ball0", 36, 64), ("ball1", 60, 52), ("glass", 70, 94), ("crate", 150, 84), ("mob", 100, 176) })
                scene.SetPosition(name, x, y);
            screen.Frame();

            var target = (RenderTarget)typeof(SkiaScene3D).GetField("_target", Any)!.GetValue(scene)!;
            var post = target.Post!;
            var image = (uint)post.GetType().GetField("Second", Any)!.GetValue(post)!;
            Assert.Equal(angle, (uint)post.GetType().GetField("SecondFrame", Any)!.GetValue(post)! != 0);
            foreach (DictionaryEntry e in (IDictionary)typeof(Renderer3D).GetField("_movesPrograms", Any)!.GetValue(renderer)!)
                Assert.Null(e.Value!.GetType().GetProperty("Error")!.GetValue(e.Value));
            var moves = new float[200 * 200 * 4];
            uint frame;
            Gl.glGenFramebuffers(1, &frame);
            Gl.glBindFramebuffer(0x8D40, frame);
            Gl.glFramebufferTexture2D(0x8D40, 0x8CE0, 0x0DE1, image, 0);
            fixed (float* p = moves)
                Gl.glReadPixels(0, 0, 200, 200, 0x1908, 0x1406, p);
            Gl.glBindFramebuffer(0x8D40, 0);
            Gl.glDeleteFramebuffers(1, &frame);

            var surface = (SKSurface)typeof(CanvasHost).GetField("_surface", Any)!.GetValue(typeof(Screen).GetField("_host", Any)!.GetValue(screen))!;
            using var shown = surface.Snapshot();
            using var pixels = new SKBitmap(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(shown.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
            return (moves, pixels.Pixels);
        }

        var (apart, together) = (Draw(true), Draw(false));
        Assert.True(together.Moves.Where((_, i) => i % 4 < 2).Count(v => MathF.Abs(v) > .005f) > 1000, "things moved");
        var wrong = apart.Moves.Zip(together.Moves, (a, b) => MathF.Abs(a - b)).Count(d => d > 1e-4f);
        Assert.True(wrong == 0, $"{wrong} values differ");
        Assert.Equal(together.Picture, apart.Picture);
    }

    /// <summary>A wall whose own file brings the picture, or one that gets it from the app.</summary>
    static SkiaModel3D Wall(bool ofTheFile)
    {
        var parts = new Model3D().Part("wall", Mesh3D.Cuboid(2, 2, .1f), Colors.White);
        var picture = Halves(8192, 0xFF0000FF, 0xFFFF0000);
        SkiaModel3D wall;
        if (ofTheFile)
        {
            var scene = parts.ToScene();
            scene.Images = [picture];
            scene.Materials[0].Texture = 0;
            wall = (SkiaModel3D)Activator.CreateInstance(typeof(SkiaModel3D), BindingFlags.NonPublic | BindingFlags.Instance, null, [scene, null], null)!;
        }
        else
        {
            wall = new SkiaModel3D(parts);
            wall.SetMaterialImage("wall", new Texture3D(picture));
        }

        wall.HorizontalOptions = wall.VerticalOptions = LayoutOptions.Fill;
        wall.Look = Look.Flat;
        return wall;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_large_picture_goes_to_the_gpu_over_several_frames_and_is_shown_whole(bool ofTheFile)
    {
        UploadTime.Whole = false;
        try
        {
            // 256 MB in 128 pieces: no GPU takes them in one frame's share.
            var model = Wall(ofTheFile);
            using var screen = new Screen(model);
            screen.Frame();
            screen.Frame();
            Assert.True(screen.Canvas.IsDirty, "the next frame is asked for");
            Assert.Equal(SKColors.Black, screen.At(100, 60));

            Assert.InRange(screen.UntilAtRest(), 3, 399);
            Assert.True(Red(screen.At(100, 60)) && IsBlue(screen.At(100, 140)), $"{screen.At(100, 60)} {screen.At(100, 140)}");

            // On screen already: the old picture stays until the new one is there, never a half of it.
            model.SetMaterialImage("wall", new Texture3D(Halves(8192, 0xFFFF0000, 0xFF0000FF)));
            var frames = 0;
            while (screen.Canvas.IsDirty && frames++ < 400)
            {
                screen.Frame();
                Thread.Sleep(5);
                Assert.NotEqual(Red(screen.At(100, 60)), Red(screen.At(100, 140)));
            }

            Assert.True(frames > 2 && IsBlue(screen.At(100, 60)) && Red(screen.At(100, 140)), $"{frames} {screen.At(100, 60)}");
        }
        finally
        {
            UploadTime.Whole = true;
        }
    }
}
