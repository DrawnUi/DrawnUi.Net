# DrawnUI.NET for WinUI 3

`DrawnUi.WinUI` hosts the DrawnUI rendering engine inside a WinUI 3 (Windows App SDK) window. One
`DrawnUiElement` is a normal WinUI element: put it anywhere in a page, beside native controls, as many
as you need. Everything inside it is drawn with SkiaSharp, on the GPU or in software.

Windows only, .NET 10 and .NET 11 (`net10.0-windows10.0.19041.0`, `net11.0-windows10.0.19041.0`), Windows 10 1809 and newer.

## Install

```bash
dotnet add package DrawnUi.WinUI
```

For games add `DrawnUi.WinUI.Game`: the `DrawnGame` base class shared with the other DrawnUI heads.

For 3D add `DrawnUi.WinUI.Add3d`: models from glTF files, scenes with many objects and shapes made in code, inside the same
canvas. The API is the one of every DrawnUI head (`SkiaModel3D`, `SkiaScene3D`). Sample:
[Add3dGalleryWinUI](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/WinUI/Samples/Add3dGalleryWinUI).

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

Drawn controls are composed in C#, as above, or in XAML, as below. `DataContext` of the element becomes the `BindingContext` of the canvas.
With `ContentBuilder` instead of `Content` the tree is rebuilt on every C# Hot Reload.

The element fills the place its parent gives it. Inside a `StackPanel` or a `ScrollViewer`, where that
place has no end, set `Height` (or `Width`).

An app without a package (`WindowsPackageType` = `None`) runs from a plain exe; with
`WindowsAppSDKSelfContained` = `true` the Windows App SDK files ship beside it.

## Drawn controls in XAML

```xml
<UserControl xmlns:drawn="using:DrawnUi.WinUI" xmlns:draw="using:DrawnUi.Draw" xmlns:local="using:MyApp" ...>
    <drawn:DrawnUiElement>
        <draw:SkiaScroll HorizontalOptions="Fill" VerticalOptions="Fill">
            <draw:SkiaStack Spacing="16" Padding="24">
                <draw:SkiaLabel Text="{x:Bind Model.Title, Mode=OneWay}" FontSize="24" TextColor="#6EA8FE" />
                <draw:SkiaButton Text="Save" Tapped="OnSaveTapped" />
                <draw:SkiaStack ItemsSource="{x:Bind Model.People}" Spacing="6">
                    <draw:SkiaStack.ItemTemplate>
                        <drawn:CellTemplate Cell="local:PersonCell" />
                    </draw:SkiaStack.ItemTemplate>
                </draw:SkiaStack>
            </draw:SkiaStack>
        </draw:SkiaScroll>
    </drawn:DrawnUiElement>
</UserControl>
```

- Data comes through `x:Bind`, one-time or `Mode=OneWay`; events take a handler or an `x:Bind` method. For a value
  that goes both ways, handle the control's changed event.
- `CellTemplate` makes list cells from a class: written in C#, or with a `.xaml` file of its own (`x:Class`, root
  `SkiaDynamicDrawnCell`) that fills itself in `SetContent`. `x:Bind` is for pages, not for cells.
- Grid cells: `draw:Grid.Column="1"`, `draw:Grid.Row="1"` inside a `draw:SkiaGrid`.
- Properties of type `float`, such as a gradient's `EndXRatio`: `EndXRatio="{drawn:Single Value=1}"`.
- Colors can be shared as resources: `<dui:Color x:Key="Accent">#FFC107</dui:Color>` with `xmlns:dui="using:DrawnUi"`, used
  as `{StaticResource Accent}`. `{Binding}`, `{ThemeResource}` and WinUI styles are for native controls.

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
- Mouse, wheel, touch, pen, context menu, keyboard through `KeyboardManager`.
- `SkiaEditor` types through a native text box, clipboard, emoji panel and input methods for Asian languages included: the word list opens at the caret. The touch keyboard is not tested yet.
- Tooltips, menus and dropdowns in windows of their own, past the edge of the app window.
- Full accessibility: keyboard (Tab and the arrow keys) and screen readers through UI Automation.
- `SkiaShell` for drawn navigation: pages, tabs, popups, modals, toasts.

## Samples

[HelloWinUI](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/WinUI/Samples/HelloWinUI): the full demo, one page per feature.

Docs: https://drawnui.net
