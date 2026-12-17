---
description: "Publish Blazor WebAssembly apps that run fast on every PC: AOT compilation and server compression, explained with a real DrawnUI game."
---

# Publishing Blazor WASM: AOT and Server Compression

This article exists because of one very bad evening. A DrawnUI game that ran at 144 FPS on the dev machine was *barely playable* on a fresh PC — stuttering, freezing, feeling broken. And after we fixed that, the deploy made the site look completely dead for two minutes on first load. Both problems were self-inflicted, both are invisible on a developer machine, and both take five lines to fix once you know they exist.

If you publish a DrawnUI Blazor WebAssembly app and skip this page, you will ship a slideshow. Please don't.

## Trap: your Release build is NOT compiled

Here is the thing almost everyone gets wrong, and we got wrong too.

You publish with `-c Release`, you see `WasmBuildNative=true` in your csproj, and you think: "native, compiled, fast." **No.** `WasmBuildNative` only relinks the .NET *runtime* (needed when you bundle native libs like SkiaSharp). Your C# — the game loop, the layout passes, the gesture math, every single frame of your beautiful DrawnUI canvas — ships as IL and runs on the **Mono interpreter**. In production. For every user. Forever.

On your monster dev machine the interpreter keeps up and you never notice. On a mid-range laptop, a cheap tablet, someone's five-year-old PC? The interpreter chokes, and your user closes the tab thinking your app is junk. They will not file a bug report. They will just leave.

The fix is one line:

```xml
<PropertyGroup>
  <RunAOTCompilation>true</RunAOTCompilation>
</PropertyGroup>
```

That's it. That's the line that decides whether your users get compiled code or an interpreter.

### What it actually buys you

We measured this properly — same app, same browser, same 6x CPU throttle to simulate weak hardware, scripted identical gameplay:

| | Release, no AOT | Release + AOT |
|---|---|---|
| Main thread blocked by long tasks | **41%** of play time | **17%** |
| Steady FPS (throttled) | 23–35, dips to 5 | 40–80 |
| Stalls over 200ms | 25 | 6 |

Roughly **2x the framerate and 4x fewer visible hitches**, from one csproj line. There is no other single change in this entire framework that gives you that much.

And the bonus nobody expects: AOT does **not** bloat the download. Yes, `dotnet.native.wasm` grows about 5x (ours went 9.8 MB → 46 MB), but the IL gets stripped after compilation and native code compresses beautifully — our total Brotli payload actually went **down**, from 14.6 MB to 13.5 MB.

### Costs, honestly

- **Publish time**: ~1 minute becomes ~10 minutes. Every AOT publish recompiles all assemblies to wasm. Annoying, worth it.
- **Publish only**: `dotnet run` and Debug builds still use the interpreter. Your dev loop doesn't change — which is exactly why you never feel the production pain locally. Don't trust your dev-machine FPS. Ever.
- You need the `wasm-tools` workload installed (`dotnet workload install wasm-tools`) — if you already build with SkiaSharp/`WasmBuildNative`, you have it.

## Second trap: your server is serving 48 MB raw

This one hurt more, because we walked into it *immediately after* fixing the first one.

We enabled AOT, published, deployed — and the site stopped opening. Loader frozen, progress bar dead, looked completely broken. Panic. Rollback instinct. The actual cause? The publish output contains beautiful precompressed files — `dotnet.native.wasm.br` at 9.7 MB, `.gz` at 14.8 MB — sitting right there on the server, **and nginx was ignoring them**, serving the raw 46 MB wasm to every visitor.

Read that again: .NET compresses everything for you at publish time, for free, and the default nginx config throws that work away.

Before AOT, the raw file was 9.8 MB and nobody noticed the missing compression. AOT made the file 5x bigger and turned a hidden inefficiency into a dead site. The compression config was *always* wrong — AOT just sent the bill.

### Fix (nginx)

Install the brotli static module (Ubuntu):

```bash
apt-get install -y libnginx-mod-http-brotli-static
```

Add two lines to your server block:

```nginx
server {
    root /var/www/yourapp/www;

    brotli_static on;   # serves .br when the browser accepts it
    gzip_static on;     # fallback, module is built into stock nginx

    location / {
        try_files $uri $uri/ /index.html;
    }
}
```

Then `nginx -t && systemctl reload nginx`. Done. nginx now serves the precompressed files .NET already made — zero CPU cost per request, because nothing is compressed on the fly.

### Verify it. Do not assume. We assumed.

```bash
curl -sI -H "Accept-Encoding: br" https://yoursite.com/_framework/dotnet.native.<hash>.wasm | grep -iE "content-encoding|content-length"
```

You want to see `Content-Encoding: br` and a number around 10 MB, **not** a naked 48 MB `Content-Length`. This one curl command would have saved us the whole evening. Make it part of your deploy ritual.

## Loading bar will lie to you

One more thing we learned the hard way: the Blazor boot progress bar tracks *downloads only*. While the browser compiles a 46 MB wasm module, the bar sits completely frozen and your app looks hung — even when everything is fine. With compression fixed, the whole cold boot is a few seconds and this stops mattering. But if anyone ever tells you "the site is stuck at the loading bar," check `Content-Encoding` before you check anything else.

## Note on hand-patching deployed files

Blazor's integrity checking (those SHA-256 hashes in the boot manifest) covers **only** the `_framework` assets. Your static content — sounds, images, fonts outside the manifest — can be uploaded or replaced individually on the server without any integrity errors. Touching anything under `_framework` by hand, however, will break the boot. Republish instead.

## New versions and saved settings

Apps made from the DrawnUI Blazor and WebAssembly templates deliver every new deploy to their users and keep app settings across reloads. All of it lives in `AppHost.cs` in your project, plus a small `drawnApp` script in `wwwroot/index.html`.

- **New deploy at startup.** `Program.cs` first calls `AppHost.ReloadIfVersionChanged()`. When this build's version differs from the one the browser saw last time, the page reloads once, so fonts, images and data come fresh with the new build.
- **New deploy while the app is open.** `AppHost.WatchForUpdatesAsync()` reads `version.json` at startup and every 30 minutes. When the server has a newer version, the app shows a "New version available" bar with **Reload** and **Later**. It also accepts a GitHub release URL (`https://api.github.com/repos/OWNER/REPO/releases/latest`) instead of `version.json`.
- **Settings.** `AppHost.Get(key)` and `AppHost.Set(key, value)` store values in the browser that survive reloads; in private mode they simply return nothing.

**Where the version comes from:** the `<Version>` property in your `.csproj` (starts at `1.0.0`). Publishing writes it to `wwwroot/version.json`. Raise it for every release, and the steps above take care of the rest.

**Turn it off:** remove the `ReloadIfVersionChanged()` and `WatchForUpdatesAsync()` lines from `Program.cs` (one or both). To drop the update bar alone, remove its handler of `AppHost.UpdateAvailable` from the main page. `AppHost.Get` / `Set` keep working either way.

## SEO Pre-render

> **Since DrawnUI for .NET 1.11.0.8** (Blazor).

Canvas text is invisible to crawlers. SEO Pre-render writes HTML page for each exported screen of `SkiaShell` app: its text, title, description, canonical, link preview tags, links to other pages, `sitemap.xml` and `robots.txt`. Full rules: [Make web app content discoverable by search engines](../web-search-engines.md).

1. **Page addresses and titles** in app code (route `""` is home):

```csharp
using DrawnUi.Draw;   // SkiaShell, PageMeta

shell.WithPageMeta(
    ("", new PageMeta().WithTitle("Blazor UI demo drawn with SkiaSharp")),
    ("pong", new PageMeta("blazor-pong-game")
        .WithTitle("Pong game in Blazor")
        .WithImage("og/pong.jpg", "Pong game drawn in Blazor")),
    ("settings", new PageMeta().WithExport(false)));
```

Empty parts take defaults: address from nav title (ASCII words joined by `-`; title without ASCII letters needs explicit address), title = nav title, description = screen's first long text. `WithExport(false)` for private, onboarding and screens that need arguments; other registered routes get page.

2. **Console twin**: web head can't write files, so small console project (`Microsoft.NET.Sdk`, `Exe`, `net11.0`) references `DrawnUi.Net` (plus `DrawnUi.Net.Game` if used) and links app's content files:

```xml
<ItemGroup>
  <Compile Include="..\App\AppContent.cs" Link="AppContent.cs" />
</ItemGroup>
```

```csharp
using DrawnUi.Draw;            // SkiaShell, PageMeta, SkiaLabel, SkiaButton
using DrawnUi.Infrastructure;  // ShellPrerender
using DrawnUi.Models;          // Aria

SkiaLabel.DefaultAccessibilityRole = Aria.RoleText;   // same roles as web app
SkiaButton.DefaultAccessibilityRole = Aria.RoleButton;
ShellPrerender.RunIfRequested("My App", AppContent.Build);
```

`RunIfRequested(title, makeContent, width = 1280, height = 800)` appends `title` to page titles ("Page - My App") and returns `false` when `DRAWNUI_PRERENDER` is not set. It prints one line per page (route, folder, URL, text length, status). Problems (duplicate or empty address, folders it did not make, route that never opens, broken or duplicate template tags) stop run before it writes anything, exit code 1, message naming route and fix. `ShellPrerender.Run(...)` returns page list and throws `PrerenderException` instead.

3. **Publish** (absolute publish folder):

```bat
dotnet publish App.csproj -c Release -o C:\site\out
set DRAWNUI_PRERENDER=C:\site\out\wwwroot
set DRAWNUI_SITE_URL=https://example.org/
dotnet run --project App.Prerender.csproj -c Release
del C:\site\out\wwwroot\index.template.html
```

Site in folder (`https://example.org/app/`) needs page's `<base href>` set to that folder with trailing slash, on same origin (`<base href="/app/">`); otherwise run stops with error saying so. Blazor and DrawnUi.Web publish `<base href="/">`, so folder site rewrites it to `/app/` before running pre-render.

Compressed `.br` / `.gz` copies of written files are deleted for you. Upload `wwwroot`. Reference script: `dev\publish-blazor-site.ps1` in DrawnUi repo.

4. **Deep links**: page names its route in `<meta name="dui-route">` and lists exported pages in JSON map `#dui-pages`, no inline script, so it works under strict CSP. App reads both from small script file (never `eval`) and opens that route; pre-rendered screen keeps its clean address (`/blazor-pong-game/`), other screens use `#/route`. Remove static copy `#dui-static` with app's first drawn frame. Reference: HelloBlazor `MainPage.razor.cs` and `wwwroot/pages.js`:

```js
window.helloPages = () => ({
    route: document.querySelector('meta[name="dui-route"]')?.content || '',
    pages: document.getElementById('dui-pages')?.textContent || '{}',
});
window.helloLoaderDone = () => { document.querySelector('.loader')?.remove(); document.getElementById('dui-static')?.remove(); };
```

If app fails to start, static copy stays readable.

5. **Tab title**: on `RouteChanged` set `document.title` from `shell.PageTitle(route, appTitle)`, as HelloBlazor does in `MainPage.razor.cs`, so tab shows screen's title like its pre-rendered page.

What gets page and what it holds:

- Only registered routes with `Export` on get page; turn it off for private, onboarding and screens that need arguments.
- Page holds text the screen's accessibility tree exposes: labels, headings, buttons. Virtualized lists give only rows drawn; custom-painted text is not seen; remote data must arrive within frames drawn.
- Set explicit description on important routes rather than relying on first long text.

Example: [Pong in HelloBlazor](https://helloblazor.drawnui.net/blazor-pong-game/). Share cards: [Share cards for web apps](../web-share-cards.md).

## Checklist

Every DrawnUI Blazor WASM production deploy, in order:

1. `<RunAOTCompilation>true</RunAOTCompilation>` in the csproj — non-negotiable for anything animation- or game-like.
2. `dotnet publish -c Release` (budget ~10 minutes).
3. Server serves precompressed: `brotli_static on; gzip_static on;` (or your CDN equivalent).
4. **Verify with curl** that `Content-Encoding: br` actually comes back for `dotnet.native.*.wasm`.
5. Test on a weak machine or with DevTools CPU throttling at 6x — your dev box tells you nothing about your users.

Five steps. The difference between "this framework is amazing" and "this site is broken" lives entirely in this list.

## Related Docs

- [Blazor WebAssembly](wasm.md)
- [Blazor](index.md)
- [Blazor FAQ](faq.md)
