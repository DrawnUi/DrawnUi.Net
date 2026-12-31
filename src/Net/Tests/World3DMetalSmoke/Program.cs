using System.Numerics;
using System.Runtime.InteropServices;

#if WORLD3D_PACKAGE_TEST
using DrawnUi.Add3d;
using SkiaSharp;
#endif

namespace Isles;

// Offscreen macOS Metal checks. The source build also runs the Isles Build and Frame callbacks.
public sealed partial class IslesPage
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    static extern nint MTLCreateSystemDefaultDevice();
    [DllImport(ObjC)] static extern nint objc_msgSend(nint obj, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void Release(nint obj, nint selector);
    [DllImport(ObjC)] static extern nint sel_registerName(string name);
    [DllImport(ObjC)] static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] static extern void objc_autoreleasePoolPop(nint pool);

    public static void Main(string[] args)
    {
        var pool = objc_autoreleasePoolPush();
        var device = MTLCreateSystemDefaultDevice();
        var queue = objc_msgSend(device, sel_registerName("newCommandQueue"));
        try
        {
            if (queue == 0) throw new InvalidOperationException("No Metal queue.");
            using var backend = new GRMtlBackendContext { DeviceHandle = device, QueueHandle = queue };
            using var gr = GRContext.CreateMetal(backend) ?? throw new InvalidOperationException("No Skia Metal context.");
            bool windowed = args.Contains("--window");
            CheckVisibility(gr, device, queue, windowed);
            if (windowed) return;
            CheckLod(gr, device, queue);
            CheckCombined(gr, device, queue, args.FirstOrDefault());
#if !WORLD3D_PACKAGE_TEST
            using var page = new IslesPage();
            page.view.MetalBackend = backend;
            page.RunFrames(gr, args.FirstOrDefault() ?? Path.GetTempPath());
#endif
        }
        finally
        {
            Release(queue, sel_registerName("release"));
            Release(device, sel_registerName("release"));
            objc_autoreleasePoolPop(pool);
        }
    }

    // Two equal screen-size cubes at depths 3 and 9. Only the far cube should disappear.
    static void CheckVisibility(GRContext gr, nint device, nint queue, bool windowed)
    {
        using var world = new World3DGl(gr, device, queue);
        var camera = new Camera3D(Vector3.Zero, -Vector3.UnitZ, 50, .05f, 100);
        world.Add(Mesh3D.Cuboid(.6f,.6f,.6f), new(.05f,.75f,.35f));
        world.Add(Mesh3D.Cuboid(1.8f,1.8f,1.8f), new(.95f,.16f,.03f));
        world.SetLighting(new(-1,.8f,1), new(3f), new(.3f), new(.2f), new(.03f,.05f,.10f));
        Matrix4x4[] poses = [Matrix4x4.CreateTranslation(-.34f,0,-3), Matrix4x4.CreateTranslation(1.02f,0,-9)];
        int last = -1;
        SKImage Draw(int step, int width, int height)
        {
            world.VisibilityDistance = step == 1 ? 5f : null;
            var image = world.Render(width, height, camera, poses);
            var stats = world.Stats;
            ulong expected = step == 1 ? 1UL : 2UL;
            if (!image.IsTextureBacked || camera.Far != 100 || stats.Visible != expected ||
                stats.Batches != expected || stats.Triangles != 12 * expected)
                throw new InvalidOperationException($"Visibility step {step} far={camera.Far} {stats}");
            if (last != step)
                Console.WriteLine($"Visibility step {step} far={camera.Far} {width}x{height} {stats}");
            last = step;
            return image;
        }

        if (windowed)
        {
            using var host = new MetalWindow(device);
            var timer = new System.Diagnostics.Stopwatch();
            int phase = 0;
            host.Run(gr, queue, (width, height) =>
            {
                if (timer.Elapsed.TotalSeconds >= 4)
                {
                    phase++;
                    timer.Reset();
                }
                if (phase == 3) return null;
                var image = Draw(phase, width, height);
                timer.Start();
                return image;
            });
            if (last != 2) throw new InvalidOperationException("Window closed before reset.");
            return;
        }

        SKColor far = default;
        for (int step = 0; step < 3; step++)
        {
            using var raster = Draw(step, 640, 400).ToRasterImage();
            using var pixels = raster.PeekPixels();
            var bg = pixels.GetPixelColor(0, 0);
            var right = pixels.GetPixelColor(369, 200);
            if (step == 0) far = right;
            if (far == bg || pixels.GetPixelColor(271, 200) == bg || right != (step == 1 ? bg : far))
                throw new InvalidOperationException($"Unexpected visibility pixels at step {step}.");
        }
    }

    // World3DSmoke combined scene. Read back each result to exercise GPU completion,
    // then disable the passes and check that no stale captures remain active.
    static void CheckCombined(GRContext gr, nint device, nint queue, string capturePath)
    {
        using var w = new World3DGl(gr, device, queue);
        w.Add(Mesh3D.Cylinder(.94f, .1f), new(.46f,.49f,.52f), metallic:.94f, roughness:.08f, coat:.9f, reflection:1);
        w.Add(Mesh3D.Cuboid(.05f,.09f,.72f), new(.95f,.07f,.01f));
        w.SetLighting(new(-1,.8f,.1f), new(3f), new(.22f), new(.09f), new(.1f,.21f,.35f), 512, 3);
        w.SetSurface(0, reflection:1);
        w.SetReceiver(0, true, .8f);
        w.SetProbe([1], new(0,.05f,.52f), 2, 64, 2);
        w.SetPlane([1], .05f, 2);
        w.SetObjectMotion(1);
        w.SetShutter(.012f);
        w.SetPostProcessing(new PostProcessing3D(Bloom:.35f, Threshold:.7f, FocusDistance:2.55f, FocusRange:.25f, BlurPixels:4));
        w.SetVolumetricFog(new VolumetricFog3D(Density:.04f, Start:0, Distance:8, Scale:2, Divisor:3));
        var camera = new Camera3D(new(.3f,1.8f,2.2f), Vector3.Zero, 45, .05f, 100);
        Matrix4x4[] poses = [Matrix4x4.Identity, Matrix4x4.CreateTranslation(0,.2f,.34f)];
        foreach (bool msaa in new[] { true, false })
        {
            var warm = Prepare(() => w.PollShaderWarmup(480, 320, camera, poses, 0, msaa, true));
            if (warm.Ready != warm.Total || warm.Total == 0)
                throw new InvalidOperationException($"Incomplete combined warmup {warm}");
            ulong faces = 0, probes = 0;
            for (int frame = 0; frame < 6; frame++)
            {
                poses[1] = Matrix4x4.CreateTranslation(0,.2f,.34f) * Matrix4x4.CreateRotationY(frame * .022f);
                var image = w.Render(480, 320, camera, poses, frame / 60f, msaa, true);
                using var raster = image.ToRasterImage();
#if WORLD3D_PACKAGE_TEST
                if (frame == 0 && msaa && capturePath != null)
                {
                    using var png = raster.Encode(SKEncodedImageFormat.Png, 100);
                    File.WriteAllBytes(capturePath, png.ToArray());
                }
#endif
                using var pixels = raster.PeekPixels();
                var stats = w.Stats;
                if (frame == 0) Console.WriteLine($"Combined MSAA {msaa} {warm} {stats}");
                if (!image.IsTextureBacked || pixels.GetPixelColor(0,0) == pixels.GetPixelColor(240,180) ||
                    stats.ShadowBatches == 0 || stats.PlanarBatches == 0 || stats.ScreenBatches == 0)
                    throw new InvalidOperationException($"Missing Metal passes or empty frame {stats}");
                faces += stats.ProbeFaces;
                probes += stats.ProbeBatches;
            }
            if (faces < 6 || probes == 0) throw new InvalidOperationException("Missing cubemap draws.");
        }
        w.ResetMotionHistory();
        w.SetShutter(0);
        w.SetObjectMotion(1, false);
        w.SetPostProcessing(null);
        w.SetVolumetricFog(null);
        w.SetPlane([]);
        w.SetProbe([], Vector3.Zero, 0);
        w.Render(480, 320, camera, poses);
        if (w.Stats is not { PlanarBatches: 0, ProbeFaces: 0, ScreenBatches: 0 })
            throw new InvalidOperationException($"Unexpected passes after reset {w.Stats}");
    }

    /// <summary>Metal compiles the shaders side by side, in the background: asks until all of them are there.</summary>
    static WorldShaderWarmup Prepare(Func<WorldShaderWarmup> poll)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var state = poll();
            if (state.Complete)
                return state;
            if (clock.Elapsed.TotalSeconds > 60)
                throw new TimeoutException($"Metal shaders are not ready after 60 s: {state}");
            Thread.Sleep(5);
        }
    }

    static void CheckLod(GRContext gr, nint device, nint queue)
    {
        using var world = new World3DGl(gr, device, queue);
        int model = world.Add(Mesh3D.Cylinder(.94f, .08f), new(.02f, .045f, .08f));
        int template = world.Add(Mesh3D.Cuboid(1, .1f, 1), new(.95f, .64f, .32f));
        world.SetVisible(template, false);
        world.SetDistantLod(model, template, 3.2f, 4);
        Matrix4x4[] poses = [Matrix4x4.Identity, Matrix4x4.Identity];
        ulong Draw(float distance, bool msaa)
        {
            var camera = new Camera3D(new(0, .6f * distance, .8f * distance), Vector3.Zero, 45, .05f, 100);
            var warm = Prepare(() => world.PollShaderWarmup(256, 256, camera, poses, 0, msaa, false));
            if (warm.Ready != warm.Total || warm.Total == 0)
                throw new InvalidOperationException($"Incomplete Metal warmup {warm}");
            var image = world.Render(256, 256, camera, poses, msaa: msaa);
            var stats = world.Stats;
            if (!image.IsTextureBacked || stats.Visible != 1)
                throw new InvalidOperationException("Expected one visible GPU mesh.");
            Console.WriteLine($"Distance {distance} MSAA {msaa} {warm} triangles {stats.Triangles}");
            return stats.Triangles;
        }

        ulong full = Draw(2.8f, true);
        if (full <= 12 || Draw(3.6f, true) != full || Draw(4.4f, true) != 12 ||
            Draw(3.6f, false) != 12 || Draw(2.8f, false) != full)
            throw new InvalidOperationException("Unexpected LOD transition.");
        world.ClearDistantLod(model);
        if (Draw(4.4f, false) != full)
            throw new InvalidOperationException("LOD remained active after clear.");
    }

#if !WORLD3D_PACKAGE_TEST
    void RunFrames(GRContext gr, string folder)
    {
        Directory.CreateDirectory(folder);
        var preparation = view.WarmUpAsync();
        long nanos = 0;
        view.Msaa = true;
        Prepare(() =>
        {
            view.RenderWorld(gr, 960, 540, nanos);
            return preparation.IsCompleted ? preparation.GetAwaiter().GetResult() : default;
        });

        foreach (int width in new[] { 960, 960, 800 })
        {
            Advance(1f / 60);
            view.Msaa = width == 960;
            var image = view.RenderWorld(gr, width, width * 9 / 16, nanos += 16_666_667)
                ?? throw new InvalidOperationException("No World3D image.");
            if (!preparation.IsCompletedSuccessfully || !preparation.Result.Complete)
                throw new InvalidOperationException("Metal shaders did not finish preparing.");
            var stats = view.World.Stats;
            if (!image.IsTextureBacked || stats.Visible == 0 || stats.ShadowBatches == 0 || stats.Triangles == 0)
                throw new InvalidOperationException("Expected a GPU scene with shadows.");
            using var raster = image.ToRasterImage();
            using var pixels = raster.PeekPixels();
            if (pixels.GetPixelColor(1, 1) == pixels.GetPixelColor(image.Width / 2, 3 * image.Height / 4))
                throw new InvalidOperationException("Empty frame.");
            using var png = raster.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(folder, $"isles-{width}.png"), png.ToArray());
            Console.WriteLine($"{image.Width}x{image.Height} {preparation.Result} {stats}");
        }
    }
#endif
}
