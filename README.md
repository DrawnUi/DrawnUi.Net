# DrawnUi.Xaml

Compiles .NET MAUI XAML that uses DrawnUI controls to C# for DrawnUI on the web (Blazor WebAssembly). The same XAML files serve the MAUI app and its web head.

It is a Roslyn source generator: XAML becomes C# while the web project builds, there is no XAML parsing at runtime.

## Use

At the end of the web project file:

```xml
<ItemGroup>
  <DrawnXaml Include="..\Client\App.xaml" Link="App.xaml" />
  <DrawnXaml Include="..\Client\Content\Screen.xaml" Link="Content\Screen.xaml" />
</ItemGroup>

<Import Project="..\DrawnUi.Xaml\build\DrawnUi.Xaml.targets" />
```

## Everything is drawn

A native MAUI class in XAML stops the build with the file and the line:

- `DUX001`: a native class (`Label`, `Border`, `SkiaMauiEntry`...), as an element, a `TargetType`, an `x:Type` or the owner of an attached property
- `DUX002`: a type that is in neither the project nor its references

## Supported

- `{Binding}` with `x:DataType` (typed, no reflection) and without, `Source`, `x:Reference`, `RelativeSource Self`, converters, `StringFormat`, `FallbackValue`, `TargetNullValue`
- `DataTrigger`, styles, resources and merged dictionaries, `DataTemplate`
- `StaticResource`, `x:Static`, `x:Type`, `AppThemeBinding` (read once), `OnPlatform` (takes `Default`)
- `AddGestures`: `CommandTapped`, `CommandLongPressing` with their parameters, `CommandPressed`, `AnimationTapped`, `AnimationPressed`, `TouchEffectColor`

Not supported: visual states, `DynamicResource`, a `Binding` inside a `Setter`, relative sources other than `Self`.

`IsVisible`, `InputTransparent` and `IsEnabled` are plain C# properties on the web: bindings and setters reach them through `PlainProperties`. A control with `IsEnabled="False"` takes no input.

## Layout

- `src/DrawnUi.Xaml.SourceGen`: the generator. `Maui/` is .NET MAUI's own XAML generator, written there by `dev/import-maui.py`; change the script, not the files.
- `src/DrawnUi.Xaml`: what generated code calls at runtime.
- `build/DrawnUi.Xaml.targets`: imported by the web project.
- `dev/test.ps1`: all checks.

`src/DrawnUi.Xaml.SourceGen/Maui` comes from [dotnet/maui](https://github.com/dotnet/maui) 10.0.80, MIT, see `LICENSE.txt` there.
