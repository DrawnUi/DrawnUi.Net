# DrawnUI.NET for Android

`DrawnUi.Android` hosts the DrawnUI rendering engine in a .NET Android app. One `DrawnUiView` is a normal `View`: make it the
whole activity or put it beside Android views. Everything inside it is drawn with SkiaSharp on the GPU. No MAUI needed.

.NET 10 and .NET 11 (`net10.0-android`, `net11.0-android`), Android 7 (API 24) and newer.

## Install

```bash
dotnet add package DrawnUi.Android
```

For games add `DrawnUi.Android.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.Android.Add3d`: models from glTF files, scenes with many objects and shapes made in code, inside the same
canvas. The API is the one of every DrawnUI head (`SkiaModel3D`, `SkiaScene3D`). Sample:
[Add3dGalleryAndroid](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Android/Samples/Add3dGalleryAndroid).

## Startup

Register fonts once, before the first `DrawnUiView` is created:

```csharp
Super.UseDrawnUi()
    .ConfigureFonts(fonts => fonts
        .AddFont("fonts/OpenSans-Regular.ttf", "FontText")
        .AddFont("fonts/OpenSans-Semibold.ttf", "FontText", FontWeight.SemiBold))
    .Build();
```

Fonts, images, Lottie and `.sksl` files are read from the app's assets:

```xml
<ItemGroup>
  <AndroidAsset Include="Assets\fonts\OpenSans-Regular.ttf" />
</ItemGroup>
```

## A drawn screen

```csharp
using DrawnUi.Draw;
using DrawnUi.Droid;
using DrawnUi.Views;

[Activity(MainLauncher = true)]
public class MainActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SetContentView(new DrawnUiView(this)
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
        });
    }
}
```

`SafeAreaChanged` tells when the system bars or a cutout changed the free area; the values are in `Super.Screen`.
An idle canvas draws nothing. Call `Dispose()` on a view you remove for good.

## What this head offers

- All drawn controls, layouts, caching, animations, Lottie, GIF, sprites, SVG, shaders, virtualized lists.
- Multi-touch gestures; keys of a connected keyboard through the canvas navigation and `KeyboardManager`.
- `SkiaEditor` types through a native text field: phone keyboard, input methods, dictation. With
  `AdaptToKeyboardAuto` a `SkiaScroll` keeps the focused field above the keyboard.
- TalkBack reads the drawn controls.
- System dark and light theme: `Canvas.SystemTheme` and `SystemThemeChanged`.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

## Samples

[HelloAndroid](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Android/Samples/HelloAndroid): the full demo, one page per feature.

Docs: https://drawnui.net
