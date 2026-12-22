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

    /// <summary>SEO Pre-render's route -> page folder map; empty on a site without it.</summary>
    Dictionary<string, string> _pages = new();

    /// <summary>The page the address names: its hash, its pre-rendered folder (/blazor-pong-game/), else the page's
    /// route hint.</summary>
    async Task OpenStartPage()
    {
        var info = await JS.InvokeAsync<PagesInfo>("helloPages");
        try
        {
            _pages = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(info.Pages) ?? new();
        }
        catch (System.Text.Json.JsonException)
        {
        }
        var route = RouteOf(Navigation.Uri);
        if (route == "" && Catalog.Samples.Any(s => s.Route == info.Route))
            route = info.Route;
        if (route != "")
        {
            // Navigation.Uri still names the first address after the first write: write both whatever it says
            WriteAddress("", replace: true, always: true);
            WriteAddress(route, replace: false, always: true);
        }
        FollowAddress(Navigation.Uri);
    }

    record PagesInfo(string Route, string Pages);

    /// <summary>"#/svg", "#/shell/shapes" or a pre-rendered folder "blazor-svg-rendering/" -> "svg" / "shell"; else ""
    /// (the catalog).</summary>
    string RouteOf(string uri)
    {
        var hash = new Uri(uri).Fragment.TrimStart('#').Trim('/');
        var first = hash.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (first == "" && uri.StartsWith(Navigation.BaseUri, StringComparison.Ordinal))
        {
            var folder = uri[Navigation.BaseUri.Length..].Split('/', '?', '#')[0];
            first = _pages.FirstOrDefault(p => p.Value == folder && folder.Length > 0).Key ?? "";
        }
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
        // the tab shows the screen's title, as its pre-rendered page does
        _ = JS.InvokeVoidAsync("helloTitle", HelloHead.Shell?.PageTitle(route, HelloHead.Title), HelloHead.Title);
        if (_fromUrl)
            return;
        // a page opened in the app gets its own history entry; going back in the app replaces it
        WriteAddress(route, replace: string.IsNullOrEmpty(route));
    }

    void WriteAddress(string route, bool replace, bool always = false)
    {
        // a pre-rendered page has its own address (it reloads and shares with its own title and preview), others #/route
        var target = Navigation.BaseUri + (string.IsNullOrEmpty(route) ? ""
            : _pages.TryGetValue(route, out var folder) ? folder + "/" : "#/" + route);
        if (!always && string.Equals(Navigation.Uri, target, StringComparison.Ordinal))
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
