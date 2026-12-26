using Microsoft.JSInterop;
using Microsoft.AspNetCore.Components;

namespace Isles;

/// <summary>
/// The Blazor host of the shared Isles app (src/Shared/Samples/Isles): one drawing surface that fills the browser
/// window (see wwwroot/index.html for the full-height CSS).
/// </summary>
public partial class MainPage
{
    readonly IslesPage _content = new();
    readonly Color _background = Color.FromRgb(9, 15, 21);

    [Inject] IJSRuntime JS { get; set; }

    Canvas _canvas;

    protected override void OnAfterRender(bool firstRender)
    {
        base.OnAfterRender(firstRender);
        if (!firstRender || _canvas == null)
            return;
        _content.StartLoop();
        // The loading screen (wwwroot/index.html) fades out with the first frame drawn.
        EventHandler<SkiaDrawingContext> drawn = null;
        drawn = (_, _) =>
        {
            _canvas.WasDrawn -= drawn;
            _ = JS.InvokeVoidAsync("add3dLoaderDone");
        };
        _canvas.WasDrawn += drawn;
    }
}
