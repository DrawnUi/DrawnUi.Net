# DrawnUi.Xaml

Compiles .NET MAUI XAML that uses DrawnUI controls to C# for DrawnUI on the web (Blazor WebAssembly) and in WinUI 3 apps. The same XAML files serve the MAUI app and its other heads.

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
| `WinUI` | `DrawnUi.WinUI` | `WinUI`, then `Default` |

```xml
<PropertyGroup>
  <DrawnXamlTarget>WinUI</DrawnXamlTarget>
</PropertyGroup>
```

In a WinUI project:

- Put the drawn screen into a page: `<drawn:DrawnUiElement x:Name="Drawn" />`, then `Drawn.DataContext = model; Drawn.Content = new BoardScreen();`.
- Create the class of the XAML `Application` once, before the first screen: it holds the resources.
- WinUI has classes of the same names (`Application`, `Window`, `Binding`, `Style`), so a file that works with the drawn ones starts with `using DrawnUi.Xaml;`.
- Tap commands run on the UI thread and may touch native controls. `AppThemeBinding` follows the theme of the WinUI app.

The canvas hands its binding context to what it draws: set it on the canvas (`DataContext` of `DrawnUiElement`), not on the screen.

A new target is one project, `src/DrawnUi.Xaml.<Target>`, that compiles the files of `src/DrawnUi.Xaml` against that head's package with the `DESKTOP` symbol. WPF and OpenTK can follow this way.

`samples/WinUI` and `samples/Web` show the same screen, `samples/Shared/BoardScreen.xaml`.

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
- `src/DrawnUi.Xaml.WinUI`: the same files compiled for WinUI.
- `build/DrawnUi.Xaml.targets`: imported by the app.
- `dev/test.ps1`: all checks, for the web and for WinUI (Windows).

`src/DrawnUi.Xaml.SourceGen/Maui` comes from [dotnet/maui](https://github.com/dotnet/maui) 10.0.80, MIT, see `LICENSE.txt` there.
