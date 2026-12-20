using DrawnUi.Add3d;
using SkiaSharp;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;

static class Program
{
    const int Width = 1280, Height = 720, Warm = 180, Frames = 1200;
    [DllImport("__Internal")] static extern nuint dui_bench_begin(nint device, nint queue);
    [DllImport("__Internal")] static extern nint dui_bench_draw(uint frame, int width, int height, byte reset);
    [DllImport("__Internal")] static extern double dui_bench_wait(nuint samples);
    [DllImport("__Internal")] static extern void dui_bench_end();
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
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            bool native = Environment.GetEnvironmentVariable("BENCH_MODE") == "rust";
            Run(gr, device, queue, native, "first");
            Run(gr, device, queue, native, "reload");
        }
        finally
        {
            Release(queue, sel_registerName("release"));
            Release(device, sel_registerName("release"));
            objc_autoreleasePoolPop(pool);
        }
    }

    static void Build(World3DGl w)
    {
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
    }
    static void Run(GRContext gr, nint device, nint queue, bool native, string phase)
    {
        var start = Stopwatch.GetTimestamp();
        using var world = native ? null : new World3DGl(gr, device, queue);
        var camera = new Camera3D(new(.3f,1.8f,2.2f), Vector3.Zero, 45, .05f, 100);
        Matrix4x4[] pose = [Matrix4x4.Identity, Matrix4x4.Identity];
        if (native)
        {
            if (dui_bench_begin(device, queue) != 10) throw new Exception("Rust warmup failed");
        }
        else
        {
            Build(world);
            var warm = world.PollShaderWarmup(Width, Height, camera, pose, 0, true, true);
            if (!warm.Complete || warm.Ready != 10) throw new Exception($"Warmup {warm}");
        }
        double setup = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        double[] wall = new double[Frames], cpu = new double[Frames], gpu = new double[Frames];
        for (int i = 0; i <= Warm + Frames + 1; ++i)
        {
            bool reset = i == Warm + Frames + 1;
            if (reset && !native)
            {
                world.ResetMotionHistory();
                world.SetShutter(0);
                world.SetObjectMotion(1, false);
                world.SetPostProcessing(null);
                world.SetVolumetricFog(null);
                world.SetPlane([]);
                world.SetProbe([], Vector3.Zero, 0);
            }
            int frame = reset ? i - 1 : i;
            using var pool = new Foundation.NSAutoreleasePool();
            long tick = Stopwatch.GetTimestamp();
            SKImage image = null;
            nint texture = 0;
            if (native)
            {
                texture = dui_bench_draw((uint)frame, Width, Height, (byte)(reset ? 1 : 0));
                if (texture == 0) throw new Exception("No Metal texture");
            }
            else
            {
                pose[1] = Matrix4x4.CreateTranslation(0,.20f,.34f) * Matrix4x4.CreateRotationY(frame*.022f);
                image = world.Render(Width, Height, camera, pose, frame/60f, true, !reset);
            }
            long submit = Stopwatch.GetTimestamp();
            double duration = dui_bench_wait(4);
            long done = Stopwatch.GetTimestamp();
            if (!(duration > 0)) throw new Exception("Expected a completed 4x MSAA frame and GPU timestamps.");
            if (i == 0) Console.WriteLine($"{phase} setup={setup:F3} first={Stopwatch.GetElapsedTime(start,done).TotalMilliseconds:F3}");
            int k = i - Warm;
            if (k < 0) continue;
            if (k < Frames)
            {
                cpu[k] = Stopwatch.GetElapsedTime(tick, submit).TotalMilliseconds;
                gpu[k] = duration;
                wall[k] = Stopwatch.GetElapsedTime(tick, done).TotalMilliseconds;
                continue;
            }
            using var backend = native ? new GRBackendTexture(Width,Height,false,new GRMtlTextureInfo(texture)) : null;
            using var borrowed = native ? SKImage.FromTexture(gr,backend,GRSurfaceOrigin.BottomLeft,SKColorType.Rgba8888,SKAlphaType.Opaque) : null;
            using var pixels = (borrowed ?? image).ToRasterImage();
            using var png = pixels.Encode(SKEncodedImageFormat.Png, 100);
            string folder = Environment.GetEnvironmentVariable("BENCH_OUTPUT") ?? Path.GetTempPath();
            File.WriteAllBytes(Path.Combine(folder,$"{phase}-{(reset ? "reset" : "combined")}.png"),png.ToArray());
            if (!native) Console.WriteLine(world.Stats);
        }
        if (native) dui_bench_end();
        static string Report(double[] a)
        {
            Array.Sort(a);
            return $"{(a[Frames/2-1]+a[Frames/2])/2:F4}/{a[Frames*95/100-1]:F4}";
        }
        Console.WriteLine($"{phase} wall={Report(wall)} cpu={Report(cpu)} gpu={Report(gpu)}");
    }
}
