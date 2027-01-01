---
description: "Run DrawnUI in Blazor Server and InteractiveServer apps with DrawnUi.Blazor.Server, for event-driven canvas UI rendered on the server."
---

# Blazor Server

Use `DrawnUi.Blazor.Server` when DrawnUI should live naturally inside a Blazor Server or `InteractiveServer` app and the target surface is event-driven rather than continuously animated.

## Mental Model

The server-backed `Canvas` is not a live browser canvas.

It renders a DrawnUI control tree on the server, returns encoded image frames to the page, and routes supported interactions back to the server.

This makes it a good fit for low-animation, event-driven UI, but not for high-FPS or drag-heavy rendering.

## When To Choose It

Choose the server runtime when you need:

- DrawnUI widgets inside a conventional Blazor Server app
- mixed Razor + DrawnUI pages
- server-owned rendering for lower-frequency updates
- dashboards, inspectors, control panels, and event-driven surfaces

Avoid it when you need browser-canvas parity, heavy pointer streaming, or high-FPS animation.

## Install

```bash
dotnet add package DrawnUi.Blazor.Server
```

## Host Setup

```csharp
using DrawnUi.Blazor.Server;
using MyApp.Components;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddDrawnUiBlazorServer();

var app = builder.Build();

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
```

`builder.WebHost.UseStaticWebAssets();` is recommended for local development so package static assets are served correctly.

## Minimal Page

```razor
@page "/drawn"
@rendermode InteractiveServer
@using DrawnUi.Draw
@using DrawnUi.Views
@using DrawnUi.Blazor.Server.Views

<Canvas Content="@BuildCanvasContent()"
    WidthRequest="400"
    HeightRequest="240"
    Alt="Click counter" />

@code {
    int clickCount;

    SkiaControl BuildCanvasContent()
    {
        return new SkiaStack
        {
            Spacing = 12,
            Padding = 16,
            Children =
            {
                new SkiaLabel("DrawnUI server canvas")
                {
                    FontSize = 24,
                    TextColor = Colors.Black
                },
                new SkiaButton("Increment")
                    .OnTapped(me =>
                    {
                        clickCount++;
                        InvokeAsync(StateHasChanged);
                    }),
                new SkiaLabel($"Clicks: {clickCount}")
                {
                    FontSize = 15,
                    TextColor = Colors.Black
                }
            }
        };
    }
}
```

`Canvas` comes from `DrawnUi.Blazor.Server.Views`. The button changes `clickCount`, then `StateHasChanged` asks Blazor to render the page again, and the server draws the canvas with the new number.

`BuildCanvasContent` returns a new `SkiaControl` tree for each render. Keep state in the page or in your own classes, not in the drawn controls.

## Supported Slice Today

Validated today:

- server rendering of DrawnUI trees through `Canvas`
- standard Blazor Server state updates reflected in the DrawnUI scene
- clickable button-style interactions in the current samples

Not yet a strong fit for:

- high-FPS animation
- drag-heavy interaction
- hover / pointer-move parity
- wheel parity
- browser-like text-input parity

## Best Reference

The best current reference is:

- `src/Blazor/Samples/BlazorSandboxServer/`

## Live Sample

Use the hosted sample to demonstrate the current server-rendered DrawnUI stack:

- <a href="https://sample-blazor1.appomobi.com/" target="_blank" rel="noopener noreferrer">Open Blazor Server sample</a>

## Related Docs

- [Blazor](index.md)
- [Blazor FAQ](faq.md)
- [Blazor Hybrid Web App](hybrid.md)