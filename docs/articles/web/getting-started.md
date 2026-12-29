---
description: "Create a standalone pure WebAssembly DrawnUI app in C#, no Blazor: project setup, canvas, first controls and running it in the browser."
---

# Getting Started — DrawnUI.NET for WebAssembly

This walks through a standalone pure-WebAssembly DrawnUI app (no Blazor).

The quickest start is the ready template: `npx degit DrawnUi/DrawnUi.Net/tpls/Wasm/EmptyCode MyApp`, then `dotnet run` in `MyApp` (see [Start from a template](../templates.md)). Below is what it is made of.

## Project file

`DrawnUi.Web` apps use the `Microsoft.NET.Sdk.BlazorWebAssembly` SDK (for the static-web-asset/host plumbing) but contain **no Blazor code**. Native build is required so SkiaSharp links its WebGL js-library.

```xml
<Project Sdk="Microsoft.NET.Sdk.BlazorWebAssembly">

  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <WasmBuildNative>true</WasmBuildNative>
    <!-- index.html's import map gets each script's fingerprinted name -->
    <OverrideHtmlAssetPlaceholders>true</OverrideHtmlAssetPlaceholders>
    <!-- DRAWNUI_NET = non-Blazor base; BROWSER enables web defaults -->
    <DefineConstants>$(DefineConstants);DRAWNUI_NET;WEB;NET;NET10;BROWSER</DefineConstants>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="DrawnUi.Web" Version="*" />
    <PackageReference Include="Microsoft.AspNetCore.Components.WebAssembly" Version="11.0.0" />
    <PackageReference Include="Microsoft.AspNetCore.Components.WebAssembly.DevServer" Version="11.0.0" PrivateAssets="all" />
    <PackageReference Include="SkiaSharp.NativeAssets.WebAssembly" Version="4.159.0-rc.1.26567.13" />
    <PackageReference Include="HarfBuzzSharp.NativeAssets.WebAssembly" Version="15.0.0.100-rc.1.26567.13" />
  </ItemGroup>

</Project>
```

> `WasmBuildNative=true` triggers a slower emcc relink whenever native inputs change. That is expected.

## Prerequisites

- .NET 11 SDK with the `wasm-tools` workload: `dotnet workload install wasm-tools`.
- Browser with WebGL for the GPU path (the app auto-falls back to raster otherwise).

## index.html

A static page with one `<canvas id>`, an import map and the loader module. The build fills the import map with each script's fingerprinted name, so every new deploy loads its own `drawnui-web.js` and `main.js`, never an old cached copy:

```html
<!DOCTYPE html>
<html>
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>My DrawnUI Web App</title>
    <style>
        body { margin: 0; padding: 0; overflow: hidden; }
        #drawnui-canvas { width: 100vw; height: 100vh; display: block; touch-action: none; }
    </style>
</head>
<body>
    <canvas id="drawnui-canvas"></canvas>
    <!-- filled at build with each script's fingerprinted name -->
    <script type="importmap"></script>
    <script type="module">import "./main.js";</script>
</body>
</html>
```

## main.js

Boots the .NET runtime and calls the app's `[JSExport] Main`, wiring the DrawnUI input/frame/resize callbacks (this is the same loader used by the samples):

```js
import { dotnet } from './_framework/dotnet.js';
import { setModuleExports } from './_content/DrawnUi.Web/drawnui-web.js';

globalThis.dotnet = dotnet;
const { getAssemblyExports, getConfig } = await dotnet
    .withApplicationArgumentsFromQuery()
    .create();

const lib = await getAssemblyExports('DrawnUi.Wasm'); // the package's assembly name
const Input = lib.DrawnUi.Draw.WebInput;
const Super = lib.DrawnUi.Draw.Super;
const Host  = lib.DrawnUi.Draw.BrowserHost;

setModuleExports({
    onBrowserFrame: Super.OnBrowserFrame,
    onCanvasResize: Host.OnCanvasResize,
    onPointerDown: Input.OnPointerDown,
    onPointerMove: Input.OnPointerMove,
    onPointerUp:   Input.OnPointerUp,
    onPointerCancel: Input.OnPointerCancel,
    onWheel: Input.OnWheel,
    onContextMenu: Input.OnContextMenu,
    onKeyDown: Input.OnKeyDown,
    onKeyUp:   Input.OnKeyUp,
});

const config = getConfig();
const app = await getAssemblyExports(config.mainAssemblyName);
// find the [JSExport] Main in your app assembly and call it
```

See `src/Wasm/Samples/PongWeb/wwwroot/main.js` for the complete reference loader (loader spinner, recursive `Main` lookup, error UI).

## Program.cs

```csharp
public static partial class Program
{
    [JSExport]
    public static Task Main() =>
        Super.UseDrawnUi()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("fonts/MyFont.ttf", "MyFont"); // served from wwwroot/fonts
            })
            .RunAsync("drawnui-canvas", () => new Canvas
            {
                Gestures = GesturesMode.Enabled,
                RenderingMode = RenderingModeType.Accelerated,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Fill,
                Content = new SkiaLayout
                {
                    Type = LayoutType.Column,
                    Padding = new Thickness(40),
                    Children =
                    {
                        new SkiaLabel { Text = "Hello DrawnUI on Web!", FontSize = 24 },
                    }
                }
            });
}
```

## Fonts (static web assets)

Place font files under `wwwroot/fonts/` and register them with a **relative** path:

```csharp
.ConfigureFonts(fonts => fonts.AddFont("fonts/MyFont.ttf", "MyFont"))
```

At startup DrawnUI fetches each registered font over HTTP and parses it with SkiaSharp. Do **not** use `WasmFilesToBundle` — it is a no-op in the .NET WASM SDK, and the font would never load.

### Built-in symbol & emoji fonts (mind the payload)

DrawnUI ships subset fonts for glyph blocks most text fonts lack. On WASM these download at startup over HTTP, so their size is part of your transfer budget — and on a host without brotli/gzip (e.g. GitHub Pages) they ship **uncompressed**:

| Call | Registers | Aliases | Size (uncompressed) |
|------|-----------|---------|---------------------|
| `fonts.AddSymbols()` | Noto Sans Math Symbols + Noto Sans Symbols 2 subsets | `FontSymbols`, `FontSymbols2` | ~285 KB (152 + 133) |
| `fonts.AddEmojis()` | Noto Color Emoji subset: faces, hands and common symbols | `FontEmoji` | ~990 KB |

```csharp
.ConfigureFonts(fonts =>
{
    fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText");
    fonts.AddSymbols();   // ↑ → ✓ ● math/arrows/dingbats — ~285 KB
    // fonts.AddEmojis(); // color emoji — ~990 KB, add only if you render emoji
})
```

`AddSymbols()` fills arrows/math/dingbats (e.g. `↑ → ✓`) that OpenSans and similar text fonts don't carry. `AddEmojis()` is the heavy one (~1 MB) — include it only if you actually render emoji glyphs. It covers faces, hands and common symbols such as ☕ ✨ 🌅 🌈 🎉 🎨 💚 💬 📊 📚 📤 🚀. An emoji outside the subset draws nothing: an app that uses other emoji ships its own subset font and registers it with `AddFont`. To trim further, subset these to just the codepoints you use (see the font-slimming workflow).

## Run

```bash
dotnet run --project MyApp.csproj
```

The dev server serves the app at `http://localhost:<port>`.

## Hot reload (design loop)

Run with `dotnet watch --project MyApp.csproj`. `DrawnUi.Web` has built-in scene hot reload — fully automatic, no debugger or extra setup: editing per-frame logic (game loop, paint, gesture handlers) applies live, and the scene tree built in your `RunAsync` factory is **rebuilt automatically** on a C# Hot Reload update (`Super.HotReload` → `BrowserHost.RebuildScene()`, reusing the same WebGL context). Call `BrowserHost.RebuildScene()` to force a rebuild. Note: the factory must rebuild the whole tree. XAML hot reload does not apply (DrawnUi.Web is code-only).

## New versions and saved settings

Apps made from the DrawnUI Blazor and WebAssembly templates deliver every new deploy to their users and keep app settings across reloads. All of it lives in `AppHost.cs` in your project, plus a small `drawnApp` script in `wwwroot/index.html`.

- **New deploy at startup.** `Program.cs` first calls `AppHost.ReloadIfVersionChanged()`. When this build's version differs from the one the browser saw last time, the page reloads once, so fonts, images and data come fresh with the new build.
- **New deploy while the app is open.** `AppHost.WatchForUpdatesAsync()` reads `version.json` at startup and every 30 minutes. When the server has a newer version, the app shows a "New version available" bar with **Reload** and **Later**. It also accepts a GitHub release URL (`https://api.github.com/repos/OWNER/REPO/releases/latest`) instead of `version.json`.
- **Settings.** `AppHost.Get(key)` and `AppHost.Set(key, value)` store values in the browser that survive reloads; in private mode they simply return nothing.

**Where the version comes from:** the `<Version>` property in your `.csproj` (starts at `1.0.0`). Publishing writes it to `wwwroot/version.json`. Raise it for every release, and the steps above take care of the rest.

**Turn it off:** remove the `ReloadIfVersionChanged()` and `WatchForUpdatesAsync()` lines from `Program.cs` (one or both). To drop the update bar alone, remove its handler of `AppHost.UpdateAvailable` from the main page. `AppHost.Get` / `Set` keep working either way.

## SEO Pre-render

> **Since DrawnUI for .NET 1.11.0.8** (DrawnUi.Web).

Canvas text is invisible to crawlers. SEO Pre-render writes HTML page for each exported screen of `SkiaShell` app: its text, title, description, canonical, link preview tags, links to other pages, `sitemap.xml` and `robots.txt`. Full rules: [Make web app content discoverable by search engines](../web-search-engines.md).

1. **Page addresses and titles** in app code (route `""` is home):

```csharp
using DrawnUi.Draw;   // SkiaShell, PageMeta

shell.WithPageMeta(
    ("", new PageMeta().WithTitle("Web UI demo drawn with SkiaSharp in WebAssembly")),
    ("pong", new PageMeta("wasm-pong-game")
        .WithTitle("Pong game in WebAssembly")
        .WithImage("og/pong.jpg", "Pong game drawn in WebAssembly")),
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

Compressed `.br` / `.gz` copies of written files are deleted for you. Upload `wwwroot`. Sample: `src/Wasm/Samples/HelloWeb` with `HelloWeb.Prerender`.

4. **Deep links**: keep shell your content built in static (HelloWeb: `HelloHead.Shell`, set by `HelloHead.Attach(shell)` in `BuildContent`), then after canvas's first frame call `BrowserHost.FollowRoutes(shell, appTitle)`, with same title passed to `ShellPrerender.RunIfRequested`; browser tab title follows screen (`SkiaShell.PageTitle(route, appTitle)`), like its pre-rendered page. It reads page's route hint, opens that screen (with catalog placed under it in history), keeps clean address for pre-rendered screens and `#/route` for others, and makes browser Back close popup first:

```csharp
using DrawnUi.Draw;    // BrowserHost, SkiaDrawingContext
using DrawnUi.Views;   // Canvas

.RunAsync("drawnui-canvas", () =>
{
    var canvas = new Canvas { Content = AppContent.Build() };   // Build stores HelloHead.Shell
    EventHandler<SkiaDrawingContext> drawn = null;
    drawn = (_, _) => { canvas.WasDrawn -= drawn; BrowserHost.FollowRoutes(HelloHead.Shell, HelloHead.Title); };
    canvas.WasDrawn += drawn;
    return canvas;
});
```

`drawnui-web.js` removes static copy with first accessibility snapshot that has nodes; app without accessibility nodes keeps copy behind its canvas.

What gets page and what it holds:

- Only registered routes with `Export` on get page; turn it off for private, onboarding and screens that need arguments.
- Page holds text the screen's accessibility tree exposes: labels, headings, buttons. Virtualized lists give only rows drawn; custom-painted text is not seen; remote data must arrive within frames drawn.
- Set explicit description on important routes rather than relying on first long text.

Share cards: [Share cards for web apps](../web-share-cards.md).

## Related

- [DrawnUi.Web Overview](index.md)
- [Platforms and Packages](../platforms.md)
- [Handling Gestures](../gestures.md)
