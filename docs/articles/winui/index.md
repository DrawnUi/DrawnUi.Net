---
description: "DrawnUI.NET for WinUI 3: put drawn controls, animations and whole drawn screens in a Windows App SDK app, beside native controls, without MAUI."
title: "WinUI 3 Controls Drawn with Skia"
---

# DrawnUI.NET for WinUI 3

Have a WinUI 3 app and want a screen or a card that looks exactly as you designed it? `DrawnUiElement` is a normal WinUI element. Put it anywhere in a page, beside native controls, as many as you need. Everything inside it is drawn with Skia, and MAUI is not involved.

It runs on Windows 10 1809 and newer, with .NET 10 and .NET 11.

## Your first drawn screen

Take any WinUI 3 app and add the package:

```bash
dotnet add package DrawnUi.WinUI
```

In its window, a native text on top and a drawn part below it:

```xml
<Window x:Class="MyApp.MainWindow"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:drawn="using:DrawnUi.WinUI"
        Title="MyApp">
    <Grid>
        <Grid.RowDefinitions>
            <RowDefinition Height="Auto" />
            <RowDefinition Height="*" />
        </Grid.RowDefinitions>

        <TextBlock Text="Native WinUI text" Margin="16" />
        <drawn:DrawnUiElement x:Name="Drawn" Grid.Row="1" />
    </Grid>
</Window>
```

Drawn controls are composed in C#, in the same file as the window's own code:

```csharp
using DrawnUi;
using DrawnUi.Draw;
using DrawnUi.Views;
using Microsoft.UI.Xaml;

namespace MyApp;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        Drawn.Canvas.BackgroundColor = Colors.DarkSlateBlue;

        Drawn.Content = new SkiaStack
        {
            Spacing = 16,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new SkiaLabel("Hello World")
                {
                    FontSize = 32,
                    TextColor = Colors.White,
                    HorizontalOptions = LayoutOptions.Center,
                },

                new SkiaButton("Tap me")
                {
                    BackgroundColor = Colors.DodgerBlue,
                    HorizontalOptions = LayoutOptions.Center,
                }
                .OnTapped(me => me.Text = "Tapped!"),
            }
        };
    }
}
```

Two lines are easy to miss:

- `using DrawnUi.Views;` brings `LayoutOptions`.
- `BackgroundColor` on the canvas. A GPU canvas that stays transparent shows the window's theme color, white or black. To let your page show through, set `RenderingMode="Default"` on the element: a software canvas is see-through.

## Fonts and startup

Register fonts once, in `App.xaml.cs`, before the window is created:

```csharp
protected override void OnLaunched(LaunchActivatedEventArgs args)
{
    Super.UseDrawnUi()
        .ConfigureFonts(fonts => fonts
            .AddFont("fonts/OpenSans-Regular.ttf", "FontText"))
        .Build();

    _window = new MainWindow();
    _window.Activate();
}
```

Fonts, images, Lottie and `.sksl` files are read from next to the exe, so mark each one as content in the project:

```xml
<ItemGroup>
  <Content Include="fonts\OpenSans-Regular.ttf" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

Settings you know from a MAUI app, such as `UseDesktopKeyboard` and `Logger`, go through `.WithSettings(new DrawnUiStartupSettings { ... })` before `Build()`. See [Startup Settings](../startup-settings.md).

## Living with the rest of the page

- **Size.** The element fills the place its parent gives it. Inside a `StackPanel` or a `ScrollViewer`, where that place has no end, set `Height` or `Width`.
- **Input.** With `Gestures="Enabled"`, the default, input that no drawn control used goes on to WinUI. `Lock` keeps every event in the canvas, for games. `Disabled` takes none.
- **GPU or software.** `RenderingMode` is `Accelerated` by default and is read when the element loads.
- **Data.** `DataContext` of the element becomes `BindingContext` of the canvas.
- **Hot Reload.** Give the element a `ContentBuilder` instead of `Content`, and the drawn part is built again after every C# Hot Reload.
- **At rest.** A canvas where nothing changes draws nothing. Call `Dispose()` on an element you remove for good.

## What you get

- Same controls, layouts, caching, animations, shaders and long lists as on other hosts, and [SkiaShell](../controls/shell.md) for pages, tabs and popups.
- Text input with `SkiaEditor`, through a native text box of Windows.
- [Tooltips and menus](../controls/tooltips-menus.md) in windows of their own, so they can go past the edge of your app.
- Keyboard navigation and screen readers through UI Automation.
- Add-ons: `DrawnUi.WinUI.Game` for games and `DrawnUi.WinUI.Add3d` for [3D](../add3d.md). 3D needs the `Accelerated` mode, which is the default.

## A plain exe

Three lines in your project file make a normal exe that starts without an installer. Windows App SDK files ship beside it.

```xml
<PropertyGroup>
  <WindowsPackageType>None</WindowsPackageType>
  <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>
  <EnableMsixTooling>true</EnableMsixTooling>
</PropertyGroup>
```

Keep all three: `EnableMsixTooling` puts compiled XAML resources into the published folder, and the app needs them to start.

```
dotnet publish -c Release -r win-x64 --self-contained true
```

Send the whole `publish` folder, with your fonts and images in it. You can delete the `.pdb` files first, they only help with debugging.

## Related

- [Platforms and Packages](../platforms.md)
- [Start from a Template](../templates.md)
- [Layouts](../layouts.md)
- [Fluent C#](../fluent-extensions.md)
- [DrawnUI.NET for WPF](../wpf/index.md)
