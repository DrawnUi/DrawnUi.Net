---
description: "One engine for .NET, React and Rust: which DrawnUI package fits MAUI, Blazor, WebAssembly, OpenTK, WPF, React or Rust, and what each one runs on."
---

# Platforms and Packages

DrawnUI is one engine for several ecosystems: .NET with many hosts, React and Rust. Each one works along the framework you already use.

Use this page first when you need to decide which package to install and which runtime model fits your use case.

## Choose by host

| Target | Main package | Use it when | Best fit |
| --- | --- | --- | --- |
| MAUI (Android/iOS/MacCatalyst/Windows) | `DrawnUi.Maui` | You are building a native cross-platform app | App UI, gestures, animation-heavy native experiences |
| Blazor WebAssembly | `DrawnUi.Blazor.Wasm` | DrawnUI should render locally in the browser | Canvas-like browser UI, high-fps, local responsiveness, animation-heavy, web surfaces |
| Blazor Server | `DrawnUi.Blazor.Server` | DrawnUI should be hosted in a Blazor Server or `InteractiveServer` app | Event-driven widgets, low-fps, dashboards, mixed Razor + DrawnUI pages |
| Pure WebAssembly | `DrawnUi.Web` | You want a standalone fully drawn web app with no Blazor | Games, tools, full-canvas web surfaces; smallest WASM payload |
| OpenTK (Windows/Linux) | `DrawnUi.OpenTk` (+ `DrawnUi.OpenTk.Game` for games) | You need fast and small-sized desktop app/game | create from scratch or overlay drawn layouts on top of your OpenGL window |
| WPF (Windows) | `DrawnUi.Wpf` (+ `DrawnUi.Wpf.Game` for games) | You have or want a WPF app and need drawn, GPU-rendered UI inside it | Drawn controls declared in WPF XAML with `{Binding}` and styles, a full drawn window with `SkiaShell`, or a game |
| WinUI 3 (Windows) | `DrawnUi.WinUI` (+ `DrawnUi.WinUI.Game` for games) | You have or want a WinUI 3 app and need drawn, GPU-rendered UI inside it | Drawn controls beside native ones, a full drawn window with `SkiaShell`, or a game |
| Android | `DrawnUi.Android` | You write an Android app in .NET without MAUI | A whole drawn app, or drawn views beside native ones |
| iOS | `DrawnUi.iOS` | You write an iPhone or iPad app in .NET without MAUI | A whole drawn app, or drawn views beside native ones |
| Mac Catalyst | `DrawnUi.MacCatalyst` | You bring your iOS app to Mac without MAUI | One drawn app for iPhone, iPad and Mac |
| macOS | `DrawnUi.MacOS` | You write a native Mac app (AppKit) in .NET | A drawn desktop app on macOS 15 and newer |
| Platform-agnostic .NET | `DrawnUi.Net` | You need DrawnUI without a framework-specific UI host | Headless rendering, console app, server-side, image/PDF generation, harnesses, shared-logic debugging |
| React (browser) | `drawnui-react` (npm) | You have or want a React web app and need drawn UI on a canvas in it | Same controls in TypeScript on CanvasKit, composed with React components |
| Rust (desktop, mobile, browser) | `drawnui` (crate) | You write your app in Rust | One Rust source for Windows, macOS, Linux, iOS, Android and the browser |

Every host with a screen gives drawn controls to screen readers: UI Automation on Windows, TalkBack on Android, VoiceOver on iOS and Mac Catalyst, AT-SPI2 (Orca) on Linux, an ARIA overlay in the browser. Keyboard navigation works on the desktop and browser hosts. See [Accessibility](advanced/accessibility.md).

## .NET MAUI

Install:

```bash
dotnet add package Microsoft.Maui.Controls
dotnet add package DrawnUi.Maui
```

Use `DrawnUi.Maui` when you want a native application host with DrawnUI owning part or all of the visible UI.

Choose it for:

- mobile and desktop native apps
- rich gesture-driven UI
- animation-heavy app surfaces
- pixel-perfect custom app UI on top of MAUI app structure

Start here:

- [.NET MAUI](maui/index.md)
- [Installation and Setup](maui/getting-started.md)
- [Startup Settings](startup-settings.md)

## Blazor

Install the runtime package that matches where rendering should happen:

```bash
dotnet add package DrawnUi.Blazor.Wasm
dotnet add package DrawnUi.Blazor.Server
```

Choose `DrawnUi.Blazor.Wasm` when DrawnUI should stay local in the browser.

Choose `DrawnUi.Blazor.Server` when DrawnUI should live inside a Blazor Server app and server-rendered frames are acceptable.

Start here:

- [Blazor](blazor/index.md)
- [Blazor Packages](blazor/packages.md)
- [Blazor FAQ](blazor/faq.md)

## DrawnUi.Web (Pure WebAssembly)

Install:

```bash
dotnet add package DrawnUi.Web
```

Choose `DrawnUi.Web` when you want DrawnUI to run in the browser as a standalone pure-WebAssembly app — no Blazor, no Razor, only `[JSImport]`/`[JSExport]` interop. DrawnUI owns an HTML `<canvas>` and renders to it via WebGL (with raster fallback).

Use it for:

- standalone fully drawn web apps and games
- full-canvas web surfaces without the Blazor component model
- the smallest WASM payload for a single-canvas app

Prefer `DrawnUi.Blazor.Wasm` instead when DrawnUI should be a `Canvas` component inside a Blazor app alongside Razor UI.

Start here:

- [DrawnUi.Web](web/index.md)
- [Getting Started (DrawnUi.Web)](web/getting-started.md)

## OpenTK (Windows / Linux)

Install the nuget package:

```bash
dotnet add package DrawnUi.OpenTk
```

Choose OpenTK when you need a native OpenGL window on Windows or Linux without overheads.

Use it for:

- embedding rich DrawnUI UIs into existing OpenTK engine scenes
- standalone desktop app with rich UI which would also run in browser and other platforms DrawnUI supports
- 2D/2.5D games which will run with hardware acceleration and same codebase in browser and other platforms DrawnUI supports

Two integration paths:

- **`DrawnUiWindow`** — subclass this when the entire window is DrawnUI content
- **`CanvasHost`** — use this when your own `GameWindow` subclass owns rendering and you want DrawnUI as an overlay

Start here:

- [DrawnUI.NET for OpenTK](opentk/index.md)

## WPF (Windows)

Install:

```bash
dotnet add package DrawnUi.Wpf
dotnet add package DrawnUi.Wpf.Game
```

The second package is the game addon (`DrawnGame`), only for games.

Choose WPF when you already have a WPF application, or want one, and need DrawnUI inside a WPF window: `DrawnUiElement` is a normal `FrameworkElement`, the drawn controls inside it are declared in WPF XAML and take part in `{Binding}`, styles and triggers.

Use it for:

- drawn, animated, GPU-rendered panels inside existing WPF apps
- one drawn UI shared between WPF, MAUI, Blazor and OpenTK
- full-window drawn desktop apps with `SkiaShell` navigation
- desktop games, the same game source as on OpenTK and in the browser

Start here:

- [DrawnUI.NET for WPF](wpf/index.md)
- [WPF Samples](wpf/samples.md)

## WinUI 3 (Windows)

Install:

```bash
dotnet add package DrawnUi.WinUI
```

`DrawnUiElement` is a normal WinUI element. Put it beside native controls in a Windows App SDK app and compose drawn controls in C#.

Start here:

- [DrawnUI.NET for WinUI 3](winui/index.md)

## Android, iOS and Mac without MAUI

`DrawnUi.Android`, `DrawnUi.iOS`, `DrawnUi.MacCatalyst` and `DrawnUi.MacOS` put a DrawnUI canvas into a native .NET app. Your drawn pages are the same C# as on every other host.

The quickest way in is a ready app for your platform: see [Start from a Template](templates.md).

## Pure .NET

Install:

```bash
dotnet add package DrawnUi.Net
```

Choose `DrawnUi.Net` when you need the DrawnUI rendering and layout model without a framework-specific app host.

Use it for:

- headless rendering
- server-side image or PDF generation
- offscreen validation of shared layout and drawing behavior
- control harnesses and repro tools
- debugging shared rendering logic before checking the same scenario in platform-dependent frameworks

Start here:

- [DrawnUi.Net](net/index.md)

## React

Install:

```bash
npm i drawnui-react react react-dom
```

Choose `drawnui-react` for a React app in the browser: React composes the control tree, the engine measures, arranges and draws it on a CanvasKit canvas. Same control names and properties as on .NET.

Start here:

- [DrawnUI for React](react/index.md)

## Rust

Install:

```bash
cargo add drawnui
```

Choose the `drawnui` crate when your app is written in Rust: one source for Windows, macOS, Linux, iOS, Android and the browser, Skia downloaded prebuilt.

Start here:

- [DrawnUI for Rust](rust/index.md)

## More targets coming

DrawnUI keeps growing and your PRs are welcome. These docs cover MAUI, Blazor, DrawnUi.Web, DrawnUi.Net, OpenTK, WPF, React and Rust, and new targets fit the same model.
