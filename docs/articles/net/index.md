---
description: "DrawnUi.Net, the platform-agnostic DrawnUI package for .NET hosts without MAUI: install it and draw Skia controls in your own host."
---

# DrawnUi.Net

`DrawnUi.Net` is the platform-agnostic DrawnUI target (`net10.0` and `net11.0`).

## Install

```bash
dotnet add package DrawnUi.Net
```

## Draw a picture

A console app that draws a label and saves it, no window needed. `Program.cs`:

```csharp
using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Testing;
using DrawnUi.Views;

using var host = new HeadlessCanvasHost(400, 200, scale: 1f, background: Colors.DarkSlateBlue);

host.Canvas.Content = new SkiaLabel("Hello World")
{
    FontSize = 32,
    TextColor = Colors.White,
    HorizontalOptions = LayoutOptions.Center,
    VerticalOptions = LayoutOptions.Center,
};

host.RenderFrame();
host.SavePng("hello.png");
```

`dotnet run`, then open `hello.png`. Put any layout in `Content` instead of the label.

## When to use it

Use `DrawnUi.Net` when you need to:

- run on server or inside a console app
- generate images, PDFs etc from DrawnUI layouts and controls
- debug/test/benchmark engine/custom controls without platform host
- build harnesses for controls that mostly live in shared code

## When not to rely on it alone

Do not treat `DrawnUi.Net` as a full replacement for real-platform validation when behavior depends on native services such as:

- soft keyboard or IME behavior
- native focus handling
- OS text-editing quirks
- platform-specific input integration

In those cases, use `DrawnUi.Net` to isolate the shared logic first, then validate the same scenario on MAUI or Blazor.

## Current samples

`src/Net/Samples` holds headless-harness samples: `SkiaEditorHarness`, `GestureHarnessDemo` and `VirtualizationHarnessDemo`.

## Related docs

- [Platforms and Packages](../platforms.md)
- [Blazor](../blazor/index.md)
- [Installation and Setup](../maui/getting-started.md)