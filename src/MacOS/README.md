# DrawnUI.NET for macOS

`DrawnUi.MacOS` hosts the DrawnUI rendering engine in a native .NET macOS app (AppKit). One `DrawnUiView` is a normal `NSView`: make it
the content of a window or put it beside AppKit views. Everything inside it is drawn with SkiaSharp on Metal. No MAUI, no Mac Catalyst.

.NET 10 and .NET 11 (`net10.0-macos`, `net11.0-macos`), macOS 14 and newer.

## Install

```bash
dotnet add package DrawnUi.MacOS
```

For games add `DrawnUi.MacOS.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.MacOS.Add3d`: models from glTF files, scenes with many objects and shapes made in code, inside the same
canvas. The API is the one of every DrawnUI head (`SkiaModel3D`, `SkiaScene3D`). Sample:
[Add3dGalleryMacOS](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/MacOS/Samples/Add3dGalleryMacOS).

## Startup

Register fonts once, before the first `DrawnUiView` is created:

```csharp
Super.UseDrawnUi()
    .ConfigureFonts(fonts => fonts
        .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
        .AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold))
    .Build();
```

Fonts, images, Lottie and `.sksl` files are read from the app bundle:

```xml
<ItemGroup>
  <BundleResource Include="fonts\OpenSans-Regular.ttf" />
</ItemGroup>
```

## A drawn window

```csharp
using AppKit;
using CoreGraphics;
using DrawnUi.Draw;
using DrawnUi.MacOS;
using DrawnUi.Views;

var window = new NSWindow(new CGRect(200, 100, 800, 600),
    NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false)
{
    ContentView = new DrawnUiView
    {
        Content = new SkiaStack
        {
            Spacing = 16,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new SkiaLabel("Hello from DrawnUI") { FontSize = 24, HorizontalOptions = LayoutOptions.Center },
                new SkiaButton("Poke") { HorizontalOptions = LayoutOptions.Center }.OnTapped(me => Poke()),
            }
        }
    }
};
window.MakeKeyAndOrderFront(null);
```

Give the app an Edit menu with the usual `cut:`, `copy:`, `paste:` and `selectAll:` items: Cmd+C and the others reach drawn text fields
through it. An idle canvas draws nothing. Call `Dispose()` on a view you remove for good.

## A smaller app

.NET for macOS trims nothing by default. Turn it on for Release:

```xml
<PropertyGroup Condition="'$(Configuration)' == 'Release'">
  <TrimMode>full</TrimMode>
</PropertyGroup>
```

Test your app after that: code of your own that finds types by reflection may need to be kept.

## What this head offers

- All drawn controls, layouts, caching, animations, Lottie, GIF, sprites, SVG, shaders, virtualized lists.
- Mouse with hover, right click and context menus; trackpad and wheel scrolling with the coasting of macOS.
- Tab, arrow keys, Enter and Space through the canvas navigation; `KeyboardManager` for app keys.
- `SkiaEditor` is a macOS text input client: accents, input methods, the emoji panel.
- VoiceOver reads the drawn controls.
- System dark and light theme: `Canvas.SystemTheme` and `SystemThemeChanged`.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

Not there yet: native text fields inside the canvas (`SkiaMauiEntry`, `SkiaMauiEditor`).

## Samples

[HelloMacOS](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/MacOS/Samples/HelloMacOS): the full demo, one page per feature.

Docs: https://drawnui.net
