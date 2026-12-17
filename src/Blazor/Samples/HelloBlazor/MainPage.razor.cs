using Hello;
using Hello.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

namespace HelloBlazor;

/// <summary>
/// The Blazor host of the shared Hello app (src/Shared/Samples/Hello.Shared): one drawing surface that fills the browser
/// window (see wwwroot/index.html for the full-height CSS). The open page lives in the URL hash (#/images), as on the
/// other web heads (drawnui-hello-app rule 5): a deep link opens its page, browser Back closes a popup, then the page.
/// </summary>
public partial class MainPage : IDisposable
{
    readonly SkiaControl _content = HelloApp.BuildContent();

    [Inject] IJSRuntime JS { get; set; }

    [Inject] NavigationManager Navigation { get; set; }

    Canvas _canvas;
    bool _fromUrl; // the shell follows the address: its route change is not written back
    readonly HashSet<string> _written = new(); // addresses this page wrote: their LocationChanged is ours, not the browser's

    protected override void OnInitialized()
    {
        base.OnInitialized();
        Navigation.LocationChanged += OnLocationChanged;
        HelloHead.RouteChanged += OnRouteChanged;
    }

    protected override void OnAfterRender(bool firstRender)
    {
        base.OnAfterRender(firstRender);
        if (!firstRender || _canvas == null)
            return;
        // The loading screen (wwwroot/index.html) fades out with the first frame drawn, a deep link opens its page, and
        // the Images page photo is warmed, so the first visit to Images shows it at once (drawnui-hello-app rule 3).
        EventHandler<SkiaDrawingContext> drawn = null;
        drawn = (_, _) =>
        {
            _canvas.WasDrawn -= drawn;
            _ = JS.InvokeVoidAsync("helloLoaderDone");
            // a deep link: the catalog goes under it in the history, so browser Back lands there, as from a page
            // opened in the app
            _ = OpenStartPage();
            _ = SkiaImageManager.Instance.PreloadImages(new List<string> { "images/baboon.jpg" });
        };
        _canvas.WasDrawn += drawn;
    }

    /// <summary>The page the address names: its hash, else the pre-rendered page's window.duiRoute (/pong/).</summary>
    async Task OpenStartPage()
    {
        var route = RouteOf(Navigation.Uri);
        if (route == "")
            route = RouteOf(Navigation.BaseUri + await JS.InvokeAsync<string>("eval", "window.duiRoute || ''"));
        if (route != "")
        {
            WriteAddress("", replace: true);
            WriteAddress(route, replace: false);
        }
        FollowAddress(Navigation.BaseUri + (route == "" ? "" : "#/" + route));
    }

    /// <summary>"#/svg" or "#/shell/shapes" -> "svg" / "shell"; no hash -> "" (the catalog).</summary>
    static string RouteOf(string uri)
    {
        var hash = new Uri(uri).Fragment.TrimStart('#').Trim('/');
        var first = hash.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return Catalog.Samples.Any(s => s.Route == first) ? first : "";
    }

    void OnLocationChanged(object sender, LocationChangedEventArgs e)
    {
        if (_written.Remove(e.Location))
            return;
        MainThread.BeginInvokeOnMainThread(() => FollowAddress(e.Location));
    }

    /// <summary>The shell shows what the address names; browser Back first closes a popup.</summary>
    void FollowAddress(string uri)
    {
        var shell = HelloHead.Shell;
        if (shell == null)
            return;
        var route = RouteOf(uri);
        if (route == shell.Route && shell.PopupsCount == 0)
            return;
        _fromUrl = true;
        _ = Follow();

        async Task Follow()
        {
            try
            {
                if (shell.PopupsCount > 0)
                {
                    // Back with a popup open: it closes, the page stays, and so does its address
                    await shell.GoBackAsync();
                    WriteAddress(shell.Route, replace: false);
                    return;
                }
                if (route == "")
                    await HelloHead.GoHomeAsync();
                else
                    await HelloHead.GoToAsync(route);
            }
            finally
            {
                _fromUrl = false;
            }
        }
    }

    void OnRouteChanged(string route)
    {
        if (_fromUrl)
            return;
        // a page opened in the app gets its own history entry; going back in the app replaces it
        WriteAddress(route, replace: string.IsNullOrEmpty(route));
    }

    void WriteAddress(string route, bool replace)
    {
        var target = Navigation.BaseUri + (string.IsNullOrEmpty(route) ? "" : "#/" + route);
        if (string.Equals(Navigation.Uri, target, StringComparison.Ordinal))
            return;
        _written.Add(target);
        Navigation.NavigateTo(target, new NavigationOptions { ReplaceHistoryEntry = replace });
    }

    public void Dispose()
    {
        Navigation.LocationChanged -= OnLocationChanged;
        HelloHead.RouteChanged -= OnRouteChanged;
    }
}
