using System.Globalization;
using System.Reflection;
using System.Runtime.Versioning;
using DrawnUi.OpenTk;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Common.Input;
using OpenTK.Windowing.Desktop;
using Atelier;

// Prices and numbers read the same on every machine ("$1,190", "0.5").
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

Super.UseDrawnUi()
    .ConfigureFonts(fonts => fonts
        .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
        .AddFont("fonts/OpenSans-Semibold.ttf", "FontTextTitle"))
    // Labels without a FontFamily draw in FontText.
    .ConfigureStyles(styles => styles.AddStyle(new Style
    {
        ApplyToDerivedTypes = true,
        TargetType = typeof(SkiaLabel),
        Setters = { new Setter { Property = SkiaLabel.FontFamilyProperty, Value = "FontText" } },
    }))
    .Build();

var root = new WatchPage();
var canvas = new Canvas
{
    BackgroundColor = Color.FromRgb(9,15,21),
    RenderingMode = RenderingModeType.Accelerated,
    // an app: draws while something moves (3D models ask for frames while they turn or play) and sleeps when still
    UpdateMode = UpdateModeType.Dynamic,
    Gestures = GesturesMode.Enabled,
    HorizontalOptions = LayoutOptions.Fill,
    VerticalOptions = LayoutOptions.Fill,
    Content = root,
};

var nativeSettings = new NativeWindowSettings
{
    ClientSize = new Vector2i(1100, 820),
    Title = "Atelier 01",
    API = ContextAPI.OpenGL,
    Profile = ContextProfile.Core,
    // Windows has GL 4.6; Mesa (Linux) gives 3.3 and macOS 4.1, which also needs a forward-compatible core context
    APIVersion = OperatingSystem.IsWindows() ? new Version(4, 6) : new Version(3, 3),
    Flags = OperatingSystem.IsMacOS() ? ContextFlags.ForwardCompatible : ContextFlags.Default,
    WindowState = WindowState.Normal,

};

int shot = 0;
var capture = Environment.GetEnvironmentVariable("ATELIER_CAPTURE") is { Length: > 0 };
root.Start(canvas, capture ? () => shot / 60f : null);
// Optional hidden GPU capture for comparisons. Normal sessions never read pixels.
if (Environment.GetEnvironmentVariable("ATELIER_CAPTURE") is { Length: > 0 } output)
{
    foreach (var key in (Environment.GetEnvironmentVariable("ATELIER_CONTROLS") ?? "").Split(','))
        if (int.TryParse(key, out var id) && id >= 0 && id <= 9) root.Toggle(id);
    nativeSettings.StartVisible = false;
    nativeSettings.StartFocused = false;
    using var hidden = new NativeWindow(nativeSettings);
    hidden.MakeCurrent();
    Super.Init();
    using var host = new CanvasHost(canvas);
    host.Initialize();
    var (w,h) = (hidden.FramebufferSize.X, hidden.FramebufferSize.Y);
    host.Resize(w,h);
    var timer = System.Diagnostics.Stopwatch.StartNew();
    // Two seconds for the studio light and shaders, then four seconds of the show at 60 frames each: the same moment as the Rust capture.
    do { host.Render(); Thread.Sleep(10); } while(timer.Elapsed.TotalSeconds < 2);
    for(shot = 1; shot <= 240; shot++) host.Render();
    Console.Error.WriteLine($"{timer.Elapsed.TotalSeconds:0.0} s");
    using var bitmap = new SKBitmap(w,h,SKColorType.Rgba8888,SKAlphaType.Opaque);
    OpenTK.Graphics.OpenGL4.GL.ReadPixels(0,0,w,h,OpenTK.Graphics.OpenGL4.PixelFormat.Rgba,
        OpenTK.Graphics.OpenGL4.PixelType.UnsignedByte,bitmap.GetPixels());
    using var flipped = new SKBitmap(w,h);
    using var c = new SKCanvas(flipped);
    c.Translate(0,h);
    c.Scale(1,-1);
    c.DrawBitmap(bitmap,0,0);
    using var data = flipped.Encode(SKEncodedImageFormat.Jpeg,96);
    File.WriteAllBytes(output,data.ToArray());
    return;
}
using var window = new DrawnUiWindow(new GameWindowSettings { UpdateFrequency = 0 }, nativeSettings, canvas);
window.Run();
