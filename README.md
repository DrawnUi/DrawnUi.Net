# DrawnUi.Xaml

Compiles .NET MAUI XAML that uses DrawnUI controls to C# for DrawnUI on the web (Blazor WebAssembly), in WPF apps and in WinUI 3 apps. The same XAML files serve the MAUI app and its other heads.

It is a Roslyn source generator: XAML becomes C# while the project builds, there is no XAML parsing at runtime.

## Use

At the end of the project file:

```xml
<ItemGroup>
  <DrawnXaml Include="..\Client\App.xaml" Link="App.xaml" />
  <DrawnXaml Include="..\Client\Content\Screen.xaml" Link="Content\Screen.xaml" />
</ItemGroup>

<Import Project="..\DrawnUi.Xaml\build\DrawnUi.Xaml.targets" />
```

## Targets

`DrawnXamlTarget`, set in the project before the import, says what the project draws with:

| Value | Draws with | `OnPlatform` takes |
|---|---|---|
| `Web`, or not set | `DrawnUi.Blazor.Wasm` | `Default` |
| `Wpf` | `DrawnUi.Wpf` | `WPF`, then `Default` |
| `WinUI` | `DrawnUi.WinUI` | `WinUI`, then `Default` |

```xml
<PropertyGroup>
  <DrawnXamlTarget>Wpf</DrawnXamlTarget>
</PropertyGroup>
```

In a WPF or WinUI project:

- Put a `DrawnUiElement` named `Drawn` into the window or page, then `Drawn.DataContext = model; Drawn.Content = new BoardScreen();`. In WPF the `DataContext` of the window reaches it too.
- Create the class of the XAML `Application` once, before the first screen: it holds the resources.
- WPF and WinUI have classes of the same names (`Application`, `Window`, `Binding`, `Style`), so a file that works with the drawn ones starts with `using DrawnUi.Xaml;`.
- Tap commands run on the UI thread and may touch native controls. `AppThemeBinding` follows the theme of the WinUI app, in WPF the app theme chosen in Windows.

WPF XAML can also hold DrawnUI controls directly, inside `DrawnUiElement`. Use this generator when the same XAML files serve a MAUI app or the web too.

A value for WPF goes into the element form of `OnPlatform`, because MAUI's `{OnPlatform}` has no `WPF`:

```xml
<OnPlatform x:TypeArguments="x:String" Default="Everywhere else">
    <On Platform="WPF" Value="In WPF" />
</OnPlatform>
```

The canvas hands its binding context to what it draws: set it on the canvas (`DataContext` of `DrawnUiElement`), not on the screen.

A new target is one project, `src/DrawnUi.Xaml.<Target>`, that compiles the files of `src/DrawnUi.Xaml` against that head's package with the `DESKTOP` symbol. OpenTK can follow this way.

`samples/Web`, `samples/Wpf` and `samples/WinUI` show the same screen, `samples/Shared/BoardScreen.xaml`.

## Everything is drawn

A native MAUI class in XAML stops the build with the file and the line:

- `DUX001`: a native class (`Label`, `Border`, `SkiaMauiEntry`...), as an element, a `TargetType`, an `x:Type` or the owner of an attached property
- `DUX002`: a type that is in neither the project nor its references

## Supported

- `{Binding}` with `x:DataType` (typed, no reflection) and without, `Source`, `x:Reference`, `RelativeSource Self`, converters, `StringFormat`, `FallbackValue`, `TargetNullValue`
- `DataTrigger`, styles, resources and merged dictionaries, `DataTemplate`
- `StaticResource`, `x:Static`, `x:Type`, `AppThemeBinding` (read once), `OnPlatform` (see Targets)
- `AddGestures`: `CommandTapped`, `CommandLongPressing` with their parameters, `CommandPressed`, `AnimationTapped`, `AnimationPressed`, `TouchEffectColor`

Open, not supported yet: visual states, `DynamicResource`, a `Binding` inside a `Setter`, relative sources other than `Self`.

`IsVisible`, `InputTransparent` and `IsEnabled` are plain C# properties outside MAUI: bindings and setters reach them through `PlainProperties`. A control with `IsEnabled="False"` takes no input.

## Layout

- `src/DrawnUi.Xaml.SourceGen`: the generator. `Maui/` is .NET MAUI's own XAML generator, written there by `dev/import-maui.py`; change the script, not the files.
- `src/DrawnUi.Xaml`: what generated code calls at runtime.
- `src/DrawnUi.Xaml.Wpf`, `src/DrawnUi.Xaml.WinUI`: the same files compiled for WPF and for WinUI.
- `build/DrawnUi.Xaml.targets`: imported by the app.
- `dev/test.ps1`: all checks, for the web, WPF and WinUI (Windows).

`src/DrawnUi.Xaml.SourceGen/Maui` comes from [dotnet/maui](https://github.com/dotnet/maui) 10.0.80, MIT, see `LICENSE.txt` there.
