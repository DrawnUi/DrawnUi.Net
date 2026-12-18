using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace DrawnUi.Draw;

/// <summary>
/// Central JS interop for DrawnUI.Web - single static partial class for all imports/exports
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class JsInterop
{
    /// <summary>
    /// Current canvas width in CSS pixels
    /// </summary>
    public static int CanvasWidth { get; private set; }

    /// <summary>
    /// Current canvas height in CSS pixels
    /// </summary>
    public static int CanvasHeight { get; private set; }

    /// <summary>
    /// Device pixel ratio for scaling
    /// </summary>
    public static double DevicePixelRatio { get; private set; } = 1.0;

    /// <summary>
    /// Puts text on the browser clipboard (navigator.clipboard.writeText).
    /// </summary>
    [JSImport("globalThis.navigator.clipboard.writeText")]
    public static partial Task WriteClipboardText(string text);

    /// <summary>
    /// Initialize the canvas with the id "drawnui-canvas" and get its dimensions
    /// </summary>
    [JSImport("initCanvas", "drawnui-web")]
    public static partial void InitCanvas(int targetWidth, int targetHeight);

    /// <summary>
    /// Wires input to the canvas element <paramref name="elementId"/> (the one passed to RunAsync) and reads its size.
    /// </summary>
    [JSImport("initCanvas", "drawnui-web")]
    public static partial void InitCanvas(string elementId);

    /// <summary>
    /// Apply gesture CSS to the canvas (and page) based on the DrawnUI Canvas.Gestures mode.
    /// Mirrors the Blazor Canvas GestureStyle: Lock disables page panning / text selection and,
    /// since Web has no AppoMobi TouchEffect, also installs a non-passive touchmove guard plus
    /// overscroll-behavior to stop iOS rubber-band and edge-swipe-away.
    /// </summary>
    /// <param name="elementId">Id of the HTML canvas element.</param>
    /// <param name="lockGestures">True for <c>GesturesMode.Lock</c>, false for <c>GesturesMode.Enabled</c>.</param>
    [JSImport("applyNoSelect", "drawnui-web")]
    public static partial void ApplyNoSelect(string elementId);

    [JSImport("applyGestureStyle", "drawnui-web")]
    public static partial void ApplyGestureStyle(string elementId, bool lockGestures);

    /// <summary>
    /// Get the raw WebGL texture ID from JS (for GPU rendering)
    /// Returns -1 if not available
    /// </summary>
    [JSImport("getGlTextureId", "drawnui-web")]
    public static partial int GetGlTextureId();

    /// <summary>
    /// Get the WebGL context handle (GRDirectContext pointer)
    /// Returns 0 if not available
    /// </summary>
    [JSImport("getGlContext", "drawnui-web")]
    public static partial int GetGlContext();

    /// <summary>
    /// Get canvas width in CSS pixels
    /// </summary>
    [JSImport("getCanvasWidth", "drawnui-web")]
    public static partial int GetCanvasWidth();

    /// <summary>
    /// Get canvas height in CSS pixels
    /// </summary>
    [JSImport("getCanvasHeight", "drawnui-web")]
    public static partial int GetCanvasHeight();

    /// <summary>
    /// Get device pixel ratio
    /// </summary>
    [JSImport("getDevicePixelRatio", "drawnui-web")]
    public static partial double GetDevicePixelRatio();

    /// <summary>
    /// Absolute base URL of the document (honours &lt;base href&gt;). Used to resolve
    /// relative font/asset paths for HttpClient, since WASM-bundled VFS files are not
    /// available in the .NET WASM SDK and assets are fetched over HTTP instead.
    /// </summary>
    [JSImport("getBaseUrl", "drawnui-web")]
    public static partial string GetBaseUrl();

    /// <summary>
    /// Request a single frame callback to OnBrowserFrame
    /// </summary>
    [JSImport("requestAnimationFrame", "drawnui-web")]
    public static partial void RequestAnimationFrame();

    /// <summary>
    /// Update canvas with PNG image data
    /// </summary>
    [JSImport("updateCanvasWithPng", "drawnui-web")]
    public static partial void UpdateCanvasWithPng(byte[] pngBytes);

    /// <summary>
    /// Blit pixel buffer to HTML canvas via putImageData.
    /// Passes byte array directly (pure WASM runtime doesn't expose HEAPU8 like Emscripten).
    /// </summary>
    [JSImport("putImageData", "drawnui-web")]
    public static partial void PutImageData(byte[] pixels, int width, int height);

    /// <summary>
    /// Called by JS when canvas is resized
    /// </summary>
    [JSExport]
    public static void OnCanvasResize(int width, int height, double pixelRatio)
    {
        CanvasWidth = width;
        CanvasHeight = height;
        DevicePixelRatio = pixelRatio;
    }

    /// <summary>
    /// Update canvas dimensions from JS
    /// </summary>
    public static void UpdateCanvasSize()
    {
        CanvasWidth = GetCanvasWidth();
        CanvasHeight = GetCanvasHeight();
        DevicePixelRatio = GetDevicePixelRatio();
    }
}
