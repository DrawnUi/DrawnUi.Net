---
description: "Blazor sample apps for DrawnUI: the three hosting patterns, Blazor WebAssembly, Blazor Server and hybrid, with source to run."
---

# Blazor Samples

These samples show the three current DrawnUI hosting patterns for Blazor.

Use them as the runnable reference set when you want to compare browser-local rendering, server-rendered DrawnUI, and mixed-runtime hosting in one place.

## BlazorSandbox

Path: `src/Blazor/Samples/BlazorSandbox/`

`BlazorSandbox` is the main browser-side sample for `DrawnUi.Blazor.Wasm`.

- Runs DrawnUI in the browser
- Uses the `Canvas` component for local rendering and interaction
- Best fit for animation-heavy, gesture-heavy, and canvas-first UI
- Useful when you want DrawnUI to feel local and responsive without server round-trips

This is the best sample to start with if you want the strongest current Blazor runtime for general DrawnUI surfaces.

[SEO Pre-render](publishing.md#seo-pre-render) runs during docs publication. BlazorSandbox.Prerender reads public menu routes and renders Razor headings, explanations and C# examples into static HTML. Blazor takes over after startup. See [SkiaSlider](https://drawnui.net/sandbox/sliders/) and [sandbox sitemap](https://drawnui.net/sandbox/sitemap.xml).

Hosted sample:

- <a href="https://drawnui.net/sandbox/" target="_blank" rel="noopener noreferrer">Open Blazor WebAssembly sample</a>
- <a href="https://drawnui.net/sandbox/parallax-gameloop/" target="_blank" rel="noopener noreferrer">Play the Parallax game</a>: a side-scroller with two shader effects (see-through pillars around the heroine, a sparkle trail behind her) at 60 fps

## BlazorSandboxServer

Path: `src/Blazor/Samples/BlazorSandboxServer/`

`BlazorSandboxServer` shows the server-rendered DrawnUI path.

- Renders DrawnUI on the server and delivers frames through the `Canvas` component
- Good for event-driven widgets, inspectors, and lower-frequency UI updates
- Useful when DrawnUI is one part of a larger Blazor Server app and browser-local canvas behavior is not required

This is the sample to study when you want server-owned DrawnUI surfaces and understand the current tradeoffs around hover, pointer-move, wheel, and high-FPS interaction.

Hosted sample:

- <a href="https://sample-blazor1.appomobi.com/" target="_blank" rel="noopener noreferrer">Open Blazor Server sample</a>

## BlazorSandboxHybrid

Path: `src/Blazor/Samples/BlazorSandboxHybrid/`

`BlazorSandboxHybrid` demonstrates the mixed Blazor Web App model, where one DrawnUI surface can stay browser-local and another can stay server-owned.

- Uses a mixed runtime split instead of forcing the whole app into one model
- Useful when one panel needs local responsiveness while another panel is acceptable as server-rendered frames
- Best fit for gradual adoption and side-by-side runtime comparison

This is the sample to open when you need both runtime models in the same application and want a concrete reference for how to split them.

Hosted sample:

- <a href="https://sample-blazor2.appomobi.com/" target="_blank" rel="noopener noreferrer">Open Blazor hybrid sample</a>

## Which Sample To Start With

Choose the sample that matches your runtime decision:

- Start with `BlazorSandbox` for the strongest current DrawnUI runtime on the web
- Start with `BlazorSandboxServer` when DrawnUI is part of an existing Blazor Server flow
- Start with `BlazorSandboxHybrid` when you need both runtime models in one app

- **Snippets**: more DrawnUI snippets you can run and edit right in the browser at [drawfiddle.com](https://drawfiddle.com).

## Related

- [Blazor Overview](index.md)
- [Blazor WebAssembly](wasm.md)
- [Blazor Server](server.md)
- [Blazor Hybrid Web App](hybrid.md)
- [Blazor Capabilities](capabilities.md)