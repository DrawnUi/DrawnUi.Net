# DrawnUI.NET for iOS

`DrawnUi.iOS` hosts the DrawnUI rendering engine in a .NET iOS app. One `DrawnUiView` is a normal `UIView`: make it the
view of a controller or put it beside UIKit views. Everything inside it is drawn with SkiaSharp on Metal. No MAUI needed.

.NET 10 and .NET 11 (`net10.0-ios`, `net11.0-ios`), iOS 15 and newer. For the Mac use `DrawnUi.MacCatalyst`.

## Install

```bash
dotnet add package DrawnUi.iOS
```

For games add `DrawnUi.iOS.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.iOS.Add3d`: models from glTF files, scenes with many objects and shapes made in code, inside the same
canvas. The API is the one of every DrawnUI head (`SkiaModel3D`, `SkiaScene3D`). Sample:
[Add3dGalleryIos](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/iOS/Samples/Add3dGalleryIos).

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

`SafeAreaChanged` tells when the notch, home indicator or status bar changed the free area; the values are in
`Super.Screen`. For 120 frames per second on iPhone Pro set `CADisableMinimumFrameDurationOnPhone` to `true` in `Info.plist`.
An idle canvas draws nothing. Call `Dispose()` on a view you remove for good.

## What this head offers

- All drawn controls, layouts, caching, animations, Lottie, GIF, sprites, SVG, shaders, virtualized lists.
- Multi-touch gestures; keys of a connected keyboard through the canvas navigation and `KeyboardManager`.
- `SkiaEditor` types through a native text field: phone keyboard, input methods, dictation. With
  `AdaptToKeyboardAuto` a `SkiaScroll` keeps the focused field above the keyboard.
- VoiceOver reads the drawn controls.
- System dark and light theme: `Canvas.SystemTheme` and `SystemThemeChanged`.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

## Samples

[HelloIos](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/iOS/Samples/HelloIos): the full demo, one page per feature.

Docs: https://drawnui.net
