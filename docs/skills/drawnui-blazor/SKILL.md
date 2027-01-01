---
name: drawnui-blazor
description: DrawnUI in Blazor WebAssembly apps — startup (UseDrawnUiAsync), Canvas gestures and rendering modes, BROWSER preprocessor + shared-project pattern, single-threaded WASM divergences, fullscreen/backdrop CSS, canvas blink root cause, font payload slimming (subsetting), and publishing to GitHub Pages under a repo subpath. Trigger on "drawnui blazor", "blazor canvas", "BROWSER preprocessor", "blazor wasm drawnui", "github pages drawnui", "font subsetting wasm".
version: 2.0.0
tags: [drawnui, blazor, webassembly, dotnet]
---
<!-- Copy of skills/drawnui-blazor in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI Blazor

Works with: DrawnUI for .NET 1.11.0.16 (.NET 11) and 1.10.9.20 (.NET 9 and 10).

DrawnUI's Blazor head (NuGet `DrawnUi.Blazor.Wasm` / `DrawnUi.Blazor.Server`): a `Canvas` Razor component drawing on WebGL or raster. For pure-WASM without Blazor see the `drawnui-web-app` skill; framework rules in `drawnui`, C# composition in `drawnui-fluent`.

**New Blazor DrawnUI app: start from the DrawnUI Blazor starter (`tpls/Blazor/EmptyCode` in the DrawnUi repo) and load `drawnui-web-tweaks` first; apply its rules while building (no Safari / phone issues left for later).**

## Startup

```csharp
var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
await Super.UseDrawnUi(builder)
    .WithBaseUrl(builder.HostEnvironment.BaseAddress)
    .WithOptions(o => o.UseDesktopKeyboard = true)
    .ConfigureFonts(fonts => { fonts.AddEmojis(); fonts.AddSymbols(); fonts.AddFont("OpenSans-Regular.ttf", "FontText"); })
    .BuildAndRunAsync();   // = builder.UseDrawnUiAsync(settings) + host.RunAsync()
```

(`tpls/Blazor/EmptyCode/Program.cs`.) `UseDrawnUiAsync(settings)` returns the built host without running it: builds host → `Super.Services` → inits `SkiaFontManager` + `SkiaImageManager` + `SkiaSvg` (async) → `Super.Init()` → app lifecycle hooks → attaches `KeyboardManager` when `UseDesktopKeyboard`. Host the tree in Razor: `<Canvas Content="@RootControl" RenderingMode="@RenderingModeType.Accelerated" Gestures="@GesturesMode.Enabled" />`.

## Accessibility overlay and keyboard

- **Keys the app uses** (since 1.11.0.3): a `KeyboardManager.KeyDown` / `KeyUp` handler that acts on a key calls `KeyboardManager.MarkKeyHandled(key)`. On Blazor WebAssembly the keyboard script hands keys to .NET synchronously and cancels the browser's own action for a used key (`KeyboardManager.LastKeyUsed`: the canvas's keyboard navigation or such a handler). Without it Chrome on Windows puts the keyboard on its own menu when Alt is let go, so a drawn menu bar opened with Alt never gets the arrows. Blazor Server answers too late and the browser keeps its action.
- Menu items (`menuitem*` roles) get no CSS focus ring: a menu shows the keyboard's place with its own selected look, as the drawn ring on the other heads.
- Each node of the accessibility snapshot is an invisible element over the canvas; interactive ones are focusable. Inside an arrow-key group (a container with `Aria.RoleList`, `RoleToolbar`...) only the group's current item has `tabindex=0`, the rest `-1`.
- Enter / Space activate, the arrow keys go to the node and then to its group (the engine moves DOM focus to the next item's element); the element's CSS outline is the focus ring, the canvas draws none.
- The overlay takes no pointer (`pointer-events: none`): mouse and touch reach the canvas, so every control gets its hover, taps and drags there; Tab, Enter / Space and screen-reader activation still go through the elements.
- What an element carries: `role`, `aria-label`, the hint as `title`, `aria-live`; a pressed state on the attribute its role is read from (`aria-checked` for switch / checkbox / radio, `aria-selected` for option / tab, `aria-pressed` for a toggle button: with `aria-pressed` Chrome reads a switch as unchecked); `aria-valuenow / min / max / valuetext / orientation` for sliders and progress bars; `aria-disabled` for a control role that takes no input. Non-interactive nodes have `tabindex=-1` so a screen reader can be moved to them (refocus after a page closes).
- Phones: a tap on a text field (`SkiaEditor`, overlay role `textbox` / `searchbox`) gives a hidden textarea the page focus inside the tap's touchend, which is when iOS opens its keyboard; what the keyboard types (composition included) reaches the editor. Mouse and physical keyboards keep the overlay element model. The canvas host sets `-webkit-touch-callout: none` and `user-select: none`, so a long press shows only the drawn selection and menu.
- Blazor runs an element's `@onblur` synchronously inside the `focus()` call that moves the focus away, while `document.activeElement` is still `<body>`: to know where the focus went, set a flag around that `focus()` call (the overlay's blur uses it to keep a field focused when the textarea takes over).
- The focused field rises above the phone keyboard by itself with `SkiaScroll.AdaptToKeyboardAuto = true` (Blazor, DrawnUi.Web and MAUI; `AdaptToKeyboardGap`, 8 by default; `Super.KeyboardTop` / `Super.KeyboardChanged` report the keyboard). The manual option, for full control: read the keyboard height from `visualViewport` against the canvas (`canvas.getBoundingClientRect().bottom - vv.height - vv.offsetTop`, under 80 = none, zoomed = none) and set `SkiaScroll.AdaptToKeyboardFor` / `AdaptToKeyboardSize` yourself; never both on one scroll. Size a full-page canvas with `height: 100%`, not `100vh` (the tallest viewport, which runs under Safari's bottom bar).
- A focused element is the screen reader's node and scrolls its node into view. Verify in Chrome with CDP `Accessibility.getFullAXTree` (role, value, min, max, checked); its `valuetext` comes back empty for every element, a CDP gap, not the overlay.

## Shared-project pattern + BROWSER symbol

- Shared code compiles into each head from a shared-source project (`.shproj`/`.projitems`) — never a class library (base types differ per head package).
- File convention: `Foo.Shared.cs` (cross-platform), `Foo.Blazor.cs` (Blazor partial), `Foo.Maui.cs`. New platform behavior goes in a platform partial, never `#if` inside shared files when a partial works.
- Symbols: `BROWSER` (Blazor/WASM only — JS interop, WASM APIs), `!BROWSER` (exclude from web), `ONPLATFORM` (any real platform), plus MAUI's `ANDROID`/`IOS`/`WINDOWS`/`MACCATALYST`.

## Gestures

Pipeline: JS gesture package → `Canvas.OnTouchAction(TouchActionEventArgs)` → `ProcessGestures(SkiaGesturesParameters)` → control tree.

- `GesturesMode` (Canvas `Gestures` parameter): `Disabled` (default, no capture), `Enabled` (standard), `Lock`/`SoftLock` (panning controls). `Lock` applies `touch-action:none; user-select:none` on the canvas. `Enabled` lets AppoMobi.Blazor.Gestures (3.11.2+) set `touch-action` to the axes the page can scroll (vertical always inside an iframe, 3.11.3+), so a finger pan along a page axis scrolls the page like MAUI `Enabled` in a ScrollView, and the wheel scrolls the page unless a control used it.
- Touch mapping: Pressed→Down, Moved/Pan*→Panning, Released/Cancelled/Exited→Up, Wheel→Wheel. Multi-touch tracked per pointer id.
- **Gesture callbacks arrive far slower than frames** (measured 2026-08-30, prod Blazor WASM): pointer moves reach `WithGestures`/`Panning` at roughly **16/s** while the canvas renders a steady **60 fps** — browser pointer coalescing plus the JS→.NET hop. Anything that follows a finger (paddle, drag handle, slider thumb) must NOT be assigned the raw event value, or it visibly steps ~16 times a second. Store the pointer value as a target and chase it in the per-frame animator: `x += (target - x) * Math.Min(1, dt * 22);` — reaches the target in ~3 frames, so it reads as instant and glides between events.
- For gesture bugs on scaled/transformed controls prefer built-in transform-aware helpers (`HitIsInside()`, `HitBoxAuto`, `IsGestureForChild(...)`, rescaled `args.Event.Location`) over hand-rolled transform math.

## Rendering modes

| Mode | View | Use for |
|------|------|---------|
| `Default` | `SkiaView` (raster) | simple/static UI |
| `Accelerated` | `SkiaViewAccelerated` (WebGL) | heavy animation, games, shaders |

`HasDrawn` detection: check `paintArgs.BackendRenderTarget` dimensions, NOT `CanvasSize` (fires late).

## Single-threaded WASM divergences

| Area | MAUI | Blazor |
|------|------|--------|
| `FrameTimeInterpolator` | used for physics stability | skip — raw delta |
| `CanUseCacheDoubleBuffering` | enabled | forced `false` (`#if WEB \|\| BROWSER`) — no background thread exists, so `ImageDoubleBuffered` resolves to `Image` |
| `SkiaCachedStack.AsyncPlaneAllowed` | async plane bake | forced `false` — blocking-wait on the only thread deadlocks the bake it waits for; sync SKPicture record instead. Rule: never blocking-wait on WASM main thread for work only that thread can run |
| `CanvasSize` | after layout | unreliable until ResizeObserver fires; use `paintArgs` dimensions |
| Keyboard | native events | JS global listeners |
| PDF/file system | supported | excluded / bundle-only |
| `GetDisplayRefreshRate()` | device rate | constant 60 |
| Offscreen cache bakes | dedicated worker threads | drained INLINE (`DrainOffscreenQueueInline`) — queued items would otherwise starve indefinitely under continuous frame load (observed: two lotties, first-queued control never pumped = permanent empty box). Same total main-thread cost, guaranteed execution |

`Super.OnFrame` ticks from a `Task.Delay` loop off `Super.MaxFps` (60 when unset), not rAF; the canvas paint itself goes through SkiaSharp's `SKHtmlCanvas.requestAnimationFrame`.

## Hot math without AOT: System.Numerics operators are slow on the interpreter

Without AOT (the interpreter), `Matrix4x4`'s `*` operator costs about six times what the same product written out in
floats costs (measured: 60-99 ms vs 10-15 ms per 100 000 products in Chrome). Its vector code has no hardware
acceleration there. JIT and AOT make both equally fast. Any per-frame loop doing matrix math over many objects (skeletons, particles, transforms) takes a
plain-float helper (`static void Multiply(in Matrix4x4 a, in Matrix4x4 b, out Matrix4x4 r)` with the 16 sums written
out). The 3D add-on's posing of 100 animated characters went from 2.0 to 0.55 ms per frame this way. Measure with a
100 000-iteration loop in the published (Release) build before and after, never in Debug.

## Native code linked in (NativeFileReference): interpreter signature trap

Without AOT, the interpreter calls a native function only through a trampoline for its exact signature string
(`VIFFFF...`), generated into `obj/<cfg>/<tfm>/wasm/for-build/wasm_m2n_invoke.g.h`. A missing one aborts the call
with `CANNOT HANDLE INTERP ICALL SIG <sig>`; Release builds compile the text out and Chrome shows only
`aot-runtime-wasm.c:188 <disabled>`. On .NET 10 an incremental build that changes that header (new P/Invoke
signatures) can keep a stale `runtime.o` compiled from the old one: add a target that deletes / recompiles it when
the header changes, or clean obj. Keep native exports at pointer / int signatures (one parameter block pointer)
rather than many float arguments.

## SkiaImageManager cache keys (Blazor) — slash-agnostic (2026-08-20)

Symptom: a control's `SkiaImageManager.Instance.GetFromCache("/media/x.png")` silently returns null after `PreloadImages(["media/x.png"])` → sprite/overlay just missing, zero console errors. Cause: lib commit `96caf1e8` changed `NormalizeFilePath` from always-forcing a leading `/` on cache keys to storing relative keys — old-contract callers prepending `/` miss forever. Fixed in lib: `GetCacheKey` normalizes symmetrically in Add/Get/Update/RemoveFromCache, so `/media/x.png` == `media/x.png`. WASM trap inside that fix: on the browser runtime (unix path rules) `Uri.TryCreate("/media/x.png", Absolute)` SUCCEEDS as `file:///media/x.png` (fails on Windows — desktop shell tests mislead), so the root slash must be trimmed BEFORE `NormalizeFilePath`, not after. Debugging rule: an image cache miss draws nothing silently — check key both with and without leading slash before theorizing about render code.

## Fullscreen canvas backgrounds

Real browser fullscreen targets the canvas host element (`.xaml-canvas`), not the page root — and browsers apply `:not(:root):fullscreen::backdrop { background: black; }`. If a scene expects an image/gradient behind a centered surface in fullscreen, style the actual fullscreen host AND its backdrop in GLOBAL CSS (scoped `.razor.css` can miss child pseudo-elements):

```css
.game-page .xaml-canvas:fullscreen,
.game-page .xaml-canvas:fullscreen::backdrop { background-image: url('../Images/back.jpg'); }
```

CSS under `wwwroot/css/` resolves urls relative to that folder (`../Images/...`).

## WebGL context loss (GPU reset, driver update, too many canvases)

Handled since 1.10.6.22 on Blazor and pure Wasm: the canvas host prevents the default on `webglcontextlost` (else the browser never gives the context back) and draws no frames while lost; on `webglcontextrestored` the same WebGL object gets a new Emscripten GL handle, the lost Skia context is abandoned without GL calls and the next frame draws everything on a new one (GPU caches fail the context check and are made again). The console shows `DrawnUI: WebGL context lost` / `restored` (pure Wasm: `DrawnUI.Web: WebGL context lost` / `restored`). Test: `canvas.getContext('webgl2').getExtension('WEBGL_lose_context')`, `loseContext()`, then `restoreContext()`. Older builds stayed blank until a reload.

## Canvas blink on first tap (auto-height Canvas) — FIXED 2026-09-07

Symptom: `<Canvas>` with no `HeightRequest`, blank flash on the FIRST tap only, never after; other pages (fixed `HeightRequest`) fine. NOT context loss, NOT element recreation — the same `<canvas>` is RESIZED once (host 790.4 -> 755.2px, buffer 987 -> 943), and any width/height write clears the drawing buffer.

Root cause: `Canvas.razor` `GetIntrinsicAutoCanvasSize()` passed UNIT constraints to `Content.Measure()`, which takes PIXELS. Probe: `constraints=400x∞ scale=1,25 -> 320x790,4` — content measured at 400px = 320 units, 20% too narrow, so a label wrapped an extra line and the host was reported too tall; the first text change that dirtied the parent re-measured and the canvas shrank. Fix: `UnitsToPixels(constraint, scale)` before `Measure`. Rule: DrawnUi `Measure(w,h,scale)` constraints are PIXELS; `MeasuredSize.Units` are units — never mix.

Two related defects fixed alongside (neither was the trigger):
- `SkiaView`/`SkiaViewAccelerated` did not declare `Width`/`Height`, so `SKGLView`/`SKCanvasView` `CaptureUnmatchedValues` splatted the floats onto the html canvas as culture-formatted attributes (`height="755,2"` under a `ru` browser locale) — invalid, browser resets the buffer to 300x150. Declare params so they are consumed.
- After a canvas element size change nothing requested a repaint; under `UpdateModeType.Dynamic` the cleared buffer could stay blank until the next input. `Canvas.OnAfterRenderAsync` now calls `Update()` on size change.

Diagnostic recipe: MutationObserver on `.xaml-canvas-element` (style) + its `canvas` (width/height/style) + `webglcontextlost` — if the size changes, it is auto-size, not GPU.

## Canvas blink (random one-frame blank while idle)

Root cause: heavy CSS `filter: blur()` / `backdrop-filter: blur()` elements elsewhere on the page. Each blur is its own GPU layer; large animated ones compete with the WebGL canvas layer and the browser randomly drops a canvas frame. Page-level — the same canvas doesn't blink in a plainer app.

- NOT: canvas removal/hide (MutationObserver catches nothing), resize, Blazor re-render, `preserveDrawingBuffer` (constant repaint doesn't fix it), `contain` (makes it worse).
- Diagnose by page-level elimination: `display:none` the blurred elements / `backdrop-filter:none` the header — blink stops → narrow to the biggest-radius animated blur.
- Fix (also a perf win): replace blur-glow decoration with `radial-gradient(circle, color 0%, transparent ~68%)` backgrounds + plain `transform: translate()` drift. Reserve real blur for small static elements.
- Often invisible to headless automation at DPR 1 — A/B on a real scaled display.
- Diagnostics warning: never pipe `Console` into an on-screen panel while debugging canvas rendering — the render feedback loop fakes a per-frame-render symptom.

## Full-height layout CSS (required)

Without this the canvas won't fill the viewport:

```css
html, body, #app { min-height: 100%; }
body { min-height: 100vh; }
#app > .page { min-height: 100vh; }
#app > .page > main { display: flex; flex: 1 1 auto; flex-direction: column; min-width: 0; }
#app > .page > main > .content { display: flex; flex: 1 1 auto; flex-direction: column; min-height: 0; }
#app > .page > main > .content > .xaml-element { flex: 1 1 auto; min-height: 0; }
```

## Font payload slimming (subsetting)
- **Single fallback characters** (since 1.10.8.21): in a `SkiaRichLabel`, a character only a `FontFamilyFallback` font has keeps that font also when it stands alone between label-font characters (one hanzi between kanji, 胜 in "，胜利"). After a fallback run the label's own font is tried first, then the fallbacks.

Fonts are the usual bulk of a WASM bundle: full color-emoji ≈ 20–24 MB, full CJK ≈ 25–28 MB; subsetting to what the app renders cuts that to hundreds of KB. `WasmFilesToBundle` is a NO-OP — fonts are static web assets under `wwwroot/fonts/`, fetched over HTTP at startup; subsetting the served file IS the win.

**Check lib-shipped subsets FIRST**: the Blazor core package (`DrawnUi.Blazor.Core`, and `DrawnUi.Web` for pure Wasm) ships ready subsets as static web assets (built by `dev/fonts/subset_fonts.py` in the repo) — `fonts.AddEmojis()` (NotoColorEmoji faces, hands and common symbols such as ☕ ✨ 🌈 🎉 🎨 💚 💬 📊 📚 📤 🚀, ~990 KB, alias `FontEmoji`; an emoji it lacks draws nothing, so check your texts against it and ship your own subset for the rest), `fonts.AddSymbols()` (~285 KB: Noto Sans Math + Symbols 2 subsets). Note: plain arrows U+2190–21FF live in Noto Sans Math, NOT Symbols 2.

Strategy: startup subset under the real alias → per-language subsets (page reload on language switch) → stream full fonts only if arbitrary user content must render (else skip the stream AND the loading wait entirely).

Traps (learned the hard way):
- **Skin-tone modifiers U+1F3FB–1F3FF explode size ~5×** via GSUB closure (faces+hands: ~900 KB without, ~4.4 MB with). Exclude them.
- NotoColorEmoji is COLR/SVG vector — subsetting scales well, but `drop_tables=["SVG "]` does NOT shrink it (bulk is COLR layers + glyf).
- Set `ignore_missing_unicodes`/`ignore_missing_glyphs`; keep `name_IDs = ["*"]` so aliases stay stable.
- Emoji are >U+FFFF: decode surrogate pairs when scanning sources; always include U+FE0F and U+200D.
- A plain `SkiaLabel` falls back only to its opt-in `FontFamilyFallback` fonts, never to system fonts. Since 1.10.6.22 it takes a list (`"FontSymbols, FontSymbols2, FontEmoji"`, tried in order, per glyph); before that it was one alias. A glyph no font has becomes `FallbackCharacter`; older builds dropped it silently (not tofu). Verify coverage with `TTFont(...).getBestCmap()`.
- **Missing arrows/symbols/hearts recipe (verified 2026-08, DrawnCells)**: OpenSans (and most text fonts) ship NO U+2190–21FF arrows, U+2665 ♥ etc. On WASM there are no system fonts to save you — buttons show "B" instead of "→ B". Fix = `fonts.AddSymbols()` (registers `FontSymbols` = Noto Sans Math subset + `FontSymbols2`) + a global style setter `SkiaLabel.FontFamilyFallbackProperty = "FontSymbols, FontSymbols2"` (one alias on builds before 1.10.6.22) next to the FontFamily setter in `ConfigureStyles`. One place, whole app. NEVER swap the text to an ASCII lookalike instead — that is a content dodge, not a fix.
- Multi-head apps: each head has its own `wwwroot` — sync the subset file to every one.
- **Subset the case forms too** (2026-11-07): the game uppercases button/HUD text at runtime, the subset held only the resx's own lowercase `ч ь`, so "НАЧАТЬ ИГРУ" shipped with tofu boxes. Build the char set from `text + text.upper() + text.lower()`, then assert "no glyph the FULL font has is missing from the subset" for every language and case before publishing.
- Measure candidate tiers empirically with fonttools before committing (glyph→byte ratio is font-specific); state the tofu tradeoff (excluded categories) to the user.

Validation: `curl` subset → 200, removed full font → 404; network tab shows only subsets at boot; console clean; one screenshot proving curated glyphs render; every head.

For the full three-stage architecture (boot subsets → in-app loading screen → deferred streaming) + AOT/brotli publish checks, see the startup-optimization section of the `drawnui-game` skill — it applies to any content-heavy Blazor DrawnUI app, not just games.

## Publishing to GitHub Pages (repo subpath)

Workflow shape: manual `workflow_dispatch` (optional `source_ref` input for pre-merge testing), pin SDK via `global.json`, **`dotnet workload install wasm-tools` BEFORE publish**, `dotnet publish` the web csproj to a temp folder, rewrite `<base href="/" />` → `<base href="/RepoName/" />` in the published index.html, `actions/upload-pages-artifact` + `actions/deploy-pages` (never commit generated site output). Full worked example: `docs/articles/blazor/publishing.html` on drawnui.net.

**wasm-tools is NOT optional on CI** (verified 2026-08, DrawnCells): without the workload the publish SUCCEEDS but skips the native relink — libSkiaSharp never links into `dotnet.native.wasm` and the deployed app dies at boot with `TypeInitialization_Type, SkiaSharp.SkiaApi` while every asset fetches 200 (managed `SkiaSharp.wasm` in the payload is not proof of native code). Diagnostic tell: deployed `dotnet.native.wasm` ~3MB (stock runtime) vs ~27MB with Skia linked — compare via `curl -sI ... | grep -i content-length` against a locally working build.

**AOT on .NET 11** (since 1.11.0.3-pre4): `RunAOTCompilation=true` works with DrawnUi.Blazor.Wasm / DrawnUi.Web on .NET 11. Mono's WebAssembly AOT compiler stops with an assertion (`sgen-alloc.c:409`) on SkiaSharp 4.159's SkiaSharp, SkiaSharp.Skottie and HarfBuzzSharp assemblies; the packages' buildTransitive targets keep those three interpreted (`_AOT_InternalForceInterpretAssemblies`) and compile the rest. `<DrawnUiAotInterpretSkia>false</DrawnUiAotInterpretSkia>` turns it off once SkiaSharp compiles. A project that references DrawnUI from source does not get package targets: add the item itself.

Performance: the 3D gallery runs without AOT, on the interpreter, and is made fast there instead (see "Hot math without AOT"). `WasmBuildNative` is NOT AOT. If an app opts into `<RunAOTCompilation>true</RunAOTCompilation>`, AOT grows `dotnet.native.wasm` ~5x raw — verify compressed transfer after deploy: `curl -sI -H "Accept-Encoding: br" .../dotnet.native.<hash>.wasm` must show `content-encoding`.

Runtime fixes Pages hosting needs:
1. **Loader sequencing**: on .NET 10, `blazor.webassembly.js` may be fingerprinted — import it dynamically and start the DrawnUI loader only after the promise resolves; never assume `window.Blazor` is ready.
2. **Asset subpaths**: root-relative fetches (`/Images/x.png`) skip the repo subpath. Resolve app asset requests against `builder.HostEnvironment.BaseAddress` in the Blazor loader layer — never leak web resolvers into shared/MAUI code.
3. **CSS urls**: `url('/Images/back.jpg')` breaks on subpath hosting and is NOT fixed by runtime registration — use deploy-relative `url('Images/back.jpg')`. Symptom: direct asset URL 200 but visual missing → check `.razor.css`/site CSS first.
4. **Stale clients after publish**: (a) content-hash app JS/CSS via `<OverrideHtmlAssetPlaceholders>true</OverrideHtmlAssetPlaceholders>` + `#[.{fingerprint}]` placeholders; (b) if framework fingerprinting is off, bust `_framework` URLs in `loadBootResource` (integrity-derived `?v=` for assemblies, nonce for `blazor.boot.json`); (c) ensure `index.html` itself is never edge-cached (CDN cache rule: bypass for `/` and `index.html`). Symptom "published but users see old build" → apply these before anything else.
5. **App-version reload** (web games): compare a stored version constant on startup, write the NEW version BEFORE `forceLoad: true` reload (else infinite loop).

Validate the deployed app, not the workflow logs: subpath opens, no `_framework` 404s, DrawnUI loader leaves splash, console clean.

## SEO Pre-render (DrawnUI for .NET 1.11.0.8): a static page per screen

An app on `SkiaShell` gets one plain-HTML page per exported route, written from its accessibility tree: title,
description, canonical, link preview tags, links to every page, sitemap.xml, robots.txt (`Disallow: <folder>*.wasm`).
Use it instead of the hand-written footer below when the app has screens.

- Per route: `shell.WithPageMeta(("", new PageMeta().WithTitle("...")), ("pong", new PageMeta("blazor-pong-game").WithTitle("...").WithImage("og/pong.jpg", "alt")))`.
  Private, onboarding or argument-needing screens: `.WithExport(false)`. Addresses are ASCII words joined by "-": a
  title without ASCII letters needs an explicit address.
- A console twin (plain `Microsoft.NET.Sdk` Exe referencing DrawnUi.Net, linking the app's content files) calls
  `ShellPrerender.RunIfRequested("Site name", AppContent.Build)` after setting the same label/button roles as the app.
- Publish order: `dotnet publish` the app, then run the twin with `DRAWNUI_PRERENDER=<published wwwroot>` and
  `DRAWNUI_SITE_URL=https://site/folder/`, then delete `index.template.html`. Problems (duplicate or empty address,
  a folder it did not make, a route that never opens, a template without head/body) stop it before writing, with
  exit code 1.
- The page: read `<meta name="dui-route">` (start route on a pre-rendered page) and `#dui-pages` (route -> folder
  JSON) from a script file, not eval; open the route at the first drawn frame; write a pre-rendered screen's own
  address (`base + folder/`) into the history, others `#/route`; remove `#dui-static` with the loader. Reference:
  HelloBlazor `MainPage.razor.cs` + `wwwroot/pages.js`.
- NavigationManager.Uri still names the old address right after a NavigateTo: when writing two history entries in a
  row (catalog under a deep link), do not skip the second because Uri "already" matches.
- Tab title: on every `RouteChanged` set `document.title` to `shell.PageTitle(route, "Site name")` (the title that
  route's static page has; null for a home without its own PageMeta title = keep the site's home title). HelloBlazor:
  `helloTitle` in `pages.js`, called from `OnRouteChanged`.
- A site in a folder (`https://site/app/`) publishes with `<base href="/app/">`: trailing slash, same origin as
  `DRAWNUI_SITE_URL`. A base that names another folder or origin stops the run with that fix in the message.
- The run writes `robots.txt` (every sitemap listed, `Disallow: <folder>*.wasm`) and the sitemaps; files it did not
  make are never overwritten. Check the result with SiteCheck: it reports duplicate head tags, pages without text,
  pages with the same text, links leaving the site's folder, and sitemap gaps.

### Older apps without SEO Pre-render (static footer)


For an app that does not use SEO Pre-render: google indexes a Blazor WASM page badly (or "Oops" fails in GSC Request Indexing) because its renderer stalls downloading the multi-MB runtime. VERIFIED 2026-08-14: robots-blocking the payload immediately fixed failing Request Indexing on both fiddle.drawnui.net and a blog post iframing a WASM sample. Fix — the page's indexable content must be STATIC HTML, and robots must never fetch the payload:

1. **Static SEO content in index.html**: real `<h1>` + prose + links in a `<footer>` OUTSIDE `#app` (Blazor never replaces it), always `display:block`, kept below the fold via `#app { min-height:100vh }` — NEVER `display:none` (discounted, and Googlebot may snapshot before boot finishes). Plus keyworded `<title>`, meta description, canonical, JSON-LD WebApplication.
2. **robots.txt blocks payload**: `Disallow: /_framework/`, `/_content/`, `decode.js`; explicitly `Allow:` favicon paths under `_content` (longest-match wins). Bots then see splash + SEO footer instantly — deterministic, no crawl budget burn. The old "never block CSS/JS" guidance targets pages whose CONTENT needs JS; here content is deliberately static.
3. **Favicon for Google Search**: needs >=48x48 (32x32 = generic globe icon in results). Ship 96x96 PNG (`<link rel="icon" sizes="96x96">`) + root `/favicon.ico` (ICO may be a PNG-embedded container).
4. **Embedded-iframe case**: a post/page embedding a WASM sample iframe fails indexing the SAME way — block the sample's `_framework` in the robots.txt of the IFRAME'S ORIGIN domain root (robots.txt works only at domain root; a project-path robots.txt is ignored; for GitHub Pages project sites the override lives in the USER-site repo, which beats a Jekyll theme's generated robots.txt).

## Blazor Server `Canvas` (image frames) — taps swallowed by native drag (2026-08-29)

Server-side `DrawnUi.Blazor.Server` `Canvas` is an `<img>` with `@onpointerdown/@onpointerup`. Symptom: drawn buttons ignore real-mouse clicks (Playwright `click` works — zero movement). Cause: ≥~5px pointer movement between down and up starts native image drag → `dragstart` + `pointercancel`, `pointerup` never fires, tap lost; on touch the same happens via page panning. Fixed in lib: `draggable="false"` + `touch-action:none; user-select:none; -webkit-user-drag:none;` on the img (`EnsureResponsiveImageStyle`). Diagnose by listening for `dragstart`/`pointercancel` on the img.
