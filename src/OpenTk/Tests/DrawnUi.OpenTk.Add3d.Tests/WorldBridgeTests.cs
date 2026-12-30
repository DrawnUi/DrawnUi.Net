#if WORLD_BRIDGE
using System.Numerics;
using System.Runtime.InteropServices;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Xunit;

namespace DrawnUi.Add3d;

[Collection("Post GL")]
public class WorldBridgeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [System.Runtime.InteropServices.DllImport("opengl32.dll")]
    static extern void glFinish();

    [Fact]
    public void CanvasHost_releases_world_before_disposing_Skia_context()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128,128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        var scene = new SkiaWorld3D {
            WidthRequest = 128, HeightRequest = 128,
            Build = world => world.Add(Mesh3D.Cuboid(1,1,1), Vector3.One)
        };
        var canvas = new DrawnUi.Views.Canvas { Content = scene };
        using (var host = new DrawnUi.OpenTk.CanvasHost(canvas))
        {
            host.Initialize();
            host.Resize(128,128);
            Assert.True(host.Render());
            Assert.NotNull(scene.World);
            scene.MirrorY = -0.25f;
            scene.MirrorDivisor = 10;
            scene.ScreenReflectionSettings = new(8, 12);
            scene.DisabledFeatures = WorldFeatures3D.Rain | WorldFeatures3D.Glow;
            scene.Update();
            host.Render();
            Assert.Equal(scene.DisabledFeatures, scene.World.DisabledFeatures);
            Assert.Equal(scene.MirrorY, scene.World.MirrorY);
            Assert.Equal(10, scene.World.MirrorDivisor);
            Assert.Equal(new ScreenReflections3D(8, 12), scene.World.ScreenReflectionSettings);
            // shadow samples reach the native world (dui_world_shadow_samples_v1), each count draws
            foreach (var samples in new int?[] { 1, 9, 16, null })
            {
                scene.ShadowSamples = samples;
                scene.Update();
                Assert.True(host.Render());
                Assert.Equal(samples, scene.World.ShadowSamples);
            }
            scene.MirrorY = null;
            scene.MirrorDivisor = 3;
            scene.ScreenReflectionSettings = new();
            scene.DisabledFeatures = WorldFeatures3D.None;
            scene.Update();
            host.Render();
            Assert.Equal(WorldFeatures3D.None, scene.World.DisabledFeatures);
            Assert.Null(scene.World.MirrorY);
            Assert.Equal(3, scene.World.MirrorDivisor);
        }
        Assert.Null(scene.World);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Weather_changes(bool prepare)
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(480, 320),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        var done = false;
        var run = new WeatherRun(prepare, text =>
        {
            output.WriteLine(text);
            done |= text.StartsWith("done");
        });
        var scene = new SkiaWorld3D
        {
            WidthRequest = 480,
            HeightRequest = 320,
            ScreenReflections = true,
            Camera = WeatherScene.Camera,
            Build = WeatherScene.Build,
        };
        var ready = scene.WarmUpAsync();
        scene.Frame = (s, t) =>
        {
            if (ready.IsCompletedSuccessfully)
                run.Frame(s, t);
            else
                WeatherScene.Place(s.Transforms, t);
        };
        using var host = new DrawnUi.OpenTk.CanvasHost(new DrawnUi.Views.Canvas { Content = scene });
        host.Initialize();
        host.Resize(480, 320);
        var limit = System.Diagnostics.Stopwatch.StartNew();
        while (!done && limit.Elapsed.TotalSeconds < 60)
        {
            scene.Update();
            host.Render();
            glFinish();
            Assert.False(ready.IsFaulted, ready.Exception?.ToString());
        }

        Assert.True(done, $"warm-up {ready.Status}");
    }

    [Fact]
    public void Spot_lights_and_depth_fade_change_the_picture_and_switch_off_exactly()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(128,128),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        world.SetLighting(new(.4f,1,.4f),new(.05f),new(.05f),new(.02f),new(.01f));
        int floor = world.Add(Mesh3D.Cuboid(8,.1f,8),new(.3f),roughness:.5f,reflection:.9f);
        world.SetReceiver(floor,true);
        int sign = world.Add(Mesh3D.Cuboid(.3f,.3f,.1f),Vector3.One);
        world.SetEmissive(sign,new(1,.3f,.1f),4);
        int mist = world.Add(Mesh3D.Cuboid(3,.6f,.6f),new(.5f));
        world.SetSurface(mist,unlit:true,castsShadow:false,alphaBlend:true);
        world.SetTint(mist,new(1,1,1,.5f));
        int puffs = world.AddParticles(new(1,0,0),new ParticleSystem3D(40,new(.3f,.05f,.3f),new(0,.2f,0),
            new(.05f),Vector3.Zero,2,.5f,.8f,new(1,1,1,.4f)));
        Matrix4x4[] scene = [Matrix4x4.CreateTranslation(0,-.05f,0), Matrix4x4.CreateTranslation(0,.8f,-1),
            Matrix4x4.CreateTranslation(-1,.1f,0)];
        var camera = new Camera3D(new(0,1.4f,4),new(0,.3f,0),50,.05f,100);
        byte[] Read()
        {
            var image = world.Render(256,256,camera,scene,1,true,true);
            using var bitmap = new SKBitmap(256,256,SKColorType.Rgba8888,SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return bitmap.Bytes;
        }
        long Light(byte[] pixels) => pixels.Sum(b=>(long)b);

        Read();
        var plain = Read();
        var spot = new SpotLight3D { Position = new(0,2,0) };
        world.SetSpotLights([spot with { Intensity = 6 }]);
        Assert.True(Light(Read())>Light(plain));
        world.SetSpotLights([spot with { Direction = Vector3.Zero }]);
        Assert.True(plain.SequenceEqual(Read()));
        world.SetSpotLights([]);
        Assert.True(plain.SequenceEqual(Read()));

        void Changes(Action on, Action off)
        {
            on();
            Assert.False(plain.SequenceEqual(Read()));
            off();
            Assert.True(plain.SequenceEqual(Read()));
        }
        Changes(()=>world.SetDepthFade(mist,.5f),()=>world.SetDepthFade(mist,0));
        Changes(()=>world.SetParticleDepthFade(puffs,.4f),()=>world.SetParticleDepthFade(puffs,0));

        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetDepthFade(1000,1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetDepthFade(mist,float.NaN));
        Assert.Throws<ArgumentException>(()=>world.SetParticleDepthFade(1000,1));
        Assert.Equal(56,System.Runtime.InteropServices.Marshal.SizeOf<SpotLight3D>());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Thin_glass_keeps_the_highlights_of_the_opaque_pane(bool coat, bool night)
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(128, 128),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        world.SetLighting(new(.3f, .6f, .7f), night ? Vector3.Zero : new(1), new(.2f), new(.1f), new(0));
        if (night)
        {
            world.SetPointLights([new PointLight3D(new(.5f, 1, 2), new(1, .8f, .5f), 4, 8)]);
        }

        // Reflections of the tunnel kind: surroundings and one lamp strip.
        world.SetLocalEnvironment(new(Vector3.Zero, new(5), 1, new(.1f), night ? new(.05f) : new(.5f, .6f, .8f),
            new ReflectedStrip3D(new(0, 3, 0), new(1.5f, 0, 0), new(0, 0, .3f), new(3))));

        // A black ball shows light from its surface only (alpha dims a tint by design), at every
        // angle up to grazing in one picture.
        int ball = world.Add(Mesh3D.Sphere(1), Vector3.Zero, roughness: .2f, coat: coat ? 1 : 0, reflection: 1);
        Matrix4x4[] scene = [Matrix4x4.Identity];
        var camera = new Camera3D(new(0, 0, 3.4f), Vector3.Zero, 40, .05f, 100);
        byte[] Read()
        {
            var image = world.Render(256, 256, camera, scene, 1, true, false);
            using var bitmap = new SKBitmap(256, 256, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        world.SetSurface(ball, reflection: 1, castsShadow: false);
        Read();
        var opaque = Read();
        world.SetMaterial(ball, new Vector4(0, 0, 0, .15f));
        world.SetSurface(ball, reflection: 1, alphaBlend: true, castsShadow: false);
        var plain = Read();
        world.SetGlass(ball);
        var glass = Read();
        double Worst(byte[] other)
        {
            double worst = 0;
            for (int i = 0; i < opaque.Length; i++)
            {
                if (i % 4 != 3 && opaque[i] > 100)
                    worst = Math.Max(worst, Math.Abs(other[i] - opaque[i]) / (double)opaque[i]);
            }

            return worst;
        }

        Assert.Contains(opaque.Where((_, i) => i % 4 != 3), v => v > 200);
        Assert.True(Worst(plain) > .5, $"plain alpha {Worst(plain)}");
        Assert.True(Worst(glass) < .05, $"glass {Worst(glass)}");
        world.SetGlass(ball, false);
        Assert.True(plain.SequenceEqual(Read()));
    }

    [Fact]
    public void Baked_shadow_reads_its_own_coordinates_and_spares_the_sun()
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
        using var gr = GRContext.CreateGl();

        // Left and right pixel of a white quad: every base texel is read at the first set, the shadow map
        // (left half black) at the second.
        (int Left, int Right) Draw(bool baked, bool sun, bool srgb = false)
        {
            using var world = new World3DGl(gr);
            world.SetLighting(Vector3.UnitZ, new(sun ? .5f : 0), new(.5f), new(.5f), new(0));
            var quad = Mesh3D.FromIndexed([new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0)],
                [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [0, 1, 2, 0, 2, 3],
                [new(.9f), new(.9f), new(.9f), new(.9f)]);
            world.Add(quad, Vector3.One, roughness: 1);
            world.SetMap(0, World3DGl.Map.Base, new(new Image3D(1, 1, [128, 128, 128, 255])));
            world.SetSrgbMaps(0, srgb);
            if (baked)
            {
                world.SetMap(0, World3DGl.Map.AmbientOcclusion, new(new Image3D(2, 1, [0, 0, 0, 255, 255, 255, 255, 255])), repeat: false);
                world.SetOcclusionUv(0, [new(0, 0), new(1, 0), new(1, 1), new(0, 1)]);
                Assert.Throws<ArgumentException>(() => world.SetOcclusionUv(0, [Vector2.Zero]));
            }

            var image = world.Render(64, 64, new Camera3D(new(0, 0, 2), Vector3.Zero, 45, .05f, 100), [Matrix4x4.Identity], 1, true, false);
            using var bitmap = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return (bitmap.GetPixel(10, 32).Red, bitmap.GetPixel(54, 32).Red);
        }

        var plain = Draw(false, false);
        var shade = Draw(true, false);
        var lit = Draw(true, true);
        var sunny = Draw(false, true);
        output.WriteLine($"plain {plain} shade {shade} lit {lit} sunny {sunny}");
        Assert.Equal(plain.Left, plain.Right);
        Assert.True(shade.Left < 5);
        Assert.Equal(plain.Right, shade.Right);
        Assert.InRange(lit.Left - shade.Left, sunny.Left - plain.Left - 2, 255);
        Assert.True(Draw(false, false, srgb: true).Left < plain.Left);
    }

#if CODEC_BRIDGE

    [Fact]
    public void Compressed_maps_look_like_the_originals()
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
        using var gr = GRContext.CreateGl();
        byte[] File_(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name));

        // The picture as it is near and, as small levels, far away.
        byte[] Draw(string file, float distance)
        {
            using var world = new World3DGl(gr);
            world.SetLighting(Vector3.UnitZ, Vector3.Zero, new(.9f), new(.9f), new(0));
            var quad = Mesh3D.FromIndexed([new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0)],
                [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [0, 1, 2, 0, 2, 3],
                [new(0, 1), new(1, 1), new(1, 0), new(0, 0)]);
            world.Add(quad, Vector3.One, roughness: 1);
            world.SetMapFile(0, World3DGl.Map.Base, File_(file));
            var image = world.Render(128, 128, new Camera3D(new(0, 0, distance), Vector3.Zero, 45, .05f, 100), [Matrix4x4.Identity], 1, true, false);
            using var bitmap = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        foreach (var file in new[] { "small_uastc.ktx2", "small_etc1s.ktx2" })
            foreach (var distance in new[] { 2.4f, 20f })
            {
                byte[] png = Draw("small.png", distance), ktx = Draw(file, distance);
                double off = png.Zip(ktx, (a, b) => Math.Abs(a - b)).Average();
                output.WriteLine($"{file} at {distance}: {off:0.00} of 255 off on average");
                Assert.InRange(off, 0, 3);
                Assert.True(png.Where((b, i) => i % 4 == 0 && b > 20).Any());
            }

        using var other = new World3DGl(gr);
        other.Add(Mesh3D.Sphere(1), Vector3.One);
        Assert.Throws<ArgumentException>(() => other.SetMapFile(0, World3DGl.Map.Base, File_("small_uastc.ktx2")[..200]));
    }

#endif

    [Fact]
    public async Task A_model_is_read_ahead_off_the_render_thread()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "dragon.glb"));
        using var unused = GlbFile3D.Read(bytes);
        await Assert.ThrowsAsync<InvalidDataException>(() => GlbFile3D.ReadAsync([1, 2, 3]));
        var file = await GlbFile3D.ReadAsync(bytes);

        // As the browser reads it: a picture at a time.
        await Assert.ThrowsAsync<InvalidDataException>(() => GlbFile3D.ReadInSteps([1, 2, 3]));
        await Assert.ThrowsAsync<InvalidDataException>(() => GlbFile3D.ReadInSteps([]));
        var stepped = await GlbFile3D.ReadInSteps(bytes);

        // One thread owns the window and its world.
        await Task.Factory.StartNew(() =>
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
            using var gr = GRContext.CreateGl();
            using var world = new World3DGl(gr);
            var now = world.ImportGlb(bytes);
            var later = world.ImportGlbCopies(file, 2);
            Assert.Equal(2, later.Length);
            Assert.Equal(now.Bounds, later[1].Bounds);
            Assert.Equal(now.Parts.Select(p => p.Name), later[1].Parts.Select(p => p.Name));
            Assert.Equal(now.Clips, later[0].Clips);
            Assert.Throws<ObjectDisposedException>(() => world.ImportGlb(file));
            Assert.Equal(now.Parts.Select(p => p.Name), world.ImportGlb(stepped).Parts.Select(p => p.Name));
        }, TaskCreationOptions.LongRunning);
    }

    [Fact]
    public void Ambient_occlusion_shades_corners_from_the_fill_light_only()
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
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);

        // From above: a floor and a low box on it, all one gray.
        world.Add(Mesh3D.Cuboid(8, .2f, 8), new(.5f), roughness: .9f);
        world.Add(Mesh3D.Cuboid(2, .6f, 2), new(.5f), roughness: .9f);
        Matrix4x4[] at = [Matrix4x4.CreateTranslation(0, -.1f, 0), Matrix4x4.CreateTranslation(0, .3f, 0)];
        var camera = new Camera3D(new(0, 12, .01f), Vector3.Zero, 30, .1f, 100);
        SKBitmap Draw(bool msaa)
        {
            var seen = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(world.Render(128, 128, camera, at, 1, msaa, false).ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
            return seen;
        }

        foreach (bool msaa in new[] { true, false })
        {
            // Fill light alone: dark next to the box, untouched on open floor and on top of the box.
            world.SetLighting(Vector3.UnitY, Vector3.Zero, new(.6f), new(.6f), Vector3.Zero, 512, 12);
            world.SetAmbientOcclusion(null);
            using var plain = Draw(msaa);
            world.SetAmbientOcclusion(new(1, 1.5f));
            using var shaded = Draw(msaa);
            Assert.True(world.Stats.ScreenBatches == 5, $"{world.Stats}");
            int near = 64 + 23, open = 64 + 55;
            Assert.True(shaded.GetPixel(near, 64).Red < plain.GetPixel(near, 64).Red - 8, $"{plain.GetPixel(near, 64)} {shaded.GetPixel(near, 64)}");
            Assert.InRange(shaded.GetPixel(open, 64).Red, plain.GetPixel(open, 64).Red - 3, plain.GetPixel(open, 64).Red);
            Assert.InRange(shaded.GetPixel(64, 64).Red, plain.GetPixel(64, 64).Red - 3, plain.GetPixel(64, 64).Red);

            // Switched off it is the plain picture, and nothing is drawn for it.
            world.DisabledFeatures = WorldFeatures3D.AmbientOcclusion;
            using var off = Draw(msaa);
            Assert.True(plain.Bytes.AsSpan().SequenceEqual(off.Bytes) && world.Stats.ScreenBatches == 0);
            world.DisabledFeatures = WorldFeatures3D.None;

            // Sun alone: not dimmed anywhere.
            world.SetLighting(Vector3.UnitY, new(.6f), Vector3.Zero, Vector3.Zero, Vector3.Zero, 512, 12);
            using var sun = Draw(msaa);
            world.SetAmbientOcclusion(null);
            using var sunPlain = Draw(msaa);
            Assert.True(sunPlain.Bytes.AsSpan().SequenceEqual(sun.Bytes));
        }

        // Open ground to the horizon stays clean, however strong the shade.
        at[0] = Matrix4x4.CreateScale(100, 1, 100) * at[0];
        at[1] = Matrix4x4.CreateTranslation(0, -9, 0);
        camera = new Camera3D(new(0, 1.5f, 390), new(0, 1.2f, 380), 55, .1f, 2000);
        world.SetLighting(Vector3.UnitY, Vector3.Zero, new(.6f), new(.6f), Vector3.Zero, 512, 12);
        using var road = Draw(true);
        foreach (float radius in new[] { .3f, .6f })
        {
            world.SetAmbientOcclusion(new(radius, 3));
            using var shaded = Draw(true);
            int most = Enumerable.Range(66, 62).Max(y => road.GetPixel(64, y).Blue - shaded.GetPixel(64, y).Blue);
            Assert.True(most <= 2, $"radius {radius}: {most}");
        }

        Assert.Throws<ArgumentException>(() => world.SetAmbientOcclusion(new(-1)));
        Assert.Throws<ArgumentException>(() => world.SetAmbientOcclusion(new(1, float.NaN)));
    }

    [Fact]
    public void Hdr_tells_a_lamp_from_a_white_wall()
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
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);

        // Two spheres before the night: a white one in full light on the left, a lamp on the right.
        int white = world.Add(Mesh3D.Sphere(.5f), new(.95f), roughness: .9f);
        int lamp = world.Add(Mesh3D.Sphere(.5f), new(.1f), roughness: .9f);
        int smoke = world.Add(Mesh3D.Cuboid(1, 1, .01f), new(.1f), roughness: .9f);
        foreach (int i in new[] { white, lamp })
            world.SetSurface(i, exposure: 1);
        world.SetSurface(smoke, unlit: true, alphaBlend: true);
        world.SetEmissive(lamp, new(1, .8f, .5f), 40);
        Matrix4x4[] at = [Matrix4x4.CreateTranslation(-1.5f, 0, 0), Matrix4x4.CreateTranslation(1.5f, 0, 0), Matrix4x4.CreateTranslation(0, -40, 0)];
        world.SetLighting(Vector3.UnitZ, new(4), new(1), new(1), Vector3.Zero, 512, 12);
        var camera = new Camera3D(new(0, 0, 9), Vector3.Zero, 30, .1f, 100);
        SKBitmap Draw(bool msaa, bool reflections = false)
        {
            var seen = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(world.Render(128, 128, camera, at, 1, msaa, reflections).ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
            return seen;
        }

        // No effect on: the same picture.
        using var plain = Draw(false);
        world.SetHdr(true);
        using var same = Draw(false);
        Assert.True(plain.Bytes.Zip(same.Bytes).All(p => Math.Abs(p.First - p.Second) <= 1));

        // Three stops darker the wall goes gray, the lamp stays bright. Without HDR both are the same white.
        int left = 64 - 40, right = 64 + 40;
        world.SetPostProcessing(new(Exposure: -3));
        using var dark = Draw(true);
        Assert.True(dark.GetPixel(right, 64).Red > 250 && dark.GetPixel(left, 64).Red < 220, $"{dark.GetPixel(left, 64)} {dark.GetPixel(right, 64)}");
        world.DisabledFeatures = WorldFeatures3D.Hdr;
        using var flat = Draw(true);
        Assert.InRange(flat.GetPixel(right, 64).Red - flat.GetPixel(left, 64).Red, -3, 3);
        world.DisabledFeatures = WorldFeatures3D.None;

        // The lamp glows more, in its color.
        world.SetPostProcessing(new(Bloom: .5f));
        using var glow = Draw(true);
        int Beside(SKBitmap b, int x) => b.GetPixel(x, 64 - 16).Red;
        Assert.True(Beside(glow, right) > Beside(glow, left) + 40, $"{glow.GetPixel(left, 48)} {glow.GetPixel(right, 48)}");
        Assert.True(glow.GetPixel(right, 48).Red > glow.GetPixel(right, 48).Blue);

        // With everything that copies or reads the frame.
        world.SetPostProcessing(new(Bloom: .3f, FocusDistance: 9, BlurPixels: 6));
        world.SetVolumetricFog(new());
        world.SetColorLook(new(Contrast: 1.1f));
        world.SetShutter(.02f);
        using var all = Draw(true, true);
        Assert.True(all.GetPixel(right, 64).Red > 200, $"{all.GetPixel(right, 64)}");
        Assert.Equal(OpenTK.Graphics.OpenGL.ErrorCode.NoError, OpenTK.Graphics.OpenGL.GL.GetError());
    }

    [Fact]
    public void Lens_blur_leaves_no_ring_around_a_lamp()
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
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);

        // A lamp in focus before a night far out of focus.
        int lamp = world.Add(Mesh3D.Sphere(.5f), new(.1f), roughness: .9f);
        world.SetEmissive(lamp, new(1, .8f, .5f), 40);
        world.SetLighting(Vector3.UnitZ, new(1), new(.1f), new(.1f), Vector3.Zero, 512, 12);
        Matrix4x4[] at = [Matrix4x4.Identity];
        var camera = new Camera3D(new(0, 0, 9), Vector3.Zero, 30, .1f, 100);
        SKBitmap Draw(bool msaa)
        {
            var seen = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(world.Render(128, 128, camera, at, 1, msaa).ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
            return seen;
        }

        var rings = new List<string>();
        foreach (bool hdr in new[] { false, true })
            foreach (bool msaa in new[] { false, true })
            {
                world.SetHdr(hdr);
                world.SetPostProcessing(null);
                using var sharp = Draw(msaa);
                world.SetPostProcessing(new(FocusDistance: 9, FocusRange: .5f, BlurPixels: 6));
                using var blurred = Draw(msaa);

                // The night next to the lamp stays as dark as without the blur.
                int most = 0;
                for (int y = 0; y < 128; y++)
                    for (int x = 0; x < 128; x++)
                        if (Enumerable.Range(-1, 3).All(i => Enumerable.Range(-1, 3).All(j => sharp.GetPixel(Math.Clamp(x + i, 0, 127), Math.Clamp(y + j, 0, 127)).Red < 40)))
                            most = Math.Max(most, blurred.GetPixel(x, y).Red - sharp.GetPixel(x, y).Red);
                if (most > 8)
                    rings.Add($"hdr {hdr}, msaa {msaa}: {most} brighter");
            }

        Assert.Empty(rings);
    }

    [Fact]
    public void Near_shadow_maps_are_sharper_and_join_the_far_one_without_a_line()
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
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);

        // A thin rail over the ground, and a roof high up beside it, far outside of the near maps.
        foreach (var shape in new[] { Mesh3D.Cuboid(200, .2f, 200), Mesh3D.Cuboid(.08f, .08f, 30), Mesh3D.Cuboid(200, .5f, 200) })
            world.SetSurface(world.Add(shape, new(.95f), roughness: .9f), exposure: 1);
        Matrix4x4[] at = [Matrix4x4.CreateTranslation(0, -.1f, 0), Matrix4x4.CreateTranslation(0, .3f, 0), Matrix4x4.CreateTranslation(0, -9, 0)];
        world.SetLighting(Vector3.Normalize(new(-.8f, .6f, 0)), new(1.5f), new(.2f), new(.2f), Vector3.Zero, 512, 150);
        var camera = new Camera3D(new(1.2f, 2, 6), new(0, 0, -4), 50, .1f, 500);
        SKBitmap Draw()
        {
            var seen = new SKBitmap(160, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(world.Render(160, 128, camera, at, 1).ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
            Assert.Equal(OpenTK.Graphics.OpenGL.ErrorCode.NoError, OpenTK.Graphics.OpenGL.GL.GetError());
            return seen;
        }

        // The rail is white and unlit: the darkest pixel of a row is its shadow.
        world.SetSurface(1, unlit: true, exposure: 1);
        static int Darkest(SKBitmap b, int y) => Enumerable.Range(0, 160).Min(x => b.GetPixel(x, y).Green);

        using var one = Draw();
        world.SetNearShadows(8, 30);
        using var three = Draw();
        Assert.True(Darkest(three, 100) < Darkest(one, 100) - 25, $"{Darkest(one, 100)} {Darkest(three, 100)}");
        Assert.True(world.Stats.ShadowBatches > 0);

        // A frame later nothing has changed: every map is kept.
        Draw().Dispose();
        Assert.Equal(0ul, world.Stats.ShadowBatches);

        // Under the high roof all maps give the same shade, also where one turns into the next.
        at[1] = Matrix4x4.CreateTranslation(0, -9, 0);
        at[2] = Matrix4x4.CreateTranslation(0, 40, 0);
        using var shaded = Draw();
        world.DisabledFeatures = WorldFeatures3D.NearShadows;
        using var plain = Draw();
        Assert.True(plain.Bytes.Zip(shaded.Bytes).All(p => Math.Abs(p.First - p.Second) <= 1));
        Assert.True(plain.GetPixel(80, 100).Green < one.GetPixel(10, 100).Green - 40);

        // Switched off it is the old picture to the byte.
        at[1] = Matrix4x4.CreateTranslation(0, .3f, 0);
        at[2] = Matrix4x4.CreateTranslation(0, -9, 0);
        using var off = Draw();
        Assert.Equal(one.Bytes, off.Bytes);
        Assert.Throws<ArgumentException>(() => world.SetNearShadows(-1));
    }

    /// <summary>Rolling ground 96 x 48 in two stretches: one object, one transform.</summary>
    [Fact]
    public void The_mirror_shows_the_lighter_mesh_and_the_camera_does_not()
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
        using var gl = GRGlInterface.Create();
        using var gr = GRContext.CreateGl(gl);
        using var world = new World3DGl(gr);
        int box = world.Add(Mesh3D.Cuboid(1, 1, 1), new(1, .7f, .2f));
        int floor = world.Add(Mesh3D.Cuboid(30, .1f, 30), new(.12f), roughness: .08f, reflection: 1);
        int low = world.Add(Mesh3D.Cuboid(1, .4f, 1), new(1, .7f, .2f));
        int group = world.AddGroup();
        world.SetVisible(low, false);
        world.SetReceiver(floor, true);
        world.SetPlane([box], 0);
        world.SetLighting(new(.4f, 1, .6f), Vector3.One, new(.5f), new(.3f), new(.1f), 0);

        var camera = new Camera3D(new(0, 1.6f, 6.5f), new(0, .7f, 0), 50, .1f, 100);
        Matrix4x4[] transforms = [Matrix4x4.CreateTranslation(0, 1, 0), Matrix4x4.CreateTranslation(0, -.05f, 0),
            Matrix4x4.Identity, Matrix4x4.Identity];
        byte[] Read()
        {
            var image = world.Render(256, 256, camera, transforms, screenReflections: true);
            Assert.True(world.Stats.PlanarBatches > 0);
            using var bitmap = new SKBitmap(256, 256, SKColorType.Rgba8888, SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        int Changed(byte[] a, byte[] b, bool top) => a.Zip(b, (x, y) => Math.Abs(x - y))
            .Skip(top ? 0 : a.Length / 2).Take(a.Length / 2).Count(d => d > 30);

        var full = Read();
        world.SetPlanarMesh(box, low);
        var light = Read();
        Assert.True(Changed(full, light, top: false) > 300, $"mirror: {Changed(full, light, top: false)}");
        Assert.True(Changed(full, light, top: true) < 30, $"camera: {Changed(full, light, top: true)}");
        world.SetPlanarMesh(box, null);
        Assert.Equal(full, Read());

        Assert.Throws<ArgumentOutOfRangeException>(() => world.SetPlanarMesh(99, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.SetPlanarMesh(box, box));
        Assert.Throws<ArgumentException>(() => world.SetPlanarMesh(group, low));
        Assert.Throws<ArgumentException>(() => world.SetPlanarMesh(box, group));
    }

    [Fact]
    public void Stretches_draw_the_same_ground_skip_what_is_out_of_sight_and_turn_simple_far_away()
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
        using var gl = GRGlInterface.Create();
        using var gr = GRContext.CreateGl(gl);
        using var world = new World3DGl(gr);
        List<Vector3> points = [], normals = [];
        List<Vector2> uvs = [];
        List<uint> triangles = [];
        for (uint z = 0; z <= 48; z++)
            for (uint x = 0; x <= 24; x++)
            {
                points.Add(new(x * 2f - 24, MathF.Sin(x * .4f) + MathF.Cos(z * .21f) * 2, z * 2f - 48));
                normals.Add(Vector3.UnitY);
                uvs.Add(new(x * .1f, z * .1f));
                uint a = z * 25 + x;
                if (x < 24 && z < 48)
                    triangles.AddRange([a, a + 25, a + 1, a + 1, a + 25, a + 26]);
            }

        var ground = Mesh3D.FromIndexed(CollectionsMarshal.AsSpan(points), CollectionsMarshal.AsSpan(normals),
            CollectionsMarshal.AsSpan(triangles), CollectionsMarshal.AsSpan(uvs));
        int whole = world.Add(ground, new(.3f, .6f, .2f));
        int far = world.Add(Mesh3D.Cuboid(1, 1, 1), new(.9f, .1f, .1f));
        int cut = world.AddStretches(ground, new(.3f, .6f, .2f), new Stretches3D(Size: 48, Far: 300, Error: .5f, FarMaterial: far));
        Assert.Equal(2, cut);
        Assert.Equal(3, world.Count);
        world.SetVisible(far, false);
        world.SetLighting(new(.4f, 1, .4f), Vector3.One, new(.5f), new(.2f), new(.1f), 0);

        var place = Matrix4x4.CreateRotationY(.3f) * Matrix4x4.CreateTranslation(5, 0, -3);
        Matrix4x4[] transforms = [place, Matrix4x4.Identity, place];
        byte[] Read(Camera3D camera)
        {
            var image = world.Render(256, 256, camera, transforms);
            using var bitmap = new SKBitmap(256, 256, SKColorType.Rgba8888, SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        int Difference(byte[] a, byte[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max();
        double Red(byte[] a) => a.Where((_, i) => i % 4 == 0).Average(v => v);

        var above = new Camera3D(new(5, 110, 30), new(5, 0, -3), 50, .1f, 2000);
        world.SetVisible(cut, false);
        var one = Read(above);
        world.SetVisible(whole, false);
        world.SetVisible(cut, true);
        var both = Read(above);
        Assert.True(Difference(one, both) <= 2, $"{Difference(one, both)}");
        Assert.Equal(2304UL, world.Stats.Triangles);

        // Standing at one end and looking away from the other: half of the ground is left.
        var end = Vector3.Transform(new(0, 6, 24), place);
        Read(new Camera3D(end, Vector3.Transform(new(0, 0, 60), place), 50, .1f, 2000));
        Assert.Equal(1152UL, world.Stats.Triangles);

        // A quality setting pulls the simple versions, with their own material, into the same view.
        world.SetDistantRange(cut, 19, 20);
        var simple = Read(above);
        Assert.InRange(world.Stats.Triangles, 1UL, 800UL);
        Assert.True(Red(simple) > Red(both) + 10, $"{Red(simple)} {Red(both)}");
        world.SetDistantRange(cut, float.PositiveInfinity, float.PositiveInfinity);
        Assert.True(both.SequenceEqual(Read(above)));

        // One object: its material, tint and what lies under the pointer.
        world.SetTint(cut, new(.2f, .2f, .2f, 1));
        Assert.True(Difference(both, Read(above)) > 20);
        world.SetTint(cut, Vector4.One);
        world.SetMaterial(cut, new Vector4(0, 0, 1, 1));
        Assert.True(Difference(both, Read(above)) > 20);
        Assert.Equal(cut, world.Pick(.5f, .5f, 1)?.Index);

        Assert.Throws<ArgumentException>(() => world.AddStretches(ground, Vector3.One, default));
        Assert.Throws<ArgumentException>(() => world.AddStretches(ground, Vector3.One, new Stretches3D(FarMaterial: 9)));
        Assert.Throws<ArgumentException>(() => world.SetDistantRange(cut, 3, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.SetDistantRange(9, 1, 2));
        Assert.Equal(3, world.Count);
    }

    [Fact]
    public void Sharpening_makes_edges_crisper_and_stays_within_the_picture()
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
        using var gl = GRGlInterface.Create();
        using var gr = GRContext.CreateGl(gl);
        using var world = new World3DGl(gr);

        // A tilted grey bar before a darker wall: every edge a slanted one, softened by SMAA or MSAA.
        world.SetSurface(world.Add(Mesh3D.Cuboid(1.4f, .5f, .1f), new(.45f), roughness: .9f), unlit: true, exposure: 1);
        world.SetSurface(world.Add(Mesh3D.Cuboid(20, 20, .1f), new(.2f), roughness: .9f), unlit: true, exposure: 1);
        Matrix4x4[] at = [Matrix4x4.CreateRotationZ(.4f), Matrix4x4.CreateTranslation(0, 0, -3)];
        world.SetLighting(Vector3.UnitY, new(1), new(.2f), new(.2f), Vector3.Zero);
        var camera = new Camera3D(new(0, 0, 3), Vector3.Zero, 50, .1f, 50);
        SKBitmap Draw()
        {
            var seen = new SKBitmap(160, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(world.Render(160, 128, camera, at, 1, msaa: world.Smaa != true).ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
            Assert.Equal(OpenTK.Graphics.OpenGL.ErrorCode.NoError, OpenTK.Graphics.OpenGL.GL.GetError());
            return seen;
        }

        static int Steps(SKBitmap b) => Enumerable.Range(0, 128).Sum(y => Enumerable.Range(1, 159).Sum(x =>
            (b.GetPixel(x, y).Green - b.GetPixel(x - 1, y).Green) * (b.GetPixel(x, y).Green - b.GetPixel(x - 1, y).Green)));

        foreach (var (name, fx, hdr, smaa, look) in new (string, PostProcessing3D?, bool, bool, ColorLook3D?)[]
                 {
                     ("alone", null, false, false, null),
                     ("smoothed", null, false, true, null),
                     ("look", null, false, true, new(Contrast: 1.2f)),
                     ("finish", new() { Exposure = .1f }, false, false, null),
                     ("hdr", null, true, true, new(Contrast: 1.2f)),
                 })
        {
            world.SetPostProcessing(fx);
            world.SetHdr(hdr);
            world.SetColorLook(look);
            world.Smaa = smaa;
            world.Sharpen = 0;
            using var soft = Draw();
            var passes = world.Stats.Batches;

            // What counts as 0 changes no pixel and adds no pass.
            foreach (var none in new[] { -1, float.NaN, float.PositiveInfinity })
            {
                world.Sharpen = none;
                using var same = Draw();
                Assert.Equal(soft.Bytes, same.Bytes);
                Assert.Equal(passes, world.Stats.Batches);
            }

            world.Sharpen = .5f;
            using var half = Draw();
            Assert.Equal(passes + 1, world.Stats.Batches);
            world.Sharpen = 1;
            using var full = Draw();
            world.Sharpen = 7;
            using var above = Draw();
            Assert.Equal(full.Bytes, above.Bytes);
            Assert.True(Steps(soft) < Steps(half) && Steps(half) < Steps(full), $"{name}: {Steps(soft)} {Steps(half)} {Steps(full)}");

            // Each pixel stays between the smoothed picture's own five there, so the smoothing is what was sharpened.
            for (var y = 1; y < 127; y++)
                for (var x = 1; x < 159; x++)
                {
                    int[] near = [soft.GetPixel(x, y).Green, soft.GetPixel(x - 1, y).Green, soft.GetPixel(x + 1, y).Green, soft.GetPixel(x, y - 1).Green, soft.GetPixel(x, y + 1).Green];
                    Assert.InRange(full.GetPixel(x, y).Green, near.Min(), near.Max());
                }

            world.Sharpen = 0;
            using var off = Draw();
            Assert.Equal(soft.Bytes, off.Bytes);
        }

        // Everything far out of focus: the lens blur stays as it is.
        world.SetHdr(false);
        world.SetPostProcessing(new() { FocusDistance = .5f, FocusRange = .1f, BlurPixels = 6 });
        using var blurred = Draw();
        Assert.True(Steps(blurred) > 0);
        world.Sharpen = 1;
        using var still = Draw();
        Assert.Equal(blurred.Bytes, still.Bytes);
    }

    [Fact]
    public void Marks_lie_on_what_they_are_put_on_and_fade()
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
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);

        // From above: a gray floor, a box in the middle, and marks for each. Red left half, green right half.
        int floor = world.Add(Mesh3D.Cuboid(8, .2f, 8), new(.2f), roughness: .9f);
        int box = world.Add(Mesh3D.Cuboid(1, 1, 1), new(.2f), roughness: .9f);
        int road = world.AddMarks(200), dirt = world.AddMarks(50);
        world.SetParent(dirt, box);
        using var picture = new SKBitmap(16, 16, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                picture.SetPixel(x, y, x < 8 ? SKColors.Red : SKColors.Lime);
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        foreach (int marks in new[] { road, dirt })
        {
            world.SetMapFile(marks, World3DGl.Map.Base, png.ToArray());
            world.SetSurface(marks);
        }

        world.SetLighting(Vector3.UnitY, new(.5f), new(.5f), new(.5f), Vector3.Zero, 512, 12);
        Matrix4x4[] at = [Matrix4x4.CreateTranslation(0, -.1f, 0), Matrix4x4.CreateTranslation(0, .5f, 0), Matrix4x4.Identity, Matrix4x4.Identity];
        var camera = new Camera3D(new(0, 12, .01f), Vector3.Zero, 30, .1f, 100);
        using var seen = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);
        void Draw()
        {
            var image = world.Render(128, 128, camera, at, 1, true, false);
            Assert.True(image.ReadPixels(seen.Info, seen.GetPixels(), seen.RowBytes, 0, 0));
        }

        SKColor At(float x, float z) => seen.GetPixel((int)(64 + x * 19.9f), (int)(64 + z * 19.9f));
        static bool Red(SKColor c) => c.Red > 200 && c.Green < 60;
        static bool Green(SKColor c) => c.Green > 200 && c.Red < 60;
        static bool Clean(SKColor c) => Math.Abs(c.Red - c.Green) < 4 && c.Red is > 60 and < 180;

        // Placed before the first frame, on objects that get their place with it.
        int mark = world.PlaceMark(road, new(Vector3.Zero, -Vector3.UnitY, -Vector3.UnitZ, 4, 2), floor);
        Draw();
        Assert.True(Red(At(-1.5f, 0)) && Green(At(1.5f, 0)), $"{At(-1.5f, 0)} {At(1.5f, 0)}");
        Assert.True(Clean(At(0, 0)), "the box stays clean");
        Assert.True(world.Stats.ShadowBatches == 2, $"marks cast no shadow: {world.Stats}");
        Assert.True(Clean(At(-1.5f, 1.4f)) && Clean(At(2.4f, 0)), "outside its size");

        // Half strength, then on the box, which carries its dirt away.
        Assert.True(world.SetMarkOpacity(road, mark, .5f));
        int spot = world.PlaceMark(dirt, new(new(0, 1, 0), -Vector3.UnitY, -Vector3.UnitZ, 3, 3, .5f), box);
        Draw();
        Assert.True(At(-1.5f, 0).Green > 60 && At(-1.5f, 0).Red > At(-1.5f, 0).Green + 60, $"{At(-1.5f, 0)}");
        Assert.True(Red(At(-.3f, 0)) && Green(At(.3f, 0)), $"{At(-.3f, 0)} {At(.3f, 0)}");
        at[1] = Matrix4x4.CreateTranslation(0, .5f, 2.4f);
        Draw();
        Assert.True(Red(At(-.3f, 2.5f)) && Green(At(.3f, 2.5f)));

        // Marks follow the surface under them: rain on the road darkens the mark too.
        var dry = At(-1.5f, 0);
        using var rain = new SKBitmap(4, 4, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        rain.Erase(SKColors.White);
        using var wear = rain.Encode(SKEncodedImageFormat.Png, 100);
        world.SetMapFile(road, World3DGl.Map.Wear, wear.ToArray());
        world.SetWetness(road, 1, .4f, .8f);
        Draw();
        Assert.True(At(-1.5f, 0).Red < dry.Red - 10, $"{dry} {At(-1.5f, 0)}");
        world.SetWetness(road, 0);

        // Removed, off, and wrong ones.
        Assert.True(world.RemoveMark(dirt, spot) && !world.RemoveMark(dirt, spot));
        world.ClearMarks(road);
        Draw();
        Assert.True(Clean(At(-1.5f, 0)) && Clean(At(-.3f, 2.5f)));
        Assert.Throws<ArgumentException>(() => world.PlaceMark(road, new(Vector3.Zero, Vector3.Zero, Vector3.UnitZ, 1, 1), floor));
        Assert.Throws<ArgumentException>(() => world.PlaceMark(road, new(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, 1, 1)));
        Assert.Throws<ArgumentException>(() => world.PlaceMark(floor, new(Vector3.Zero, -Vector3.UnitY, Vector3.UnitZ, 1, 1), floor));
    }

    [Fact]
    public void Particles_stay_in_the_world_and_take_the_light()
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
        using var gr = GRContext.CreateGl();

        // One white particle over the whole picture, and what lights it.
        SKColor[] Draw(float lit, Action<World3DGl> light, float exposure = 0)
        {
            using var white = new SKBitmap(4, 4, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            white.Erase(SKColors.White);
            using var png = white.Encode(SKEncodedImageFormat.Png, 100);
            using var world = new World3DGl(gr);
            world.Add(Mesh3D.Sphere(.01f), Vector3.One);
            var sheet = new ParticleSheet3D(world.AddPicture(png.ToArray()), 1, 1) { FadeIn = 0, FadeOut = 0 };
            light(world);
            int emitter = world.AddParticles(Vector3.Zero, new(1, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 1, 2, 2, Vector4.One)
            {
                Sheet = sheet,
                Lit = lit,
                Exposure = exposure,
            });
            world.SetParticleState(emitter, Vector3.Zero, .5f);
            var image = world.Render(64, 64, new Camera3D(new(0, 0, 3), Vector3.Zero, 30, .05f, 100), [Matrix4x4.CreateTranslation(0, 0, -50)], 1, true, false);
            using var bitmap = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return [bitmap.GetPixel(32, 32), bitmap.GetPixel(4, 32), bitmap.GetPixel(60, 32), bitmap.GetPixel(32, 4), bitmap.GetPixel(32, 60)];
        }

        static int Display(double linear) => (int)Math.Round(255 * Math.Pow(Math.Clamp(linear, 0, 1), 1 / 2.2));
        // Worked out at the corners, so the middle is a little off.
        static void Near(int expected, byte value) => Assert.True(Math.Abs(expected - value) < 12, $"{value}, expected {expected}");

        // Off, the light changes nothing.
        void Dusk(World3DGl w) => w.SetLighting(Vector3.UnitX, new(.4f, .4f, .4f), new(.2f, .2f, .2f), new(.05f, .05f, .05f), Vector3.Zero, 0, 0, Vector3.Zero);
        Assert.All(Draw(0, Dusk), c => Assert.Equal(SKColors.White, c));

        // The middle: mean fill and half the sun. Brighter to the sun, and to the sky above.
        var dusk = Draw(1, Dusk);
        Near(Display(.125 + .2), dusk[0].Red);
        Assert.True(dusk[2].Red > dusk[0].Red + 15 && dusk[1].Red < dusk[0].Red - 15, string.Join(" ", dusk));
        Assert.True(dusk[3].Red > dusk[4].Red + 4, string.Join(" ", dusk));
        Near((255 + dusk[0].Red) / 2, Draw(.5f, Dusk)[0].Red);

        // Exposure tones it down as it does the ground.
        double c = .325 * 2;
        Near(Display(c * (2.51 * c + .03) / (c * (2.43 * c + .59) + .14)), Draw(1, Dusk, 2)[0].Red);

        // Night, a red lamp on the left, then a spot that shines past the particle.
        void Night(World3DGl w) => w.SetLighting(Vector3.UnitY, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 0, 0, Vector3.Zero);
        Assert.Equal(0, Draw(1, Night)[0].Red);
        var lamp = Draw(1, w => { Night(w); w.SetPointLights([new PointLight3D(new(-2, 0, 0), Vector3.UnitX, 1, 8)]); });
        Assert.True(lamp[1].Red > lamp[2].Red + 15 && lamp[0].Red > 60 && lamp[0].Green == 0, string.Join(" ", lamp));

        int Spot(Vector3 to) => Draw(1, w => { Night(w); w.SetSpotLights([new SpotLight3D(new(0, 0, 2), to, Vector3.One, 1, 8, 10, 20)]); })[0].Red;
        Assert.True(Spot(-Vector3.UnitZ) > 100 && Spot(Vector3.UnitX) == 0, $"{Spot(-Vector3.UnitZ)} {Spot(Vector3.UnitX)}");

        // An emitter that drives to the right: what it left behind stays, it does not follow.
        using var road = new World3DGl(gr);
        road.Add(Mesh3D.Sphere(.01f), Vector3.One);
        Night(road);
        int smoke = road.AddParticles(Vector3.Zero, new(60, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 1, .1f, .1f, Vector4.One) { WorldSpace = true });
        using var picture = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Premul);

        // Columns with smoke in them.
        int[] Columns(float x, float time, float opacity)
        {
            road.SetParticleState(smoke, new(x, 0, 0), time, opacity);
            var image = road.Render(128, 128, new Camera3D(new(0, 0, 4), Vector3.Zero, 30, .05f, 100), [Matrix4x4.CreateTranslation(0, 0, -50)], time, true, false);
            Assert.True(image.ReadPixels(picture.Info, picture.GetPixels(), picture.RowBytes, 0, 0));
            return Enumerable.Range(0, 128).Where(i => Enumerable.Range(56, 16).Any(j => picture.GetPixel(i, j).Red > 20)).ToArray();
        }

        Assert.Empty(Columns(-.8f, 1, 1));
        int[] seen = [];
        for (int i = 1; i <= 30; i++)
            seen = Columns(-.8f + i * .02f, 1 + i / 60f, 1);
        // From -0.8 to -0.2 of 1.07 either way.
        Assert.True(seen[0] is > 8 and < 26 && seen[^1] is > 48 and < 62 && seen.Length > 30, string.Join(" ", seen));
        // A respawn on the right, switched off: no line to it, the old smoke stays.
        var after = Columns(.8f, 1 + 31 / 60f, 0);
        Assert.True(Math.Abs(after[0] - seen[0]) < 4 && after[^1] < seen[^1] + 3, string.Join(" ", after));
        Assert.Empty(Columns(.8f, 2.6f, 0));
    }

    [Fact]
    public void Picture_particles_play_their_sheet_and_take_the_tint()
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
        using var gr = GRContext.CreateGl();

        // 2 x 2 frames: white with a black lower half, gray, white, gray.
        using var sheet = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
                sheet.SetPixel(x, y, y < 32 && x < 32 ? y < 16 ? SKColors.White : SKColors.Black : x < 32 ? SKColors.White : new SKColor(128, 128, 128));
        using var png = sheet.Encode(SKEncodedImageFormat.Png, 100);

        // One particle filling the picture, at `age` of its life of one second.
        SKBitmap Draw(float age, Func<ParticleSheet3D, ParticleSheet3D>? with = null)
        {
            using var world = new World3DGl(gr);
            world.Add(Mesh3D.Sphere(.01f), Vector3.One);
            var settings = new ParticleSheet3D(world.AddPicture(png.ToArray()), 2, 2) { FadeIn = 0, FadeOut = 0 };
            var system = new ParticleSystem3D(1, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 1, 2, 2, new(1, .5f, 0, 1))
            {
                Sheet = with?.Invoke(settings) ?? settings,
            };
            int emitter = world.AddParticles(Vector3.Zero, system);
            world.SetParticleState(emitter, Vector3.Zero, age);
            var image = world.Render(64, 64, new Camera3D(new(0, 0, 3), Vector3.Zero, 30, .05f, 100), [Matrix4x4.CreateTranslation(0, 0, -50)], 1, true, false);
            var bitmap = new SKBitmap(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap;
        }

        static void Near(int red, int green, SKColor c) => Assert.True(Math.Abs(c.Red - red) < 6 && Math.Abs(c.Green - green) < 6 && c.Blue < 6, $"{c}, expected {red} {green}");

        using (var first = Draw(.001f))
        {
            // Upright, tinted orange, no neighbour frame at its edges.
            Near(255, 128, first.GetPixel(32, 12));
            Near(0, 0, first.GetPixel(32, 52));
            Near(255, 128, first.GetPixel(62, 12));
            Near(0, 0, first.GetPixel(62, 52));
        }

        using (var second = Draw(.25f))
            Near(128, 64, second.GetPixel(32, 52));
        using (var between = Draw(.375f))
            Near(192, 96, between.GetPixel(32, 32));
        using (var last = Draw(.99f))
            Near(128, 64, last.GetPixel(32, 32));
        using (var twice = Draw(.5f, s => s with { Loops = 2 }))
            Near(0, 0, twice.GetPixel(32, 52));
        using (var still = Draw(.9f, s => s with { Frames = 1 }))
            Near(0, 0, still.GetPixel(32, 52));
        using (var turned = Draw(.001f, s => s with { Frames = 1, Rotation = 180 }))
        using (var straight = Draw(.001f, s => s with { Frames = 1 }))
            Assert.NotEqual(straight.Bytes, turned.Bytes);
        Assert.Throws<ArgumentException>(() => Draw(0, s => s with { Frames = 5 }));
        Assert.Throws<ArgumentException>(() => Draw(0, s => s with { Picture = 2 }));
    }

    [Fact]
    public void A_color_look_matches_post_processing_and_applies_once()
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
        using var gr = GRContext.CreateGl();

        // A table of 4 tiles that turns every color into its negative.
        using var strip = new SKBitmap(16, 4, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 16; x++)
                strip.SetPixel(x, y, new SKColor((byte)(255 - x % 4 * 85), (byte)(255 - y * 85), (byte)(255 - x / 4 * 85)));
        using var table = strip.Encode(SKEncodedImageFormat.Png, 100);

        // A lit ball, blended smoke and additive light over a sky color, on their own and over each other.
        byte[] Draw(ColorLook3D? look, PostProcessing3D? post = null, bool useTable = false)
        {
            using var world = new World3DGl(gr);
            world.Add(Mesh3D.Sphere(.8f), new(.7f, .35f, .2f));
            world.SetLighting(Vector3.Normalize(new(.4f, .8f, .5f)), Vector3.One, new(.3f), new(.1f), new(.25f, .45f, .7f));
            for (int i = 0; i < 2; i++)
            {
                int emitter = world.AddParticles(new(i - .5f, .4f, 1), new ParticleSystem3D(1, Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 1, 1, 1, i == 0 ? new(.6f, .6f, .65f, .5f) : new(.5f, .25f, .1f, .4f), Additive: i == 1));
                world.SetParticleState(emitter, new(i - .5f, .4f, 1), .5f);
            }

            if (useTable)
                look = look!.Value with { Table = world.AddPicture(table.ToArray()) };
            world.SetColorLook(look);
            world.SetPostProcessing(post);
            var image = world.Render(96, 96, new Camera3D(new(0, 0, 4), Vector3.Zero, 40, .05f, 100), [Matrix4x4.Identity], 1, true, false);
            using var bitmap = new SKBitmap(96, 96, SKColorType.Rgba8888, SKAlphaType.Premul);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        (double Mean, int Most) Off(byte[] a, byte[] b)
        {
            var d = a.Zip(b, (x, y) => Math.Abs(x - y)).ToArray();
            output.WriteLine($"off by {d.Average():0.00}, at most {d.Max()}");
            return (d.Average(), d.Max());
        }

        var balance = new Vector3(1.05f, 1, .9f);
        var look = new ColorLook3D(.4f, 1.15f, 1.25f) { Balance = balance };
        var grade = new PostProcessing3D(Exposure: .4f, Contrast: 1.15f, Saturation: 1.25f) { Balance = balance };
        var plain = Draw(null);
        var looked = Draw(look);
        Assert.True(Off(plain, looked).Mean > 5);
        Assert.Equal(plain, Draw(new ColorLook3D()));
        // Apart where a look past white meets a blend or a smoothed edge: the pass clips after blending.
        var graded = Draw(null, grade);
        Assert.True(Off(looked, graded).Mean < .6);
        Assert.InRange(looked.Zip(graded, (x, y) => Math.Abs(x - y) > 8 ? 1.0 : 0).Average(), 0, .02);
        // With both, and with a finishing pass running for bloom, still once.
        Assert.Equal(looked, Draw(look, grade));
        Assert.True(Off(Draw(look, new PostProcessing3D(Bloom: .3f)), Draw(null, grade with { Bloom = .3f })) is { Most: < 2 });

        var negative = plain.Select((v, i) => i % 4 == 3 ? v : (byte)(255 - v)).ToArray();
        Assert.True(Off(negative, Draw(new ColorLook3D(), new PostProcessing3D(Bloom: .0001f), true)) is { Mean: < .6, Most: < 3 });
        Off(negative, Draw(new ColorLook3D(), null, true));

        Assert.Throws<ArgumentException>(() => Draw(new ColorLook3D(float.NaN)));
        Assert.Throws<ArgumentException>(() => Draw(new ColorLook3D { Table = 3 }));
    }

    [Fact]
    public void One_sky_picture_lights_mirrors_and_shade_and_fades_into_the_next()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(128, 128),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        world.SetLighting(new(.3f, .6f, .7f), Vector3.Zero, new(.2f, .3f, .4f), new(.1f), new(0));
        world.Add(Mesh3D.Sphere(1), Vector3.One, roughness: 1);
        int metal = world.Add(Mesh3D.Sphere(1), Vector3.One, metallic: 1, roughness: .1f);
        world.SetSurface(metal, reflection: 1);
        Matrix4x4[] scene = [Matrix4x4.CreateTranslation(-1.1f, 0, 0), Matrix4x4.CreateTranslation(1.1f, 0, 0)];
        var camera = new Camera3D(new(0, 0, 6), Vector3.Zero, 40, .05f, 100);
        double slowest = 0;
        byte[] Read()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var image = world.Render(256, 128, camera, scene, 1, true, false);
            glFinish();
            slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds);
            using var bitmap = new SKBitmap(256, 128, SKColorType.Rgba8888, SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0));
            return bitmap.Bytes;
        }

        // Every frame until the sky is as set; the most values that jump by over 20 between two frames.
        (byte[] Last, int Jumps, int Frames) Settle(byte[] last)
        {
            int jumps = 0, frames = 0;
            var limit = DateTime.UtcNow.AddSeconds(20);
            while (world.IsSkyBusy)
            {
                Assert.True(DateTime.UtcNow < limit);
                var now = Read();
                jumps = Math.Max(jumps, now.Zip(last, (a, b) => Math.Abs(a - b) > 20 ? 1 : 0).Sum());

                last = now;
                frames++;
                Thread.Sleep(5);
            }

            return (Read(), jumps, frames);
        }

        byte[] File_(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", name));

        Read();
        var none = Read();
        int day = world.AddSky(File_("sky.hdr")), studio = world.AddSky(File_("studio.hdr"));
        world.SetSky(day);
        var (first, _, _) = Settle(none);
        Assert.False(none.SequenceEqual(first));
        // The metal ball has no light of its own: what it shows is the sky.
        int mirror = (64 * 256 + 160) * 4;
        Assert.True(none.AsSpan(mirror, 3).SequenceEqual(new byte[3]) && first[mirror] + first[mirror + 1] + first[mirror + 2] > 30);
        slowest = 0;
        world.SetSky(studio, fadeSeconds: 1);
        var (second, jumps, frames) = Settle(first);
        Assert.False(first.SequenceEqual(second));
        output.WriteLine($"fade: {frames} frames, at most {jumps} values jump in one, slowest frame {slowest:0.0} ms");
        // The glint of the sun in the ball may.
        Assert.True(frames > 20 && jumps < 150, $"{frames} frames, {jumps} of {first.Length} values jump");
        // Not asserted: a busy PC stretches any frame.
        world.SetSky(day, intensity: 1);
        Assert.True(first.SequenceEqual(Settle(second).Last));
        world.SetSky(null);
        Assert.True(none.SequenceEqual(Settle(first).Last));

        Assert.Throws<InvalidDataException>(() => world.AddSky(new byte[100]));
        Assert.Throws<ArgumentException>(() => world.SetSky(3));
        Assert.Throws<ArgumentException>(() => world.SetSky(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.SetSky(day, fadeSeconds: -1));
    }

    [Fact]
    public void Imported_copies_animate_on_their_own_and_take_material_changes()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false,
            StartFocused = false,
            ClientSize = new(128, 128),
            API = ContextAPI.OpenGL,
            APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core,
        });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        world.SetLighting(new(.4f, 1, .4f), new(1), new(.3f), new(.1f), new(.02f));
        var models = world.ImportGlbCopies(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures/dragon.glb")), 2);
        var transforms = new Matrix4x4[world.Count];
        world.InitializeTransforms(transforms);
        var (min, max) = models[0].Bounds;
        var size = (max - min).Length();
        transforms[models[0].Root] = Matrix4x4.CreateTranslation(-size * .4f, 0, 0);
        transforms[models[1].Root] = Matrix4x4.CreateTranslation(size * .4f, 0, 0);
        var middle = (min + max) / 2;
        var camera = new Camera3D(middle + new Vector3(0, 0, size * 1.6f), middle, 50, .05f, 100);

        // The left half shows the first copy, the right half the second.
        (byte[] Left, byte[] Right) Read()
        {
            var image = world.Render(256, 128, camera, transforms, 1, true, false);
            byte[] Half(int x)
            {
                using var bitmap = new SKBitmap(128, 128, SKColorType.Rgba8888, SKAlphaType.Opaque);
                Assert.True(image.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, x, 0));
                return bitmap.Bytes;
            }

            return (Half(0), Half(128));
        }

        Read();
        var rest = Read();
        Assert.True(models[0].Clips.Count > 4 && models[0].Clips.All(c => c.Seconds > 0));
        var player = models[0].Animator!;
        var idle = player.Clip("CharacterArmature|Flying_Idle")!.Value;
        Assert.Null(player.Clip("nothing"));
        Assert.Null(player.Playing);

        player.SetCrossfade(0);
        player.Play(idle);
        world.AdvanceAnimations(.3f);
        var flying = Read();
        Assert.Equal((idle, .3f), player.Playing);
        Assert.True(player.IsPlaying);
        Assert.False(rest.Left.SequenceEqual(flying.Left));
        Assert.True(rest.Right.SequenceEqual(flying.Right));
        Assert.True(flying.Left.SequenceEqual(Read().Left), "the pose holds without AdvanceAnimations");

        // The same clip at the same time looks the same in the frame after a jump, paused too.
        player.SetTime(1);
        Assert.False(flying.Left.SequenceEqual(Read().Left));
        player.IsPlaying = false;
        player.SetTime(.3f);
        world.AdvanceAnimations(5);
        Assert.True(flying.Left.SequenceEqual(Read().Left));

        player.IsPlaying = true;
        player.Speed = 2;
        Assert.Equal(2, player.Speed);
        player.PlayOnce(0);
        world.AdvanceAnimations(100);
        Assert.Equal(0, player.TakeEnded());
        Assert.Null(player.TakeEnded());
        player.Stop();
        Assert.True(rest.Left.SequenceEqual(Read().Left), "stopped: Transforms place the nodes again");

        // Both copies share the paint; null keeps what is not named.
        var part = models[0].Parts.First(p => p.MaterialId != null);
        Assert.Equal(part.MaterialId, models[1].Parts[part.Index - models[0].Parts[0].Index].MaterialId);
        foreach (var p in models[0].Parts.Where(p => p.MaterialId != null))
            world.SetMaterial(p.Index, new Vector4(0, 0, 1, 1));

        var painted = Read();
        Assert.False(rest.Left.SequenceEqual(painted.Left));
        Assert.False(rest.Right.SequenceEqual(painted.Right));

        // A detached part stays where it was.
        var child = models[1].Parts[0].Index;
        var place = world.WorldTransform(child);
        transforms[child] = world.Detach(child);
        Assert.Equal(place, transforms[child]);
        Read();
        Assert.Equal(place, world.WorldTransform(child));

        Assert.Throws<ArgumentOutOfRangeException>(() => player.Play(models[0].Clips.Count));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetTime(float.NaN));
        Assert.Throws<ArgumentException>(() => world.SetMaterial(models[0].Root, Vector4.One));
        Assert.Throws<InvalidDataException>(() => world.ImportGlb("glTF not a model"u8));
    }

    [Fact]
    public void World_draws_instanced_bezel_and_survives_resize()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(512,512),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        var camera = new Camera3D(new Vector3(.3f,1.8f,2.2f),Vector3.Zero,45,.05f,100);
        Assert.Equal(0,world.Add(Mesh3D.Cylinder(.94f,.08f),new(.02f,.045f,.08f),metallic:.32f,coat:.9f));
        Assert.Equal(1,world.Add(Mesh3D.Cuboid(.04f,.09f,.16f),new(.95f,.64f,.32f),12,.7f,.24f));
        Assert.Equal(13,world.Add(Mesh3D.Cuboid(.05f,.05f,.72f),new(.95f,.07f,.01f)));
        Matrix4x4[] transforms = new Matrix4x4[14];
        transforms[0]=Matrix4x4.Identity;
        for (int i=0;i<12;i++) transforms[i+1]=Matrix4x4.CreateTranslation(0,.06f,.8f)*Matrix4x4.CreateRotationY(i*MathF.PI/6);
        transforms[13]=Matrix4x4.CreateTranslation(0,.13f,.34f);
        byte[] Read(int size)
        {
            var image = world.Render(size,size,camera,transforms);
            Assert.True(image.IsTextureBacked);
            using var bitmap = new SKBitmap(size,size,SKColorType.Rgba8888,SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return bitmap.Bytes;
        }
        var first=Read(256);
        Assert.True(first.Distinct().Count()>10);
        transforms[13]*=Matrix4x4.CreateRotationY(1.5f);
        Assert.False(first.SequenceEqual(Read(256)));
        Assert.Equal(128*128*4,Read(128).Length);
        transforms[13]=Matrix4x4.CreateTranslation(0,.13f,.34f);
        Assert.True(first.SequenceEqual(Read(256)));
        Assert.Throws<ArgumentException>(()=>world.Render(256,256,camera,transforms.AsSpan(0,2)));
        if (Environment.GetEnvironmentVariable("WORLD3D_TIMINGS") is {Length:>0} file)
        {
            const int n = 300;
            var times = new double[n];
            void Frame(int i)
            {
                transforms[13] = Matrix4x4.CreateTranslation(0,.13f,.34f)*Matrix4x4.CreateRotationY(.01f*i);
                world.Render(1280,720,camera,transforms,i/60f,false);
            }
            for(int i=0;i<60;i++) Frame(i);
            glFinish();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<n;i++)
            {
                var t = System.Diagnostics.Stopwatch.GetTimestamp();
                Frame(i);
                times[i] = System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds;
            }
            glFinish();
            long bytes = GC.GetAllocatedBytesForCurrentThread()-before;
            var total = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Array.Sort(times);
            File.WriteAllText(file,FormattableString.Invariant($"14 objects 1280x720 no MSAA, {n} frames, {total/n:F4} ms/frame incl final GPU drain, submission median {times[n/2]:F2} us, p95 {times[n*95/100]:F2} us, managed allocations {bytes} B total"));
        }
        int floor = world.Add(Mesh3D.Cuboid(8,.1f,8),new(.25f),roughness:.16f,reflection:.9f);
        Assert.Throws<ArgumentException>(() => world.SetWetness(floor,.8f));
        var texture = Texture3D.Decode(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"fixtures","leather.jpg")));
        world.SetMap(floor,World3DGl.Map.Wear,texture);
        world.SetWetness(floor,.85f);
        world.SetReceiver(floor,true);
        world.SetReceiver(0,false,.8f);
        world.SetLighting(new(.4f,1,.4f),Vector3.One,new(.52f),new(.2f),new(.1f),512,6,
            density:.025f,shaftStrength:.25f,shaftSamples:3);
        world.SetPlane([0,1,13],-.25f);
        world.SetProbe([1,2,3,13],Vector3.Zero,6,64,2);
        Assert.Throws<ArgumentException>(()=>world.SetPlane([1000]));
        Matrix4x4[] scene = [..transforms, Matrix4x4.CreateTranslation(0,-.3f,0)];
        world.Render(480,320,camera,scene,screenReflections:true);
        var stats = world.Stats;
        world.SetShutter(.012f,true);
        world.SetObjectMotion(13);
        world.SetPostProcessing(new PostProcessing3D(Bloom:.35f,Threshold:.7f,FocusDistance:2.55f,FocusRange:.25f,BlurPixels:4));
        world.SetVolumetricFog(new VolumetricFog3D(Density:.04f,Start:0,Distance:8,Scale:2,Divisor:3));
        var timer=System.Diagnostics.Stopwatch.StartNew();
        WorldShaderWarmup progress;
        do {
            progress=world.PollShaderWarmup(screenReflections:true);
            Assert.True(timer.Elapsed.TotalSeconds<30,progress.ToString());
            if(!progress.Complete) Thread.Sleep(1);
        } while(!progress.Complete);
        Assert.Equal(progress.Total,progress.Ready);
        for(int i=0;i<3;i++)
        {
            scene[13]=transforms[13]*Matrix4x4.CreateRotationY(i*.08f);
            Assert.True(world.Render(480,320,camera,scene,i/60f,true,true).IsTextureBacked);
        }
        Assert.Equal(WorldFeatures3D.None, world.DisabledFeatures);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.DisabledFeatures = (WorldFeatures3D)(1u << 31));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.MirrorY = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.SetReflected(1000));
        Assert.Equal(3, world.MirrorDivisor);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.MirrorDivisor = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.MirrorDivisor = 256);
        Assert.Equal(new ScreenReflections3D(24, 25, .35f), world.ScreenReflectionSettings);
        Assert.Throws<ArgumentOutOfRangeException>(() => world.ScreenReflectionSettings = new(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => world.ScreenReflectionSettings = new(8, float.NaN));
        world.ScreenReflectionSettings = new(8, 12);
        world.MirrorDivisor = 10;
        world.MirrorY = -.25f;
        world.SetReflected(0);
        foreach (var mask in new[] { WorldFeatures3D.None, WorldFeatures3D.SeaMirror, (WorldFeatures3D)262143, WorldFeatures3D.Planar, WorldFeatures3D.Probes, WorldFeatures3D.Ssr,
            WorldFeatures3D.All, WorldFeatures3D.None })
        {
            world.DisabledFeatures = mask;
            world.Render(480,320,camera,scene,screenReflections:true);
            var result = world.Stats;
            Assert.Equal(-.25f, world.MirrorY);
            Assert.Equal(!mask.HasFlag(WorldFeatures3D.SeaMirror), world.MirrorBatches > 0);
            Assert.Equal(!mask.HasFlag(WorldFeatures3D.Ssr), result.ScreenBatches > 0);
            Assert.Equal((mask & (WorldFeatures3D.Planar | WorldFeatures3D.Ssr)) == 0, result.PlanarBatches > 0);
            Assert.Equal(!mask.HasFlag(WorldFeatures3D.Probes), result.ProbeFaces > 0);
        }
        // A still sun over still casters keeps last frame's shadow map; a moved caster redraws it.
        world.Render(480,320,camera,scene,screenReflections:true);
        world.Render(480,320,camera,scene,screenReflections:true);
        Assert.Equal(0UL, world.Stats.ShadowBatches);
        for (int i = 0; i < scene.Length; i++) scene[i] *= Matrix4x4.CreateTranslation(.01f, 0, 0);
        world.Render(480,320,camera,scene,screenReflections:true);
        Assert.True(world.Stats.ShadowBatches > 0);
        world.MirrorY = null;
        world.ResetMotionHistory();
        world.SetShutter(0);
        world.SetObjectMotion(13,false);
        world.SetPostProcessing(null);
        world.SetVolumetricFog(null);
        Assert.True(stats.ShadowBatches>0 && stats.PlanarBatches>0 && stats.ScreenBatches>0,stats.ToString());
        Assert.True(stats.ProbeFaces>0 && stats.ProbeBatches>0,stats.ToString());
        world.SetMap(floor,World3DGl.Map.Wear,texture);
        world.SetWetness(floor,0);
        world.SetPlane([]);
        world.SetProbe([],Vector3.Zero,0);
        world.Render(480,320,camera,scene,screenReflections:true);
        Assert.Equal(0UL,world.Stats.PlanarBatches);
        Assert.Equal(0UL,world.Stats.ProbeFaces);
        for(int i=1;i<scene.Length;i++) world.SetVisible(i,false);
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetVisible(scene.Length,false));
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.SetDistantLod(0,0,3,4));
        Assert.Throws<ArgumentException>(()=>world.SetDistantLod(0,1,4,3));
        world.SetDistantLod(0,1,3.2f,4);
        ulong Dial(float distance)
        {
            var view=new Camera3D(new(0,.6f*distance,.8f*distance),Vector3.Zero,45,.05f,100);
            world.Render(256,256,view,scene);
            Assert.Equal(1UL,world.Stats.Visible);
            return world.Stats.Triangles;
        }
        ulong full=Dial(2.8f);
        Assert.True(full>12);
        Assert.Equal(full,Dial(3.6f));
        Assert.Equal(12UL,Dial(4.4f));
        Assert.Equal(12UL,Dial(3.6f));
        Assert.Equal(full,Dial(2.8f));
        world.ClearDistantLod(0);
        Assert.Equal(full,Dial(4.4f));
        world.Dispose();
        Assert.Throws<ObjectDisposedException>(()=>world.Render(256,256,camera,transforms));
    }
    [Fact]
    public void Ortho_height_keeps_size_at_any_distance()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(256,256),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        world.SetLighting(Vector3.UnitZ,new(3),new(1),new(1),Vector3.Zero);
        world.Add(Mesh3D.Cuboid(1,1,.1f),new(1));
        var camera = new Camera3D(new Vector3(0,0,10),Vector3.Zero,45,.05f,100);

        // Lit pixels across the middle line, 256 wide.
        int Width(float z)
        {
            var image = world.Render(256,256,camera,[Matrix4x4.CreateTranslation(0,0,z)],msaa:false);
            using var bitmap = new SKBitmap(256,256,SKColorType.Rgba8888,SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return Enumerable.Range(0,256).Count(x=>bitmap.GetPixel(x,128).Red > 60);
        }

        var near = Width(5);
        Assert.True(near > Width(-20) * 2);
        world.OrthoHeight = 4;
        Assert.InRange(Width(5),63,65);
        Assert.InRange(Width(-20),63,65);
        world.OrthoHeight = null;
        Assert.Equal(near,Width(5));
        Assert.Throws<ArgumentOutOfRangeException>(()=>world.OrthoHeight = 0);
    }

    [Fact]
    public void World_groups_ribbons_and_local_environment()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible = false, StartFocused = false, ClientSize = new(256,256),
            API = ContextAPI.OpenGL, APIVersion = new Version(3,3), Profile = ContextProfile.Core });
        window.MakeCurrent();
        using var gr = GRContext.CreateGl();
        using var world = new World3DGl(gr);
        var camera = new Camera3D(new Vector3(0,2.5f,4),Vector3.Zero,45,.05f,100);
        int floor = world.Add(Mesh3D.Cuboid(6,.1f,6),new(.3f),metallic:1,roughness:.1f);
        world.SetSurface(floor,reflection:1);
        int group = world.AddGroup();
        int box = world.Add(Mesh3D.Cuboid(.5f,.5f,.5f),new(.9f,.2f,.1f));
        world.SetParent(box,group);
        int trail = world.AddRibbon(16,new(.1f,.6f,1));
        Assert.Equal((0,1,2,3),(floor,group,box,trail));
        var transforms = new[] { Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.CreateTranslation(0,.3f,0), Matrix4x4.Identity };
        byte[] Read()
        {
            var image = world.Render(128,128,camera,transforms,msaa:false);
            using var bitmap = new SKBitmap(128,128,SKColorType.Rgba8888,SKAlphaType.Opaque);
            Assert.True(image.ReadPixels(bitmap.Info,bitmap.GetPixels(),bitmap.RowBytes,0,0));
            return bitmap.Bytes;
        }
        var plain = Read();
        Assert.Equal(2UL, world.Stats.Visible);

        // Group moves and hides its children.
        transforms[1] = Matrix4x4.CreateTranslation(1,0,0);
        Assert.False(plain.SequenceEqual(Read()));
        world.SetVisible(group,false);
        Read();
        Assert.Equal(1UL, world.Stats.Visible);
        world.SetVisible(group,true);
        transforms[1] = Matrix4x4.Identity;
        Assert.True(plain.SequenceEqual(Read()));

        // Ribbon: 4 distinct points = 3 segments = 6 triangles; empty hides it again.
        world.UpdateRibbon(trail,[new(-1,.1f,1),new(-.5f,.1f,.5f),new(0,.1f,0),new(.5f,.1f,-.5f)],Vector3.UnitY,.05f,.3f);
        var lined = Read();
        Assert.Equal(3UL, world.Stats.Visible);
        Assert.False(plain.SequenceEqual(lined));
        Assert.Throws<ArgumentException>(()=>world.UpdateRibbon(box,[Vector3.Zero,Vector3.One],Vector3.UnitY,1,1));
        Assert.Throws<ArgumentException>(()=>world.UpdateRibbon(trail,[Vector3.Zero,Vector3.One],Vector3.Zero,1,1));
        world.UpdateRibbon(trail,[],Vector3.UnitY,1,1);
        Assert.True(plain.SequenceEqual(Read()));

        // Local zone with a bright strip changes the polished floor; null restores the original look.
        var zone = new LocalEnvironment3D(Vector3.Zero,new(4,3,4),1,new(.02f),new(.3f),
            new ReflectedStrip3D(new(0,2.5f,0),new(2,0,0),new(0,0,.3f),new(6)));
        world.SetLocalEnvironment(zone);
        Assert.False(plain.SequenceEqual(Read()));
        Assert.Throws<ArgumentException>(()=>world.SetLocalEnvironment(zone with { Fade = 5 }));
        Assert.Throws<ArgumentException>(()=>world.SetLocalEnvironment(zone with {
            Strip1 = new ReflectedStrip3D(Vector3.Zero,Vector3.UnitX,Vector3.UnitX,Vector3.One) }));
        world.SetLocalEnvironment(null);
        Assert.True(plain.SequenceEqual(Read()));
    }
}
#endif
