---
name: drawnui-web-tweaks
description: Rules to apply WHILE BUILDING any DrawnUI app or game for the browser, in any engine - DrawnUI for .NET (Blazor WebAssembly, pure WebAssembly / DrawnUi.Web), DrawnUi.React (CanvasKit) and DrawnUI for Rust (wasm) - so it works on iOS Safari, Android Chrome, in-app WebViews (Telegram) and desktop browsers from its first version - version floor and starter, gestures mode, page and canvas CSS, text input and the phone keyboard, keys, audio on iOS, files and downloads, deploys that never serve old builds, build settings, storage, caches around backdrops, WebGL context loss, and the release test pass. Load before creating, porting or publishing a DrawnUI web app, together with the engine's own skill.
---
<!-- Copy of skills/drawnui-web-tweaks in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI web tweaks

Build web apps so the known browser traps never happen. Every rule exists because a shipped app hit it; apply all of them from the first version. Each rule is stated once for the browser, then per engine: **.NET** (Blazor and pure Wasm), **React**, **Rust**. "Engine does it" means no app code is needed, only don't fight it.

## 1. Version floor and starter

- One engine version on every head of the app. Never pin an older one in a sample or template.
- .NET: DrawnUi **1.10.9.14+ on .NET 10, 1.11.0.3+ on .NET 11**; start from `tpls/Wasm/EmptyCode` or `tpls/Blazor/EmptyCode` (import map, `Lock`, full-height CSS, version reload, storage bridge already in). Key handling without the browser's own action (rule 5) exists on the 1.11 line.
- React: npm `drawnui-react` **1.4.2+**, React 19.2; start from a plain Vite + React app, the repo's `samples/demo` is the reference.
- Rust: crate `drawnui` **1.8.4+** (`drawnui = "1.8"`), `drawnui-audio` **0.1.3+**; start from the repo's `templates/app`. Target `wasm32-unknown-emscripten` (emsdk 6), never `wasm32-unknown-unknown`.

## 2. Gestures mode

- Full-screen app or game that owns the screen: **Lock** (every touch stays on the canvas; no page scroll, bounce, iOS swipe-back, pull-down, text selection).
- Canvas inside a scrolling page or an iframe: **Enabled** (pans along the page's scroll axis scroll the page, the rest stays on the canvas).
- Decide per canvas when you create it. Engine does the rest in all three.
- .NET: `GesturesMode.Lock` / `Enabled`.
- React: `<Canvas Gestures="Lock">`; `Enabled` is the default. Controls that use their Down (slider, carousel) claim the touch, so Safari cannot steal an off-axis drag.
- Rust: `Ui::gestures(GesturesMode::Lock)`; `Enabled` is the default.

## 3. Page and canvas CSS

**Every web release, every browser and engine (.NET, React, Rust), including embedded widgets and games:** suppress native browser context menus throughout the DrawnUI interaction surface. Apply inside each iframe document and keep it in source templates so rebuilds retain it. CSS for touch callouts alone does not handle desktop right-click.

```js
// Bind once on mount. Use canvas or dedicated surface wrapper containing its overlays.
const suppressNativeMenu = event => event.preventDefault();
surface.addEventListener("contextmenu", suppressNativeMenu, { capture: true });
// On unmount, remove listener with same callback and capture flag.
```

Keep event propagation intact so DrawnUI handles custom menus. Leave ordinary page content and unrelated browser controls alone. Preserve keyboard access and use a scoped listener for native text fields that need clipboard menus. Browser-reserved overrides can bypass page listeners.

- Full-screen apps: `html, body { margin:0; height:100%; overflow:hidden }`, canvas `width:100%; height:100%; display:block`. Never a bare `100vh` on phones: it is the tallest viewport and the bottom goes under the browser bars. Where a viewport unit is needed, write `height:100vh; height:100dvh;` (dvh wins where supported).
- An app embedded in a page section (a tool under a landing hero): size its box from the visible height, `height:min(78vh, 760px); height:min(78dvh, 760px);`, and give it no `min-height` floor. A floor (520 px) makes the box taller than a phone held sideways (342 px), and the app is cut off whatever the visitor scrolls. Make the app itself fit short boxes instead: let a short canvas (`on_canvas_resized` / resize callback) drop decorative pieces, and a narrow one keep only the main controls (the rest stays in its menu).
- Viewport meta: `width=device-width, initial-scale=1`.
- Every page's canvas CSS carries `user-select:none; -webkit-user-select:none; -webkit-touch-callout:none; -webkit-tap-highlight-color:transparent;` from the first version, in every gestures mode. Without them a long press in iPhone Safari selects the canvas (blue frame) or opens the callout. The values match what the engines set, so they never fight; do not add focus-outline rules.
- .NET: pure Wasm canvas pre-boot style `touch-action:none; display:block` (the library replaces touch-action for `Enabled`).
- React: the `Canvas` takes the CSS box the app gives it (the engine sizes its backing store from the device-pixel box and redraws on resize), so the viewport-unit rule above applies: `height:100vh; height:100dvh;`, or no viewport unit at all: `html, body { height:100% }`, a flex column at `height:100%`, and a root with `flex:1; min-height:0` holding the `Canvas` at `height:100%`.
- Rust: the template canvas has `touch-action:none` and `100dvh`; the page loads `<app>.js` + `drawnui_host.js` of the same drawnui version and calls `DrawnUi.start({ canvas, create })`.

- An embedded app driven from outside controls (buttons or cards that `postMessage` into the iframe)
  stays in view while it takes the change: WebKit runs an off-screen iframe at about 1 frame a second, so
  a change sent while the iframe is scrolled away draws seconds later. On phones a tap on a control below
  the iframe often scrolls it away. After each `postMessage`, bring the iframe back into view when it is
  not fully visible (or make it sticky):
  ```js
  function show(){var r=wf.getBoundingClientRect();if(r.top<0||r.bottom>innerHeight)wf.scrollIntoView({block:r.height>innerHeight?"start":"nearest",behavior:matchMedia("(prefers-reduced-motion: reduce)").matches?"auto":"smooth"})}
  ```
  Test it in WebKit at phone width by tapping the controls below the iframe; Chromium keeps a same-origin
  iframe at full speed, so it never shows the delay.

## 4. Text input and the phone keyboard

- Use `SkiaEditor` for every text field: it drives a hidden real input, so phones show their keyboard, input methods (CJK, accents) compose, paste works. Engine does it in all three.
- Let the tap focus the field. iOS opens the keyboard only for focus given inside the touch event: never focus an editor only from a timer or after an `await`.
- Screens with fields: keyboard avoid on the page scroll so the focused field stays above the keyboard.
  - .NET / React: `SkiaScroll.AdaptToKeyboardAuto`.
  - Rust: `adapt_to_keyboard_auto(true)` + `adapt_to_keyboard_gap(16)` (off by default).
- Single-line fields end editing on the phone's return key; design forms for that (next field on Enter for a physical keyboard is the app's job).

## 4b. Fonts on buttons (.NET)

- A `SkiaButton` hands its own `FontFamily` (empty by default) to its caption, so a `SkiaLabel` style alone leaves button captions in the browser's fallback font. Style `SkiaButton.FontFamilyProperty` too, or set `FontFamily` on each button. Text fields work the same way: style `SkiaEditor.FontFamilyProperty` (React: a style with `TargetType: SkiaEditor`).

## 5. Keys

- A key the app uses must not also do the browser's action (Space / arrows scrolling the page, Alt opening a menu). A key the app does not use keeps the browser's action.
- .NET: every `OnKeyDown` / `OnKeyUp` handler that acts on a key calls `KeyboardManager.MarkKeyHandled`.
- React: in `KeyboardManager.Subscribe(down, char, up)`, call `preventDefault` on keys you use; skip keys owned by a focused page element (`IsOwnedByElement`, `IsInputMethodKey`).
- Rust: engine does it (only keys the app or engine navigation used are stopped).
- Games keep arrows: leave the canvas's arrow-key focus navigation off (.NET `DrawnView.ArrowsStartKeyboardNavigation`).
- Held keys: direction flag moved per frame, never one step per key down (browser key repeat is slow and delayed).

## 6. Audio on iOS

- Start sound only from a gesture; "AudioContext was not allowed to start" before the first tap is normal, never an error.
- Rust: engine does it with `drawnui-audio` 0.1.3+: it opens Web Audio in the first tap and comes back after a tab switch or screen lock on the next tap. No app code.
- Rust games with measured Web Audio underruns during long rendering frames can opt into
  `drawnui-audio` feature `web-long-buffer` (unreleased, check manifest first). Queue grows
  from 85 to 149 ms at 48 kHz. Compare playback gaps and input latency in foreground tab.
- .NET and React (the app's own Web Audio):
  - One `AudioContext` for music AND effects; music through `createMediaElementSource` on one reused `HTMLAudioElement`.
  - Every volume on a `GainNode`: iOS ignores `element.volume`.
  - Unlock: `context.resume()` and retry a pending `play()` on every gesture: `pointerup`, `touchend`, `click`, `keydown` (iOS counts the touch END). Unlock whether or not music is on.
  - Pause / resume the SAME element (popups, background); a new element needs a new gesture.
  - iOS ring/silent switch mutes Web Audio unless `navigator.audioSession.type = "playback"` is set (Safari 16.4+, guard `if (navigator.audioSession)`), before the first sound.

## 6b. Files and downloads

- iPhone Safari opens image blobs in a new tab and drops octet-stream downloads: export with `navigator.share({ files })` when `navigator.canShare({ files })` says yes, a download link otherwise.
- Fullscreen: request it only from a tap or key; iPhone refuses it, so read the fullscreen-changed callback instead of assuming it worked.

## 7. Deploys never serve old builds

Files with fixed names, cached without cache-control, are not checked again for hours (seen in Android Chrome tabs, Telegram WebViews, and a site behind a 4 h CDN cache). Every file the page loads needs a content-hashed name or a `?v=<hash>` stamp, changed each release. A stale engine script with a new wasm breaks the app.

- .NET: pure Wasm import map with fingerprinted names (`OverrideHtmlAssetPlaceholders`), `main.js` through it; otherwise `?v=<version>` on every unfingerprinted import. Import `drawnui-web.js` under ONE URL only. Two reloads, both in the starters' `AppHost.cs`:
  - **A, deployed version changed**: at startup compare this build's `Version` with the stored one; on a change store it and reload once, no prompt.
  - **B, newer version published**: read the latest version from the server (`version.json` written at publish, or the GitHub latest release `tag_name`) at start and every 30 min, fetched `no-store`; show "New version available - Reload / Later".
  - One session flag (`app.reloadedFor`) keeps them from looping. Raise `Version` every release.
- React: Vite hashes the bundles and the CanvasKit `.wasm` (engine imports it with `?url`). Files under `public/` (fonts, images, shaders) need a `?v=<content hash>` stamp in the build.
- Rust: stamp the glue's `"<app>.wasm"` reference with `?v=<hash>`, load `<app>.js?v=` and `drawnui_host.js?v=`, and set `window.duiAssetVersions = { path: hash }` before the host script so assets get `?v=` too.
- Server: entry files (`index.html`) `Cache-Control: no-cache`; hashed files `public, max-age=31536000, immutable`.
- Compression: serve prebuilt `.br` / `.gz` (nginx `brotli_static on; gzip_static on;`). After every deploy, `curl -sI -H "Accept-Encoding: br" <main .wasm URL>` shows `Content-Encoding: br`.

## 8. Build settings

- .NET: Release `RunAOTCompilation=true` (interpreter mode stutters on weak Android phones; bigger download is the accepted price), plus `WasmStripILAfterAOT`, `WasmNativeStrip`, `WasmBuildNative=true`. Fonts as static assets under `wwwroot/fonts/`, only the fonts used; `fonts.AddSymbols()` / `AddEmojis()` only when needed; missing glyphs through `FontFamilyFallback`, never by swapping characters.
- React: plain Vite; `await new DrawnUiBuilder()...BuildAsync()` before the first `Canvas` (loads CanvasKit and fonts). Optional `drawnUiStatic()` plugin from `drawnui-react/vite` writes crawlable HTML from the accessibility tree.
- Rust: in the APP's `.cargo/config.toml` (a dependency's config never applies): `-sSTACK_SIZE=1048576`, `-sSTACK_OVERFLOW_CHECK=1` (`=2` to diagnose), `MAX_WEBGL_VERSION=2`, `MODULARIZE`, `ALLOW_MEMORY_GROWTH`, no hand-listed `EXPORTED_FUNCTIONS`. Release profile `lto = "thin"`, `panic = "abort"`.

## 9. Storage

- Check a setting survives a reload before shipping, in Safari private mode too (storage calls must fail quietly there, never throw).
- .NET: the starters' `AppHost.Get` / `Set` over the `drawnApp` bridge inline in `index.html`. Every web head needs the bridge; without it every setting silently returns its default. Log that failure once.
- React: `localStorage` / IndexedDB directly, wrapped in try/catch.
- Rust: no engine API; `localStorage` through `emscripten_run_script` / `emscripten_run_script_string`, each call inside a JavaScript `try` (`drawnui-cross-platform-app-rust`, Saving data).

## 10. Caching around effects

- Same in all three: the shape that holds a `SkiaBackdrop` over live content gets `UseCache = None` (Rust `use_cache(None)`). A cached holder records the backdrop once and replays a frozen copy. The engine never changes the app's cache: the app sets it.
- Popups that zoom in: cache the popup content at the top, never the backdrop holder.

## 11. WebGL context loss

- Engine does it in all three: when the browser drops the canvas's GPU context (rotate, background, memory), frames stop, and on restore every GPU cache remakes itself. Don't keep your own GPU objects across frames without the engine's restore signal.

## 12. Release test pass (every web release)

On a real iPhone (Safari) and an Android phone (Chrome), plus desktop Chromium, read the console on each:
1. First load from a cleared cache, then a reload after a new deploy: new version shows.
2. **Context menu check on every web release.** Check deployed surface, including embedded version. Right-click both artwork and controls in desktop Chromium, Firefox and Safari. Check secondary click and keyboard menu commands where supported. Confirm no native browser menu, normal primary clicks and working app menus. Verify browser menu still works outside widget. Test long press (1 s) on real iPhone Safari and Android Chrome: no selection, callout, native menu or blue frame. Include supported WebViews. Desktop emulation cannot replace real iPhone check. Record any untested browser explicitly.
3. Double tap and long press on controls that use them; a sideways drag on a slider or carousel stays on it.
4. A text field: keyboard opens on tap, field stays visible, return key closes it.
5. Sound on first tap, music + effects together, volume changes the volume, sound back after a tab switch.
6. Rotate, send to background and return: canvas redraws, audio resumes.
7. Change a setting, reload: it is kept.
8. Export or share a file on the iPhone.

## 13. Search engines

- The canvas holds no text a crawler can read: write each screen's text into real HTML (DrawnUI for
  Rust, DrawnUI for .NET and DrawnUi.React: SEO Pre-render, `DRAWNUI_PRERENDER` / `PageMeta`, see the
  drawnui-rust, drawnui-blazor / drawnui-web-app and drawnui-react skills). The pre-render writes `robots.txt` and the
  sitemaps itself; a site in a folder needs `<base href="/app/">` (Vite `base`) with a trailing slash. Check the
  published pages with SiteCheck.
- **Keep crawlers off the wasm**: `robots.txt` at the origin's root with `Disallow: /*.wasm` (the
  app's path for an app under one). Google's renderer gives up
  on pages that pull megabytes of wasm ("Something went wrong" in the URL Inspection live test,
  "Crawl failed" in the Rich Results Test); without the wasm it reads the page's HTML text.
- One HTML page per screen, each with only its own text, a descriptive address and title, a sitemap
  and canonical links; the first page stays a few KB heavier at most.
- Share banner (`og:image`, 1200 x 630), loader picture and README banner: JPG (quality 85-90,
  progressive), never PNG; a PNG banner is several times heavier for the same look. When the app
  draws its own banner with Skia, encode it as JPEG. PNG only for favicons and icons.
- Test after every publish with Search Console URL Inspection ("Test live URL") and the Rich
  Results Test.
