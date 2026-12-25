# DrawnUI for WinUI 3

`DrawnUi.WinUI` hosts the DrawnUI rendering engine inside a WinUI 3 (Windows App SDK) window. One
`DrawnUiElement` is a normal WinUI element: put it anywhere in a page, beside native controls, as many
as you need. Everything inside it is drawn with SkiaSharp, on the GPU or in software.

Windows only, .NET 10 and .NET 11 (`net10.0-windows10.0.19041.0`, `net11.0-windows10.0.19041.0`), Windows 10 1809 and newer.

## Install

```bash
dotnet add package DrawnUi.WinUI
```

For games add `DrawnUi.WinUI.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.WinUI.Add3d`: glTF models, many animated objects on a 2D field and whole 3D worlds
(`SkiaModel3D`, `SkiaScene3D`, `SkiaWorld3D`), drawn by the canvas' own GPU context. They need the
`Accelerated` rendering mode, the default. Windows on ARM (ARM64) is included, not tested on a real ARM PC. The 3D library uses the Microsoft Visual C++ runtime: install its redistributable with your app.

## Startup

Register fonts once, in `App.OnLaunched` before the window is created. Fonts, images, Lottie and
`.sksl` files are read from next to the executable, so mark them as content in the app project:

```csharp
Super.UseDrawnUi()
    .ConfigureFonts(fonts => fonts
        .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
        .AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold))
    .Build();
```

```xml
<ItemGroup>
  <Content Include="fonts\OpenSans-Regular.ttf" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

The `DrawnUiStartupSettings` a MAUI app uses go through `.WithSettings(...)` before `Build()`:
`UseDesktopKeyboard` feeds every key pressed in the window to `KeyboardManager`, `Logger` receives
`Super.Log`.

## A drawn canvas on a page

```xml
<Window xmlns:drawn="using:DrawnUi.WinUI" ...>
    <Grid>
        <drawn:DrawnUiElement x:Name="Drawn" />
    </Grid>
</Window>
```

```csharp
using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Views;
using Microsoft.UI.Xaml;

Drawn.Content = new SkiaStack
{
    Spacing = 16,
    VerticalOptions = LayoutOptions.Center,
    Children =
    {
        new SkiaLabel("Hello from DrawnUI") { FontSize = 24, HorizontalOptions = LayoutOptions.Center },
        new SkiaButton("Poke") { HorizontalOptions = LayoutOptions.Center }.OnTapped(me => Poke()),
    }
};
```

Drawn controls are composed in C#. `DataContext` of the element becomes the `BindingContext` of the canvas.
With `ContentBuilder` instead of `Content` the tree is rebuilt on every C# Hot Reload.

The element fills the place its parent gives it. Inside a `StackPanel` or a `ScrollViewer`, where that
place has no end, set `Height` (or `Width`).

An app without a package (`WindowsPackageType` = `None`) runs from a plain exe; with
`WindowsAppSDKSelfContained` = `true` the Windows App SDK files ship beside it.

## Element properties

| Property | Values | Notes |
|---|---|---|
| `RenderingMode` | `Accelerated` (default), `Default` | GPU or software. Read when the element loads |
| `Gestures` | `Enabled` (default), `Lock`, `Disabled` | `Enabled`: input a drawn control did not use goes on to WinUI. `Lock`: the canvas keeps every event. `Disabled`: no input |
| `Content` / `ContentBuilder` | drawn root | `ContentBuilder` runs again after C# Hot Reload |

Give an accelerated canvas a background: `Drawn.Canvas.BackgroundColor`, or a drawn root that fills it. Where a GPU
canvas stays transparent WinUI shows the window's theme color, white or black, not the elements behind it. To let the
page show through, set `RenderingMode="Default"`: a software canvas is see-through.

An idle canvas draws nothing. Call `Dispose()` on an element you remove for good.

## What this head offers

- All drawn controls, layouts, caching, animations, Lottie, GIF, sprites, SVG, shaders, virtualized lists.
- Mouse, wheel, context menu, keyboard through `KeyboardManager`. Touch and pen are wired, not tested yet.
- `SkiaEditor` types through a native text box, clipboard included. Input methods for Asian languages, the touch keyboard and the emoji panel are not tested yet.
- Tooltips, menus and dropdowns in windows of their own, past the edge of the app window.
- Full accessibility: keyboard (Tab and the arrow keys) and screen readers through UI Automation.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

## Samples

[HelloWinUI](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/WinUI/Samples/HelloWinUI): the full demo, one page per feature.

[Add3dGalleryWinUI](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/WinUI/Samples/Add3dGalleryWinUI): product viewer,
globe, 3D lists, lights, city, boss fight.

Docs: https://drawnui.net
