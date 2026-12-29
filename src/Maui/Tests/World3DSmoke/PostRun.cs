using DrawnUi;
using DrawnUi.Add3d;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;
using Canvas = DrawnUi.Views.Canvas;

namespace WorldSmoke;

/// <summary>
/// <c>--ez post true</c>: draws every picture of <see cref="PostScene"/> with Vulkan, switches the canvas to OpenGL ES
/// and draws them again. The files go to the app's external files folder (vulkan, gl), then the log says "post done".
/// </summary>
public sealed class PostRun : ContentPage
{
    readonly Canvas _canvas;

    public PostRun()
    {
        var pictures = new SkiaLayout { Type = LayoutType.Wrap, Spacing = 4, HorizontalOptions = LayoutOptions.Fill, };
        _canvas = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            Content = pictures,
        };
        Content = new Grid { Children = { _canvas } };

        foreach (var (name, control) in PostScene.Pictures())
        {
            control.WidthRequest = control.HeightRequest = 160;
            pictures.AddSubView(control);
            _shown.Add((name, control));
        }

        pictures.AddSubView(new Reader(this) { WidthRequest = 1, HeightRequest = 1, UseCache = SkiaCacheType.None, });
    }

    readonly List<(string Name, SkiaControl Control)> _shown = new();
    int _frame, _next;
    string _folder = "vulkan";

    object PlatformView => (_canvas.CanvasView as Microsoft.Maui.Controls.View)?.Handler?.PlatformView;

    /// <summary>One picture a frame, once the controls have drawn for a second.</summary>
    void Read(GRContext context)
    {
        if (++_frame < 60 || _next >= _shown.Count || context == null)
            return;

        if (_folder == "gl" && PlatformView is not SkiaGLTexture)
            return;

        var (name, control) = _shown[_next];
        var png = PostScene.Draw(control, context);
        if (png == null)
            return;

        var folder = Path.Combine(Android.App.Application.Context.GetExternalFilesDir(null)!.AbsolutePath, _folder);
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), png);
        Android.Util.Log.Info("WorldSmoke", $"post={_folder} {name} {PlatformView?.GetType().Name}");
        if (++_next < _shown.Count)
            return;

        if (_folder == "gl")
        {
            Android.Util.Log.Info("WorldSmoke", "post done");
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            // The host's own fallback, as in --ez fallback true.
            if (PlatformView is not SkiaVulkanTextureView vulkan)
                throw new InvalidOperationException($"Expected Vulkan, got {PlatformView?.GetType().Name}");

            var fail = vulkan.GetType().GetMethod("Fail", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?? throw new MissingMethodException("SkiaVulkanTextureView.Fail");
            (_folder, _frame, _next) = ("gl", 0, 0);
            fail.Invoke(vulkan, ["WorldSmoke switches to OpenGL ES"]);
        });
    }

    /// <summary>Has the canvas's drawing thread and its GPU context each frame.</summary>
    sealed class Reader(PostRun page) : SkiaControl
    {
        protected override void Paint(DrawingContext ctx)
        {
            base.Paint(ctx);
            page.Read(Superview?.GetGRContext());
            Update();
        }
    }
}
