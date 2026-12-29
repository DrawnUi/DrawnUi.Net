# DrawnUI.NET for Mac Catalyst

`DrawnUi.MacCatalyst` hosts the DrawnUI rendering engine in a .NET Mac Catalyst app. One `DrawnUiView` is a normal `UIView`: make it the
view of a controller or put it beside UIKit views. Everything inside it is drawn with SkiaSharp on Metal. No MAUI needed.

.NET 10 and .NET 11 (`net10.0-maccatalyst`, `net11.0-maccatalyst`), macOS 12 and newer on .NET 10, macOS 14 and newer on .NET 11.

## Install

```bash
dotnet add package DrawnUi.MacCatalyst
```

For games add `DrawnUi.MacCatalyst.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.MacCatalyst.Add3d`: models from glTF files, scenes with many objects and shapes made in code, inside the same
canvas. The API is the one of every DrawnUI head (`SkiaModel3D`, `SkiaScene3D`). Sample:
[Add3dGalleryMacCatalyst](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/MacCatalyst/Samples/Add3dGalleryMacCatalyst).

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

## A drawn screen

```csharp
using DrawnUi.Apple;
using DrawnUi.Draw;
using DrawnUi.Views;

public class MainController : UIViewController
{
    public override void LoadView()
    {
        View = new DrawnUiView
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
        };
    }
}
```

In `Info.plist` set `UIApplicationSupportsIndirectInputEvents` to `true`, so clicks arrive as a mouse, and `UIDeviceFamily` to `6`,
a Mac app at its own size.
An idle canvas draws nothing. Call `Dispose()` on a view you remove for good.

## What this head offers

- All drawn controls, layouts, caching, animations, Lottie, GIF, sprites, SVG, shaders, virtualized lists.
- Mouse with hover, right click and context menus; trackpad and wheel scrolling with the coasting of macOS.
- Tab, arrow keys, Enter and Space through the canvas navigation; `KeyboardManager` for app keys, Cmd+C and Cmd+A included.
- `SkiaEditor` types through a native text field: input methods, dictation, the emoji panel.
- VoiceOver reads the drawn controls.
- `Super.SetFullscreen` for the window's own full screen.
- System dark and light theme: `Canvas.SystemTheme` and `SystemThemeChanged`.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

## Samples

[HelloMacCatalyst](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/MacCatalyst/Samples/HelloMacCatalyst): the full demo, one page per feature.

Docs: https://drawnui.net
