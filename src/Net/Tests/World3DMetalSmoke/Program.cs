using System.Numerics;
using System.Runtime.InteropServices;

namespace Isles;

// Offscreen macOS host for the real Isles Build and Frame callbacks.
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
            CheckLod(gr, device, queue);
            using var page = new IslesPage();
            page.view.MetalBackend = backend;
            page.RunFrames(gr, args.FirstOrDefault() ?? Path.GetTempPath());
        }
        finally
        {
            Release(queue, sel_registerName("release"));
            Release(device, sel_registerName("release"));
            objc_autoreleasePoolPop(pool);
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
            var warm = world.PollShaderWarmup(256, 256, camera, poses, 0, msaa, false);
            if (!warm.Complete || warm.Ready != warm.Total || warm.Total == 0)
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

    void RunFrames(GRContext gr, string folder)
    {
        Directory.CreateDirectory(folder);
        var preparation = view.WarmUpAsync();
        long nanos = 0;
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
}
