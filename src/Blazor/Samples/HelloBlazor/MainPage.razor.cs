using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace HelloBlazor;

/// <summary>
/// The Blazor host of the shared Hello app (src/Shared/Samples/Hello.Shared): one drawing surface that fills the browser
/// window (see wwwroot/index.html for the full-height CSS).
/// </summary>
public partial class MainPage
{
    readonly SkiaControl _content = HelloApp.BuildContent();

    [Inject] IJSRuntime JS { get; set; }

    Canvas _canvas;

    protected override void OnAfterRender(bool firstRender)
    {
        base.OnAfterRender(firstRender);
        if (!firstRender || _canvas == null)
            return;
        // The loading screen (wwwroot/index.html) fades out with the first frame drawn, and the Images page photo is
        // warmed then, so the first visit to Images shows it at once (drawnui-hello-app rule 3).
        EventHandler<SkiaDrawingContext> drawn = null;
        drawn = (_, _) =>
        {
            _canvas.WasDrawn -= drawn;
            _ = JS.InvokeVoidAsync("helloLoaderDone");
            _ = SkiaImageManager.Instance.PreloadImages(new List<string> { "images/baboon.jpg" });
        };
        _canvas.WasDrawn += drawn;
    }
}
