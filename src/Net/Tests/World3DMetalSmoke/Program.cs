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
