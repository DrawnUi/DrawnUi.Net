#nullable enable
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Isles;

// Minimal AppKit host for plain net10.0/osx-arm64. All calls run on the main thread.
// The drawable and Skia surface live for one frame. The device and queue belong to the caller.
internal sealed class MetalWindow : IDisposable
{
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern nint objc_getClass(string name);
    [DllImport(ObjC)] static extern nint sel_registerName(string name);
    [DllImport(ObjC)] static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] static extern void objc_autoreleasePoolPop(nint pool);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern void Invoke(nint obj, nint sel);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern nint StringValue(nint obj, nint sel, string value);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern nint Get(nint obj, nint sel);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern void Send(nint obj, nint sel, nint value);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern nint Init(nint obj, nint sel, Rect rect, nuint style, nuint backing, byte defer);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern void SetSize(nint obj, nint sel, Size size);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern double Scale(nint obj, nint sel);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern nint Next(nint app, nint sel, nuint mask, nint date, nint mode, byte dequeue);
    [DllImport(ObjC, EntryPoint="objc_msgSend")] static extern byte Visible(nint obj, nint sel);
    [StructLayout(LayoutKind.Sequential)] readonly record struct Rect(double X, double Y, double Width, double Height);
    [StructLayout(LayoutKind.Sequential)] readonly record struct Size(double Width, double Height);
    static nint Sel(string name) => sel_registerName(name);
    static nint Call(nint obj, string name) => Get(obj, Sel(name));
    readonly nint app, window, layer, mode, past;
    const int Width = 640, Height = 400;

    internal MetalWindow(nint device)
    {
        if (!OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("This host requires Apple silicon macOS.");
        var kit = NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        mode = Marshal.ReadIntPtr(NativeLibrary.GetExport(kit, "NSDefaultRunLoopMode"));
        past = Call(objc_getClass("NSDate"), "distantPast");
        app = Call(objc_getClass("NSApplication"), "sharedApplication");
        Send(app, Sel("setActivationPolicy:"), 0);
        Invoke(app, Sel("finishLaunching"));
        layer = Call(objc_getClass("CAMetalLayer"), "layer");
        if (layer == 0) throw new InvalidOperationException("CAMetalLayer unavailable.");
        Send(layer, Sel("setDevice:"), device);
        Send(layer, Sel("setFramebufferOnly:"), 0);
        window = Init(Call(objc_getClass("NSWindow"), "alloc"),
            Sel("initWithContentRect:styleMask:backing:defer:"), new Rect(0,0,Width,Height), 3, 2, 0);
        if (window == 0) throw new InvalidOperationException("NSWindow creation failed.");
        Send(window, Sel("setReleasedWhenClosed:"), 0);
        var title = StringValue(objc_getClass("NSString"), Sel("stringWithUTF8String:"), "World3D Metal | Visibility distance");
        Send(window, Sel("setTitle:"), title);
        var view = Call(window, "contentView");
        Send(view, Sel("setLayer:"), layer);
        Send(view, Sel("setWantsLayer:"), 1);
        Invoke(window, Sel("center"));
        Send(window, Sel("makeKeyAndOrderFront:"), 0);
        Send(app, Sel("activateIgnoringOtherApps:"), 1);
    }

    internal void Run(GRContext gr, nint queue, Func<int, int, SKImage?> draw)
    {
        double previousScale = 0;
        while (true)
        {
            var pool = objc_autoreleasePoolPush();
            try
            {
                nint ev;
                while ((ev = Next(app, Sel("nextEventMatchingMask:untilDate:inMode:dequeue:"), nuint.MaxValue, past, mode, 1)) != 0)
                    Send(app, Sel("sendEvent:"), ev);
                Invoke(app, Sel("updateWindows"));
                if (Visible(window, Sel("isVisible")) == 0) return;
                double scale = Scale(window, Sel("backingScaleFactor"));
                int width = (int)(Width * scale), height = (int)(Height * scale);
                if (scale != previousScale)
                {
                    SetSize(layer, Sel("setDrawableSize:"), new Size(width, height));
                    previousScale = scale;
                }
                var drawable = Call(layer, "nextDrawable");
                if (drawable == 0) { Thread.Sleep(16); continue; }
                var texture = Call(drawable, "texture");
                using var target = new GRBackendRenderTarget(width, height, new GRMtlTextureInfo(texture));
                using var surface = SKSurface.Create(gr, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888)
                    ?? throw new InvalidOperationException("Cannot wrap Metal drawable.");
                var image = draw(width, height);
                if (image == null) return;
                surface.Canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
                surface.Flush();
                gr.Flush();
                gr.Submit();
                // Submit presentation after Skia on the same queue, without a CPU readback.
                var cmd = Call(queue, "commandBuffer");
                if (cmd == 0) throw new InvalidOperationException("Metal command buffer unavailable.");
                Send(cmd, Sel("presentDrawable:"), drawable);
                Invoke(cmd, Sel("commit"));
            }
            finally { objc_autoreleasePoolPop(pool); }
        }
    }

    public void Dispose()
    {
        Invoke(window, Sel("close"));
        Invoke(window, Sel("release"));
    }
}
