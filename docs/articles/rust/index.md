---
title: "Cross-Platform Rust GUI: Desktop, Mobile and Web"
description: "Build rich, fluid UI in Rust from one source for Windows, macOS, Linux, Android, iOS and the browser. Every control drawn by Skia: lists, animations, shaders."
ogTitle: "DrawnUI for Rust: cross-platform GUI drawn with Skia"
ogImage: "https://drawnui.net/images/rust-banner.jpg"
jsonLd: '{"@context":"https://schema.org","@type":"SoftwareSourceCode","name":"DrawnUI for Rust","description":"UI engine for Rust GUI apps: every control drawn by Skia, one Rust source for Windows, macOS, Linux, Android, iOS and the browser.","url":"https://drawnui.net/articles/rust/","codeRepository":"https://github.com/DrawnUi/DrawnUi.Rust","programmingLanguage":"Rust","runtimePlatform":["Windows","macOS","Linux","Android","iOS","WebAssembly"],"license":"https://opensource.org/licenses/MIT","image":"https://drawnui.net/images/rust-banner.jpg","author":{"@type":"Person","name":"Nick Kovalsky","url":"https://taublast.github.io/about/"}}'
---

# DrawnUI for Rust: Cross-Platform GUI

![DrawnUI for Rust: Hello app on a desktop window, in a browser and on phones, and Dungeon Run game](../../images/rust-banner.jpg)

**Build rich, fluid UI by drawing it, from one Rust source, on every screen.** DrawnUI for Rust is a UI engine for Rust GUI apps: every control is painted by [Skia](https://skia.org) on one hardware-accelerated canvas, on Windows, macOS, Linux, iOS, Android and in the browser (WebAssembly). Layouts, smooth lists, animations, shaders, 3D transforms, gestures, keyboard and screen readers come built in, and your app shows the same pixels on a phone, a desktop and a web page.

The `drawnui` crate is MIT licensed and stable since version 1.0, on [crates.io](https://crates.io/crates/drawnui).

- Source: [github.com/DrawnUi/DrawnUi.Rust](https://github.com/DrawnUi/DrawnUi.Rust)
- Crate: [`drawnui`](https://crates.io/crates/drawnui) · API docs: [docs.rs/drawnui](https://docs.rs/drawnui)
- Agent skill: [drawnui-rust/SKILL.md](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-rust/SKILL.md)
- Porting a .NET DrawnUI app to Rust: [drawnui-port-net-to-rust/SKILL.md](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-port-net-to-rust/SKILL.md)

## Try in browser

Everything below is DrawnUI for Rust compiled to WebAssembly: open one and use it, nothing to install.

<div class="try-cards">
<a href="https://hellorust.drawnui.net"><img src="../../images/rust-try-hello.jpg" alt="DrawnUI Hello app in a browser" width="640" height="400" loading="lazy"><span><b>Hello app</b><br><small>One page per feature, same app on desktop and phones</small></span></a>
<a href="https://run.drawnui.net"><img src="../../images/rust-try-dungeon.jpg" alt="Dungeon Run game" width="640" height="400" loading="lazy"><span><b>Dungeon Run</b><br><small>3D runner drawn with SkMesh</small></span></a>
<a href="https://cpc.drawnui.net"><img src="../../images/rust-try-cpc.jpg" alt="DrawnCPC emulator, Find Software screen" width="640" height="400" loading="lazy"><span><b>DrawnCPC</b><br><small>Amstrad CPC 6128 emulator: 20,000+ games, demos and music</small></span></a>
<a href="https://add3d.drawnui.net"><img src="../../images/rust-try-add3d.jpg" alt="3D gallery: globe with pins" width="640" height="400" loading="lazy"><span><b>3D gallery</b><br><small>Real 3D models inside app screens</small></span></a>
</div>

Source: [Hello app and Dungeon Run](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples), [DrawnCPC](https://github.com/taublast/DrawnCPC). More in [Samples](#samples) below.

## Why DrawnUI for Rust

- **Complete UI engine, ready to use.** Rendering, layouts, gestures, a full set of UI controls and the building blocks to make your own: everything you need to create pixel-perfect apps, out of the box.
- **Same pixels everywhere.** Every control is drawn by Skia, so your app looks the same on a phone, a desktop and a web page.
- **Smooth by design.** No garbage collector, so a scroll or an animation runs without collection pauses. Caches keep finished parts of the screen as pictures or GPU textures and draw them again instead of repainting them.
- **Fast on the web.** Your code and Skia live in one WebAssembly module and talk directly, with no JavaScript in between.
- **Fluent and familiar.** Plain Rust builders: compose the controls, `observe` your state, handle a tap in one line.
- **Accessible.** Screen readers on every platform, keyboard navigation with a focus ring, values a screen reader reads and changes.
- **AI-ready.** Ready-made AI skill teaches Claude Code, Codex, Cursor and other coding agents to build DrawnUI apps the right way, from the first `cargo new` to the browser and Android builds.
- **Nothing to set up.** Add one dependency. Skia comes prebuilt for your platform.

## Install

```bash
cargo add drawnui
```

Or by hand, in your `Cargo.toml`:

```toml
[dependencies]
drawnui = "1.0"
```

`"1.0"` takes the newest 1.x release; `cargo update` moves a project to a newer one.

That is the only dependency. The first build downloads Skia prebuilt for your platform from [DrawnUi/rust-skia's releases](https://github.com/DrawnUi/rust-skia/releases), so there is nothing else to install for the desktop. Use Skia's own API through `drawnui::skia`, and do not add `skia-safe` to the app: a program links one Skia.

To start a new app, copy the starter template [`templates/app`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/templates/app): an empty app with an icon, assets, a web page and build scripts for the desktop, the browser and Android. The browser and Android builds need a few link settings in `.cargo/config.toml`; the [repository README](https://github.com/DrawnUi/DrawnUi.Rust#getting-started) lists them per platform.

## First app

A counter: a label that shows your state and a button that changes it.

```rust
use drawnui::prelude::*;

#[derive(Default)]
struct App {
    count: i32,
}

fn build(_app: &mut App) -> Build<SkiaLayout> {
    SkiaLayout::column()
        .spacing(16)
        .horizontal_options(LayoutOptions::Center)
        .vertical_options(LayoutOptions::Center)
        .children((
            SkiaLabel::new("Hello World").font_size(32).text_color(Color::WHITE),
            SkiaLabel::new("")
                .text_color(Color::WHITE)
                .observe(|me, app: &App| me.set_text(format!("Tapped {} times", app.count))),
            SkiaButton::new("Tap me").on_tapped(|_me, app: &mut App, _cx| app.count += 1),
        ))
}

fn main() {
    drawnui::run("MyApp", || {
        Box::new(Ui::new(App::default(), build).background(Color::from_rgb(18, 18, 24)))
    });
}
```

Text uses the system font here. To ship your own, add `.font("Default", "assets/OpenSans-Regular.ttf")` to `Ui::new(...)` and put the file in `assets`; a browser build always needs one.

The tree is built with builders in the style of DrawnUI's [fluent C# API](../fluent-extensions.md): compose the controls, `observe` your app state to update a control, handle a tap in one line.

## What it shares with DrawnUi.Net

The same controls, the same rules and the same measure / arrange / paint contract as DrawnUI for .NET and DrawnUI for React, with Rust names (`font_size` for `FontSize`), so the documentation transfers. [`PARITY.md`](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/PARITY.md) lists every control and feature and where it differs from .NET.

What you can use today:

- **Layouts**: Absolute, Column, Row, Wrap, Grid and decorated grids; templated lists with recycling and virtualization; render transforms, opacity, clipping, z-index.
- **Controls**: shapes, labels and rich text, buttons, an editor with IME, scroll with scroll bars and pull to refresh, carousels (also with shader transitions), drawer, shell (pages, tabs, popups, modals, toasts), switch, checkbox, radio buttons, slider, progress, backdrop blur.
- **Media**: images (decoded off the frame thread), image tiles, SVG, GIF, Lottie, sprites, SkSL shader effects and transitions, SkMesh (your own vertex and fragment programs).
- **Caching**: every DrawnUI cache type: `Operations`, `OperationsFull`, `Image`, `GPU`, `ImageDoubleBuffered` (bitmaps made on background threads on the desktop) and `ImageComposite`. A lost GPU context comes back on its own.
- **Input**: tap, pan, fling, long press, hover, context menu, mouse wheel and touchpad, keyboard and focus.
- **Accessibility**: screen readers on every platform, keyboard navigation with a focus ring, values a screen reader reads and changes. See [Accessibility](#accessibility) below.
- **Animation**: value, range, spring, ping-pong, pendulum and ripple animators, timers.

## Accessibility

Drawn controls reach screen readers and the keyboard on every platform, with no work from the app for the common cases. The engine keeps one list of what is on screen: each control that has a role, with its name, its place on screen (through transforms and scrolling), its state or value, in reading order. Each platform gets it its own way:

| Platform | How | Screen readers |
|---|---|---|
| Windows | UI Automation | Narrator, NVDA |
| macOS, iOS | VoiceOver accessibility | VoiceOver |
| Linux | AT-SPI | Orca |
| Android | the activity's view | TalkBack |
| Browser | an ARIA overlay of invisible elements over the canvas | NVDA, JAWS, VoiceOver, TalkBack |

What people get:

- **Names, roles and states**: a button is read with its caption, a switch with its state. A card titled by its own text is read once, not twice. A control that cannot be used right now is read as unavailable.
- **Values**: a slider or progress bar is read as a name and a value ("Volume, 65", "Download, 65%", "Price range, 20 – 80"), and a screen reader can move a slider or set its value.
- **Actions**: a screen reader presses a control, scrolls it into view when it moves to it, and pages a scroll with its own gestures on iOS and Android. When a page closes, the reader moves to the next control instead of going silent.
- **Keyboard**: on the desktop, Tab and Shift+Tab walk the controls in reading order with a focus ring, Enter and Space press, the arrow keys move a slider or move inside a group (a list, a toolbar, a grid), Escape leaves. In the browser the page's own Tab order and focus ring apply.
- **Selectable text**: a label with `accessibility_text_selectable` can be selected and copied, with the mouse or a long press.

What an app does:

- Name every control that has no text of its own by what it controls: `.accessibility_label("Wi-Fi")` on a switch, `"Volume"` on a slider.
- Give a container a role (`Aria::LIST`, `Aria::TOOLBAR`...) when it is a group: it becomes one Tab stop and the arrow keys move inside it.
- Mark a status text with `accessibility_live("polite")` to have it read when it changes.

These are the same rules as in DrawnUI for .NET, see [Accessibility](../advanced/accessibility.md). The [Accessibility page](https://hellorust.drawnui.net/#/a11y) of the demo shows them, and [`ACCESSIBILITY.md`](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/ACCESSIBILITY.md) in the repository has the details and where each platform was checked.

## Desktop, Mobile and Web

| Platform | Graphics | Skia prebuilt for |
|---|---|---|
| Windows | OpenGL | x64, ARM64 |
| macOS | Metal, paced by the display | Apple silicon, Intel |
| Linux | OpenGL, X11 and Wayland | x64, ARM64 |
| iOS | Metal, 120 Hz on ProMotion screens | devices, simulator |
| Android | Vulkan, with OpenGL ES as the fallback | arm64, armv7, x86_64, x86 |
| Browser | WebGL2 (`wasm32-unknown-emscripten`) | all browsers with WebGL2 |

### Desktop GUI: Windows, macOS and Linux

A desktop build is a plain Rust program with its own window. The mouse hovers, right-clicks and scrolls with the wheel or the touchpad, context menus and dropdowns open as popup windows that can reach past the app's edge, and Tab, the arrows, Enter and Escape move through every control, list, menu and dialog. [DrawnCPC](https://cpc.drawnui.net) shows a full desktop app: menu bar, settings, tool screens.

#### Shipping a Windows app

`cargo build --release` puts your exe into `target/release`. Ship it with your `assets` folder and three files of Microsoft's C++ runtime next to it, because many PCs don't have them yet:

- `msvcp140.dll`
- `vcruntime140.dll`
- `vcruntime140_1.dll`

You have them in your Visual Studio folder, under `VC\Redist\MSVC\<version>\x64\Microsoft.VC<number>.CRT` (`arm64` for Windows on ARM). Microsoft allows apps to carry these copies. If your app has an installer, it can install Visual C++ Redistributable instead. The rest is part of Windows 10 and 11.

Keep the runtime dynamic, as Rust sets it by default: prebuilt Skia does not link with `+crt-static`.

### Mobile UI: Android and iOS

The same source builds an Android app (a GameActivity packed with Gradle) and an iOS app. Touch gets fling scrolling, pull to refresh, carousels, drawers and recycled lists of 100 000 items; the editor brings up the on-screen keyboard; TalkBack and VoiceOver read every control. The starter template builds for Android, and [Net Connect](https://github.com/taublast/DrawnVpnClient) ships on Android and iOS from one Rust source.

Drawn UI holds its own against native widgets. On a mid-range Android phone at 90 Hz, a shop app with 3000 products and photos, built with DrawnUI for Rust 1.8.4 and with UI written in Rust and compiled to Jetpack Compose, measured over the same scripted flings (medians of 3 runs and 20 cold starts per app):

- **13% faster start**: first content on screen 320 ms after the app window appears, against 367 ms.
- **7% more frames drawn** while scrolling: 1426 against 1331.
- **Slowest 1% of frames twice as fast**: 11.0 ms against 21.9 ms; slowest frame in all 3 runs 32.7 ms against 43.7 ms.
- **Photos in place in 99.9% of frames** when scrolling back, against 99.5%.

### Web: Rust GUI in the browser

In the browser your code and Skia live in one WebAssembly module and call each other directly, with no JavaScript in between. The [repository README](https://github.com/DrawnUi/DrawnUi.Rust#web-build-size) lists the web build size. Try it: [hellorust.drawnui.net](https://hellorust.drawnui.net) is the demo app, built for the web from the same code as the desktop.

#### Search engines

Drawn app's text lives in canvas, so crawler sees empty page. SEO Pre-render (since drawnui 1.8.6, 1.8.7 recommended: it keeps home page title from your page template unless `page_meta` sets one) writes HTML page for each exported `SkiaShell` screen. Build web app, then run desktop build once on its output:

```bash
DRAWNUI_PRERENDER=./dist DRAWNUI_SITE_URL=https://example.org/ cargo run --release
```

**Windows**: DrawnUI desktop app is GUI program, so PowerShell's `& app.exe` returns at once while pre-render is still writing. In build script use `Start-Process app.exe -Wait -NoNewWindow`.

```rust
SkiaShell::new(/* ... */).page_meta([
    ("", PageMeta::default().title("Cross-platform Rust GUI demo")),
    ("pong", PageMeta::new("rust-pong-game").title("Pong game in Rust GUI")
        .image("assets/og/pong.jpg").image_alt("Pong game drawn in Rust GUI")),
    ("settings", PageMeta::default().export(false)),
])
```

- **Needs** `SkiaShell` with routes in history (desktop build runs same routes headless). Addresses: ASCII words joined by `-`; title without ASCII letters needs explicit address.
- **Output**: page per exported route with its text, title, description, canonical, link preview tags and links, plus `sitemap.xml` and `robots.txt` (`Disallow: /*.wasm` with site's folder). Browser tab title follows screen (`SkiaShell::page_title`). Site in folder (`/app/`) needs `<base href="/app/">` with trailing slash, on same origin, otherwise run stops with error saying so. Problems stop run before it writes, exit code 1; each run prints one line per page with status.
- **Limits**: virtualized lists give rows drawn, custom-painted text is not seen, screens that need arguments use `export(false)`; set descriptions on important routes.
- **Since drawnui 1.8.8**: `image_alt`, `export`, checks before writing, clean addresses in app, site-folder links, tab title.
- Full guide: [Make web app content discoverable by search engines](../web-search-engines.md); cards: [Share cards for web apps](../web-share-cards.md). Example: [Pong in HelloRust](https://hellorust.drawnui.net/rust-pong-game/).

### Sound

Every sound in an app (effects, voices, music, sound made in code) plays through the [`drawnui-audio`](https://crates.io/crates/drawnui-audio) crate, with one code path for Windows, macOS, Linux, iOS, Android and the browser. No per-platform players to write.

```toml
drawnui-audio = "0.1"
```

```rust
use drawnui_audio::{Audio, Layout, Note, Sample};

let audio = Audio::open()?;                                           // keep it in the app state
let click = Sample::decode(include_bytes!("../assets/click.wav"))?;   // WAV, MP3, OGG, FLAC
audio.play(&click, Note::default());

let tone = Sample::from_frames(frames, Layout::Mono, 44100);          // sound made in code (f32 frames)
audio.play(&tone, Note { volume: 0.8, ..Note::default() });
```

- **Open `Audio` once when the app starts**, before the first tap, and keep it. Browsers unlock sound on a tap, click or key only for an output that already exists (iOS Safari keeps an output opened later silent), so never open it lazily on the first sound.
- **Browser**: sound starts after the user's first tap, click or key; `Audio::open` works before it.
- **Phones**: pause it with the app (`on_visibility_changed` + `audio.set_paused(!visible)`).
- **Linux**: builds need `libasound2-dev`.

### Maps

[`drawnui-maps`](https://crates.io/crates/drawnui-maps) add-on draws OpenStreetMap maps on desktop, Android, iOS and web: pan, pinch, fling and fly-to, pins with any control as icon, route lines and areas, keyboard and screen reader support, tiles cached on disk. Setup and API: [drawnui-maps README](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/drawnui-maps).

### Talking to the page (Fiddle API)

Since drawnui 1.8.11, `Fiddle` (in the prelude) lets an app read values from its address, send events to the page that embeds it, take messages from that page and load JSON. Same names and same messages as DrawnUI for .NET `Fiddle` and DrawnUi.React, so one embedding page serves every engine.

```rust
let q = Fiddle::query();
let city = q.text("city", "Belgrade");   // ?city=London
let count = q.int("count", 3);

Fiddle::emit("buy", drawnui::serde_json::json!({ "plan": "gold" }))?;

Fiddle::on_message(|app: &mut App, cx, name, data| {
    // page: iframe.contentWindow.postMessage({ fiddle: "theme", data: "dark" }, '*')
});

Fiddle::load("https://example.org/data.json",
    |app: &mut App, cx, json| { /* serde_json::Value */ },
    |app: &mut App, cx, error| { /* "HTTP 404", "bad JSON: ..." */ })?;
```

- **Query**: `text`, `int`, `double`, `bool`, `csv`, `list`, `has`, `keys`. In the browser it comes from page address; on desktop and phones from launch argument (`"?a=1"` or `--query=a=1`), else from `DRAWNUI_QUERY` variable.
- **Events out**: in the browser `postMessage` to embedding page; on desktop and phones the handler set with `Fiddle::on_emit`.
- **Loads**: https, answers up to 256 KB, 32 at a time. In the browser the page fetches them (server allows page's origin); on desktop and phones the app fetches them directly with feature `http`.
- **More**: `Fiddle::open(url)` opens a link, `Fiddle::hold_ready()` / `Fiddle::ready()` delay the "ready" signal until a picture has loaded, `Fiddle::mode()` tells `"wasm"` from `"native"`.
- Data up to 4 KB as JSON, names 1 to 64 characters.

Full reference: the [drawnui-rust skill](https://hellorust.drawnui.net/skills/drawnui-rust/SKILL.md), section "Talking to the page and the outside (Fiddle API)".

## Samples

- **Demo app**: [hellorust.drawnui.net](https://hellorust.drawnui.net), one page per feature, source in the repository.
- **Game**: [Dungeon Run](https://run.drawnui.net), source in [`examples/dungeon`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples/dungeon).
- **Emulator**: [DrawnCPC](https://cpc.drawnui.net), Amstrad CPC 6128 emulator with catalogue of CPC games, demos and music: desktop menu bar with keyboard navigation, popup windows, settings kept on desktop and web, tool screens (debugger, hex editor, selectable text), on-screen keyboard with phone layout, sound through drawnui-audio, web build, accessibility throughout. Source on [GitHub](https://github.com/taublast/DrawnCPC).
- **Shipped app**: [Net Connect](https://github.com/taublast/DrawnVpnClient), a VLESS + REALITY client for Android, iOS, macOS and Windows from one Rust source: a shell with pages, a recycled server list, popup menus, a language dropdown, toasts, and a connect button drawn with an SkSL shader. Source on GitHub, downloads in its releases.
- **Game**: [Totipu](https://totipu.drawnui.net), word puzzle: connect letters to fill crossword grids, 50 levels per language in six languages, scenery that changes every five levels. Android, iPhone, Windows and browsers. Its web build is a full search and share example: language pages with hreflang, JSON-LD, robots.txt, sitemap and JPG share card ([Share cards](../web-share-cards.md), [Search engines](../web-search-engines.md)). Source on [GitHub](https://github.com/taublast/Totipu).
- **Desktop and web app**: [DrawnCut](https://drawncut.com), screen recorder in the tray and trimmer that cuts video to the exact frame, on Windows and macOS, with the same trimmer in the browser on desktop and phones: overlay for picking the screen area, timeline with thumbnails and handles, 8 languages switched live, keyboard and screen-reader support, web export through WebCodecs. Source on [GitHub](https://github.com/taublast/DrawnCut), downloads in its releases.

The demo app lives in [`examples/hellorust`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples/hellorust): one canvas and a `SkiaShell` whose root menu opens a page per feature. The same app runs on the desktop and in the browser. To run it locally:

```bash
git clone https://github.com/DrawnUi/DrawnUi.Rust
cd DrawnUi.Rust
cargo run --release -p hellorust
```

The repository builds against a few checkouts next to it; the [README](https://github.com/DrawnUi/DrawnUi.Rust#building-this-repository) lists them. The pages are in [`examples/hellorust/src/pages`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples/hellorust/src/pages). Every page is a deep link on the live site:

| Page | What it shows |
|---|---|
| [Recycled cells](https://hellorust.drawnui.net/#/cells) | 100 000 items in a `SkiaScroll`, recycled templated cells |
| [Uneven cells](https://hellorust.drawnui.net/#/uneven) | Rows of different heights, `MeasureVisible`, LoadMore at both ends |
| [Images](https://hellorust.drawnui.net/#/images) | `SkiaImage`: every `TransformAspect`, alignment, clipping |
| [SVG](https://hellorust.drawnui.net/#/svg) | `SkiaSvg`: file and inline sources, `TintColor` |
| [Shapes](https://hellorust.drawnui.net/#/shapes) | `SkiaShape`: rectangle, circle, arc, polygon, path, strokes, clipping |
| [Text](https://hellorust.drawnui.net/#/text) | `SkiaLabel`: wrapping, `MaxLines`, spans, weights, glyph fallback |
| [Layouts](https://hellorust.drawnui.net/#/layouts) | Absolute, Column, Row, Wrap and Grid layouts |
| [Common Controls](https://hellorust.drawnui.net/#/looks) | Switch, checkbox, radio, progress, slider, button in every platform look |
| [Carousel & Drawer](https://hellorust.drawnui.net/#/snapping) | `SkiaCarousel` and `SkiaDrawer` |
| [Lottie & GIF](https://hellorust.drawnui.net/#/animations) | `SkiaLottie` and `SkiaGif` |
| [Shell](https://hellorust.drawnui.net/#/shell) | `SkiaShell`: page transitions, popups, modals, toasts |
| [Editor](https://hellorust.drawnui.net/#/editor) | `SkiaEditor`: caret, selection, password, multiline |
| [Keyboard Input](https://hellorust.drawnui.net/#/keyboard) | Window-level key events |
| [SkiaScroll](https://hellorust.drawnui.net/#/scroll) | Headers, footers, scroll bars, pull to refresh, snapping |
| [Shaders](https://hellorust.drawnui.net/#/shaders) | `SkiaShaderEffect` and shader slide transitions |
| [Sprites](https://hellorust.drawnui.net/#/sprites) | `SkiaSprite` sheets and a keyboard-driven `SkiaSpriteSet` |
| [Transforms](https://hellorust.drawnui.net/#/transforms) | Rotation, scale, skew, translation, with hit-testing through them |
| [Drag to reorder](https://hellorust.drawnui.net/#/reorder) | List row lifted and dragged, reordering live |
| [Pong](https://hellorust.drawnui.net/#/pong) | `DrawnGame`: the .NET Pong sample ([source](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/examples/hellorust/src/pages/pong.rs)) |
| [Accessibility](https://hellorust.drawnui.net/#/a11y) | Roles, labels, live regions, keyboard |

The same app, with the same pages and the same look, exists for .NET and React too, so you can compare a page across platforms:

- .NET MAUI: [`src/Maui/Samples/HelloMaui`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Maui/Samples/HelloMaui).
- WPF: [`src/Wpf/Samples/HelloWpf`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wpf/Samples/HelloWpf).
- React: [helloreact.drawnui.net](https://helloreact.drawnui.net), see [DrawnUI for React](../react/index.md).

## Games

DrawnUI for Rust has `DrawnGame`, as .NET and React do: a layout that runs your game loop, calls your code once per frame with the time that passed since the previous frame, and hands you the keys the player presses. You create your sprites once, move them on every frame, and the engine takes care of drawing, caching and input.

The demo includes Pong, ported from the .NET sample: [play it here](https://hellorust.drawnui.net/#/pong), then open [the game's code](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/examples/hellorust/src/pages/pong.rs). For a bigger example, [Dungeon Run](https://run.drawnui.net) draws its 3D world with SkMesh.

## Questions

### Can I build Android and iOS apps with Rust?

Yes. One Rust source builds the Android app and the iOS app, next to the desktop and web builds. The starter template [`templates/app`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/templates/app) has the Android build (cargo-ndk, NDK 26, a GameActivity packed with Gradle), and the [repository README](https://github.com/DrawnUi/DrawnUi.Rust#getting-started) lists the settings per platform.

### Can a Rust GUI run in the browser?

Yes: build for `wasm32-unknown-emscripten` and the app draws on a WebGL2 canvas, with a screen-reader layer and the page's own Tab order. [hellorust.drawnui.net](https://hellorust.drawnui.net), [run.drawnui.net](https://run.drawnui.net) and [cpc.drawnui.net](https://cpc.drawnui.net) are Rust apps running in your browser.

### Do I get Skia itself?

Yes. `drawnui::skia` is the full Skia API (rust-skia), downloaded prebuilt for your platform on the first build. Draw with it inside your own controls, write SkSL shaders, or build meshes with SkMesh, all on the same canvas as the controls.

### How is DrawnUI different from egui, iced or Slint?

egui rebuilds the UI from your code on each repaint (immediate mode), iced follows the Elm architecture, and Slint describes the UI in its own `.slint` language. DrawnUI keeps a tree of drawn controls that you build with plain Rust builders, caches what did not change, and brings controls made for phones as well as for the desktop: fling scrolling, recycled lists, carousels, drawers, shell navigation with pages, popups and toasts. Its controls are also the same as in DrawnUI for .NET and React.

### Can my AI coding agent write DrawnUI apps?

Yes. The [drawnui-rust skill](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Skills/main/skills/drawnui-rust/SKILL.md) teaches Claude Code, Codex, Cursor and other agents the crate, the builders and the build setup for every platform. Quick start: `npx skills add DrawnUi/DrawnUi.Skills`, then ask your agent in an empty folder: "build me a habit tracker for desktop, phone and web". See [AI Skills](../ai-skills.md).
