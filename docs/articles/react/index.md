---
ogImage: "https://drawnui.net/images/react-banner.jpg"
description: "DrawnUI for React draws your React UI on a canvas with Skia (CanvasKit): layouts, lists, gestures, animations and shaders, composed in JSX."
title: "React Canvas UI with Skia and CanvasKit"
---

# DrawnUI for React

![DrawnUI for React: Hello app in desktop browsers, on iPhone and on Android](../../images/react-banner.jpg)

DrawnUI for React is the DrawnUI engine in TypeScript, running on [CanvasKit](https://skia.org/docs/user/modules/canvaskit/) (Skia compiled to WebAssembly) in the browser. React composes the control tree through a custom `react-reconciler` renderer. React never touches the canvas: it creates, updates and removes engine controls, and the engine measures, arranges and paints them.

The package is stable since version 1.0, on [npm](https://www.npmjs.com/package/drawnui-react).

- Source: [github.com/DrawnUi/DrawnUi.React](https://github.com/DrawnUi/DrawnUi.React)
- Live demo: [helloreact.drawnui.net](https://helloreact.drawnui.net)
- Agent skill: [drawnui-react/SKILL.md](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-react/SKILL.md)

## Install

```bash
npm i drawnui-react react react-dom
```

`drawnui-react` gives you the React tags plus the engine types, `drawnui-react/core` the engine alone. CanvasKit's `.wasm` is referenced with a `?url` import, so a bundler that understands it (Vite) is required.

To start a new app, copy the starter template [`tpls/React/EmptyCode`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls/React/EmptyCode): a Vite + React app with the canvas, fonts and startup already wired. Run `npm install` and `npm run dev`, then build your UI in `src/MainPage.tsx`.

## Usage

```tsx
await Super.UseDrawnUi()
  .ConfigureFonts((fonts) => fonts.AddFont("fonts/OpenSans-Regular.ttf", "FontText"))
  .BuildAsync();

<Canvas BackgroundColor={Colors.DarkSlateBlue} RenderingMode="Accelerated" Gestures="Enabled">
  <SkiaStack Spacing={8} Padding={new Thickness(16)} VerticalOptions="Center">
    <SkiaLabel Text="Hello World" FontSize={32} TextColor={Colors.White} HorizontalOptions="Center" />
    <SkiaButton Text="Tap me" ApplyEffect="Ripple" HorizontalOptions="Center" Tapped={() => setCount((c) => c + 1)} />
  </SkiaStack>
</Canvas>
```

## What it shares with DrawnUi.Net

The goal is the same API surface as the .NET version: same control names, same PascalCase property names, same measure/arrange/paint contract, so documentation transfers.

What you can use today:

- **Layouts**: `SkiaLayout` in Absolute, Column, Row, Wrap, Grid and Masonry, with the `SkiaStack`, `SkiaRow`, `SkiaLayer`, `SkiaWrap`, `SkiaGrid` and `SkiaMasonry` aliases, and `SkiaDecoratedGrid`. Long lists recycle their cells.
- **Scrolling**: `SkiaScroll` with headers, footers, `SkiaScrollBar`, pull to refresh (`RefreshIndicator`) and snapping.
- **Text**: `SkiaLabel` with spans, `SkiaRichLabel` with markdown, and `SkiaEditor` for drawn text input.
- **Shapes and images**: `SkiaShape`, `SkiaImage`, `SkiaImageTiles`, `SkiaSvg`, gradients, shadows and shader effects.
- **Controls**: `SkiaButton`, `SkiaHotspot`, `SkiaSwitch`, `SkiaCheckbox`, `SkiaRadioButton`, `SkiaSlider` and `SkiaProgress`, in the Default, Cupertino, Material, Material3 and Windows looks.
- **Carousels and panels**: `SkiaCarousel`, `SkiaShaderCarousel` and `SkiaDrawer`.
- **Animation**: `SkiaLottie`, `SkiaGif`, `SkiaSprite`, `SkiaSpriteSet`, animators and transforms.
- **Apps and games**: `SkiaShell` navigation (pages, popups, modals, toasts), `DrawnGame`, `KeyboardManager` and styles (`ConfigureStyles`).
- **Input**: taps and pans. Every mouse button taps, with the button in `e.Parameters.Event.Pointer`, and `ContextMenu` on any control (and on `<Canvas>`) takes the right-click menu request, with the same handler shape as on the .NET web heads.
- **Accessibility**: an ARIA overlay like DrawnUi.Blazor's.

Caching follows the .NET model: `UseCache` takes the same values. `Operations` records an `SkPicture` and replays it, `Image` snapshots an offscreen surface, `ImageDoubleBuffered` keeps the last cache while a new one is produced, and `ImageComposite` keeps its offscreen surface between records and repaints only the children that changed plus the siblings they overlap. On an accelerated (WebGL) canvas the offscreen surface lives on the GPU, so `Image` and `GPU` caches both stay on the graphics card.

## Samples

- **Demo app**: [helloreact.drawnui.net](https://helloreact.drawnui.net), one page per feature, source in the repository.
- **Snippets**: more DrawnUI snippets you can run and edit right in the browser at [drawfiddle.com](https://drawfiddle.com).

The demo app lives in [`samples/demo`](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/demo): one React app with one `<Canvas>`, and a `SkiaShell` whose root menu opens a page per feature. To run it locally:

```bash
git clone https://github.com/DrawnUi/DrawnUi.React
cd DrawnUi.React
npm install
npm run dev   # http://localhost:5173
```

Startup, fonts and routes are in [`samples/demo/main.tsx`](https://github.com/DrawnUi/DrawnUi.React/blob/master/samples/demo/main.tsx), the pages in [`samples/demo/pages`](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/demo/pages). Every page is a deep link on the live site:

| Page | What it shows |
|---|---|
| [Recycled cells](https://helloreact.drawnui.net/#/cells) | 100 000 items in a `SkiaScroll`, recycled templated cells |
| [Uneven cells](https://helloreact.drawnui.net/#/uneven) | Rows of different heights, `MeasureVisible`, LoadMore at both ends |
| [Images](https://helloreact.drawnui.net/#/images) | `SkiaImage`: every `TransformAspect`, alignment, clipping |
| [SVG](https://helloreact.drawnui.net/#/svg) | `SkiaSvg`: file and inline sources, `TintColor` |
| [Shapes](https://helloreact.drawnui.net/#/shapes) | `SkiaShape`: rectangle, circle, arc, polygon, path, strokes, clipping |
| [Text](https://helloreact.drawnui.net/#/text) | `SkiaLabel`: wrapping, `MaxLines`, spans, weights, glyph fallback |
| [Layouts](https://helloreact.drawnui.net/#/layouts) | Absolute, Column, Row, Wrap and Grid layouts |
| [Common Controls](https://helloreact.drawnui.net/#/looks) | Switch, checkbox, radio, progress, slider, button in every platform look |
| [Carousel & Drawer](https://helloreact.drawnui.net/#/snapping) | `SkiaCarousel` and `SkiaDrawer` |
| [Lottie & GIF](https://helloreact.drawnui.net/#/animations) | `SkiaLottie` and `SkiaGif` |
| [Shell](https://helloreact.drawnui.net/#/shell) | `SkiaShell`: page transitions, popups, modals, toasts |
| [Editor](https://helloreact.drawnui.net/#/editor) | `SkiaEditor`: caret, selection, password, multiline |
| [Keyboard Input](https://helloreact.drawnui.net/#/keyboard) | `KeyboardManager` key events |
| [SkiaScroll](https://helloreact.drawnui.net/#/scroll) | Headers, footers, scroll bars, pull to refresh, snapping |
| [Shaders](https://helloreact.drawnui.net/#/shaders) | `SkiaShaderEffect` and shader slide transitions |
| [Sprites](https://helloreact.drawnui.net/#/sprites) | `SkiaSprite` sheets and a keyboard-driven `SkiaSpriteSet` |
| [Transforms](https://helloreact.drawnui.net/#/transforms) | Rotation, scale, skew, translation, with hit-testing through them |
| [Drag to reorder](https://helloreact.drawnui.net/#/reorder) | List row lifted and dragged, reordering live |
| [Pong](https://helloreact.drawnui.net/#/pong) | `DrawnGame`: the .NET Pong sample ([source](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/demo/pages/pong)) |
| [Accessibility](https://helloreact.drawnui.net/#/a11y) | ARIA overlay: roles, labels, live regions, keyboard |

The pages describe DrawnUi features rather than React ones, and most are ports of the .NET samples, so the same code reads the same on both sides.

The same app, with the same pages, the same look and the same structure (a catalog, a root menu and one class per page), exists for .NET too, so you can compare a page line by line across platforms:

- .NET MAUI: [`src/Maui/Samples/HelloMaui`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Maui/Samples/HelloMaui), navigated by DrawnUi.Maui's own `SkiaShell`.
- WPF: [`src/Wpf/Samples/HelloWpf`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wpf/Samples/HelloWpf).

## Games

You can write games with DrawnUI for React the same way you would in .NET. DrawnUI gives you a convenient base for it, `DrawnGame`: a layout that runs your game loop, calls your code once per frame with the time that passed since the previous frame, and hands you the keys the player presses. You create your sprites once, move them on every frame, and the engine takes care of drawing, caching and input.

Want to see it in action? The demo includes Pong, ported line by line from the .NET sample. [Play it here](https://helloreact.drawnui.net/#/pong), then open [the game's code](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/demo/pages/pong) and [the page that puts it on screen](https://github.com/DrawnUi/DrawnUi.React/blob/master/samples/demo/pages/PongPage.tsx). The engine side is [`DrawnGame.ts`](https://github.com/DrawnUi/DrawnUi.React/blob/master/src/controls/DrawnGame.ts).

## SEO Pre-render

> **Since drawnui-react 1.5.0.**

Canvas text is invisible to crawlers. SEO Pre-render writes HTML page for each exported `SkiaShell` screen at build time: its text, title, description, canonical, link preview tags, links to other pages, `sitemap.xml` and `robots.txt`. Full rules: [Make web app content discoverable by search engines](../web-search-engines.md).

1. **Page data on shell** (all optional; names match .NET and Rust):

```tsx
<SkiaShell Routes={ROUTES} Titles={TITLES} PageMeta={{
  "": { Title: "Canvas UI demo" },
  pong: { Address: "react-pong-game", Title: "Pong game in React", Image: "og/pong.jpg",
          ImageAlt: "Pong on a canvas", Description: "..." },
  item: { Export: false },
}}>
```

Add `AppTitle="My app"` on `SkiaShell` so browser tab title follows screen. Address defaults to nav title as ASCII words joined by `-`. `Export: false` for private, onboarding and screens that need arguments.

2. **Startup and content in module without DOM code** (`app.tsx`: `export async function Startup()`, `export function AppContent()`); `main.tsx` mounts `<Canvas><AppContent /></Canvas>`. Components the run draws guard `document` / `window` (`typeof document !== "undefined"`).

3. **`prerender.tsx`**:

```tsx
import { RunPrerenderIfRequested } from "drawnui-react/prerender";
import { AppContent, Startup } from "./app";

await Startup();
await RunPrerenderIfRequested("My app", () => <AppContent />);
```

4. **`vite.config.ts`**:

```ts
import { drawnUiPrerender } from "drawnui-react/vite";

plugins: [react(), drawnUiPrerender("prerender.tsx")]
```

5. **Build**:

```bash
DRAWNUI_PRERENDER=dist DRAWNUI_SITE_URL=https://example.com/ npx vite build
```

Without `DRAWNUI_PRERENDER` build is unchanged. Site in folder (`https://example.com/app/`) sets Vite `base: "/app/"` (trailing slash, same origin), otherwise run stops with error saying so. Run happens in Node with CanvasKit, no browser; app files (fonts, images) are read from built folder, remote ones arrive empty.

Route whose page throws while built, or that never opens within 300 frames, stops run before writing (`route "x" did not open: <error>`). Same HTML, checks (exit code 1 before writing anything), robots and sitemap rules and clean-address history as .NET and Rust. In code: `RunPrerender({ title, content, out, siteUrl, width, height })` returns one `PrerenderPage` per page and throws `PrerenderError`. Single-page apps without shell keep using `drawnUiStatic` plugin.

Example: [Pong in HelloReact](https://helloreact.drawnui.net/react-pong-game/). Share cards: [Share cards for web apps](../web-share-cards.md).

## Page lifecycle

Since drawnui-react 1.6.0, SkiaShell pages, popups, modals and toasts get `OnAppearing`, `OnAppeared`, `OnDisappearing`, `OnDisappeared` and `OnRemoved`, same calls as DrawnUI for .NET (`IVisibilityAware`). In JSX content:

```tsx
function Player() {
  useShellLifecycle({
    OnAppeared: () => video.play(),
    OnDisappeared: () => video.pause(),
    OnRemoved: () => stream.close(),
  });
  // ...
}
```

Engine controls (`drawnui-react/core`) implement the same methods.

- `OnRemoved` comes once, when the view leaves its stack for good: a popped page (also `PopToRoot` / `PopTabToRoot`), a closed popup, modal (also dragged down) or toast. It comes after the exit animation and `OnDisappearing`, before disposal.
- A page that is only covered, or a tab switch, gets `OnDisappeared`, never `OnRemoved`.
- A handler that throws is logged, and navigation goes on.

More: [Page lifecycle](../page-lifecycle.md).

## Images that load again

Since drawnui-react 1.7.0, a picture that fails to load is tried again by itself:

```tsx
<SkiaImage Source={url} RetryLoading={3} />
```

- Up to 3 more tries, waiting 1 s, 4 s, then 15 s after each failure. Default 1; 0 turns it off; -1 keeps trying until the source changes.
- Every control showing the same source shares one timer and one request. A waiting image shows its picture as soon as any other image loads the same source.
- `Error` runs once per failed try, `HasError` gives the state.
- When the browser comes back online, every failed picture loads again, whatever the value.

Same rules in .NET and Rust: [Image loading and retry](../images-retry.md).

## Talking to the page (Fiddle API)

Since drawnui-react 1.6.0, `import { Fiddle } from "drawnui-react"` gives the same embed API as DrawnUI for .NET and Rust, so one embedding page serves every engine.

```tsx
const count = Fiddle.Query.Int("count", 5);       // ?count=8
Fiddle.Emit("buy", { plan: "premium" });
const off = Fiddle.OnMessage((name, data) => { /* from the page */ });
Fiddle.Load("https://example.org/data.json", json => { /* ... */ }, err => { /* ... */ });
```

- **Query**: `Text`, `Int`, `Double`, `Bool`, `Csv`, `List`; URL parameters, any case.
- **Events out**: `Emit` posts `{ fiddle, app, data }` to the embedding page (JSON up to 4 KB) and raises a `fiddle` CustomEvent on `window`.
- **Messages in**: `OnMessage` receives `iframe.contentWindow.postMessage({ fiddle: name, data }, "*")` from the parent page without a reload; `ready` and `open` are the host's own names and are not delivered. It returns an unsubscribe function.
- **Loads**: `Load` takes https only, answers up to 256 KB.
- **Links**: `Open(url)`: embedded, the page gets `{ fiddle: "open", url }`; on its own, the app navigates.
- **Ready**: `{ fiddle: "ready" }` goes once after the first complete frame; `HoldReady()` / `Ready()` delay it.

## Still in progress

Work continues control by control against the .NET sources. Not there yet:

- **Gestures**: long press, hover and two-finger pinch.
- **Recycling beyond one column**: lists in a single column reuse their cells, while templated rows, grids and wraps still create every item.
- **Controls**: `SkiaViewSwitcher`, `SkiaTabsSelector`, `SkiaWheelPicker`, `SkiaSpinner` and `SkiaCachedStack`.

## Caches in the browser

A cache is recorded once, when its content changes, and then replayed on every following frame, so the work lands only on the frames where something actually changed. DrawnUi.React does this on the browser's main thread, inside the frame that needs the cache, exactly like DrawnUi.Blazor and DrawnUi.Web (pure WebAssembly): WebAssembly in the browser runs on one thread. On native heads, DrawnUI for .NET can also record caches on background threads while the screen keeps drawing.
