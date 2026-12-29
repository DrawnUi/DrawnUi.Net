# DrawnUi.Xaml

Compiles .NET MAUI XAML that uses DrawnUI controls to C# for DrawnUI on the web (Blazor WebAssembly), in WPF apps and in WinUI 3 apps. The same XAML files serve the MAUI app and its other heads.

It is a Roslyn source generator: XAML becomes C# while the project builds, there is no XAML parsing at runtime.

## Use

Add the package of your app: `DrawnUi.Blazor.Xaml`, `DrawnUi.Wpf.Xaml` or `DrawnUi.WinUI.Xaml`. Then list the XAML files in the project file:

```xml
<ItemGroup>
  <DrawnXaml Include="..\Client\App.xaml" Link="App.xaml" />
  <DrawnXaml Include="..\Client\Content\Screen.xaml" Link="Content\Screen.xaml" />
</ItemGroup>
```

## Packages

| Package | Draws with | `OnPlatform` takes |
|---|---|---|
| `DrawnUi.Blazor.Xaml` | `DrawnUi.Blazor.Wasm` | `Default` |
| `DrawnUi.Wpf.Xaml` | `DrawnUi.Wpf` | `WPF`, then `Default` |
| `DrawnUi.WinUI.Xaml` | `DrawnUi.WinUI` | `WinUI`, then `Default` |

In a WPF or WinUI project:

- Put a `DrawnUiElement` named `Drawn` into the window or page, then `Drawn.DataContext = model; Drawn.Content = new BoardScreen();`. In WPF the `DataContext` of the window reaches it too.
- Create the class of the XAML `Application` once, before the first screen: it holds the resources.
- WPF and WinUI have classes of the same names (`Application`, `Window`, `Binding`, `Style`), so a file that works with the drawn ones starts with `using DrawnUi.Xaml;`.
- Tap commands run on the UI thread and may touch native controls. `AppThemeBinding` follows the app theme chosen in Windows in WPF, and takes the theme the WinUI app starts with.

WPF XAML can also hold DrawnUI controls directly, inside `DrawnUiElement`. Use this generator when the same XAML files serve a MAUI app or the web too.

A value for WPF goes into the element form of `OnPlatform`, because MAUI's `{OnPlatform}` has no `WPF`:

```xml
<OnPlatform x:TypeArguments="x:String" Default="Everywhere else">
    <On Platform="WPF" Value="In WPF" />
</OnPlatform>
```

The canvas hands its binding context to what it draws: set it on the canvas (`DataContext` of `DrawnUiElement`), not on the screen.

The Departures samples, `src/Blazor/Samples/DeparturesWeb`, `src/Wpf/Samples/DeparturesWpf` and `src/WinUI/Samples/DeparturesWinUI`, show the same screen, `src/Shared/Samples/Departures/BoardScreen.xaml`.

## Everything is drawn

A native MAUI class in XAML stops the build with the file and the line:

- `DUX001`: a native class (`Label`, `Border`, `SkiaMauiEntry`...), as an element, a `TargetType`, an `x:Type` or the owner of an attached property
- `DUX002`: a type that is in neither the project nor its references
- `DUX003`: `TemplatedParent`, or a `Setter` with `TargetName`

## Supported

- `{Binding}` with `x:DataType` (typed, no reflection) and without, `Source`, `x:Reference`, converters, `StringFormat`, `FallbackValue`, `TargetNullValue`
- `RelativeSource`: `Self`, `FindAncestor`, `FindAncestorBindingContext`, with `AncestorLevel`; the source is looked up again when the control moves
- styles with `BasedOn`, resources of the app and of a control, merged dictionaries, `DataTemplate`
- a `Setter` takes a plain value, a `{Binding}`, `{DynamicResource}` or `{AppThemeBinding}`, in styles, triggers and visual states
- `StaticResource`, `DynamicResource`, `x:Static`, `x:Type`, `OnPlatform` (see Packages)
- `AppThemeBinding` follows `Application.UserAppTheme` while the app runs; in WPF also the theme chosen in Windows. In WinUI the theme of the host is read at the start, in a browser it is light
- `DataTrigger` and `Trigger`, on a control and in `Style.Triggers`
- visual states, on a control and in a style: `Normal` and `Disabled` follow `IsEnabled`, others come from `VisualStateManager.GoToState` or from `StateTrigger` and `CompareStateTrigger`
- `AddGestures`: `CommandTapped`, `CommandMultiTapped` (with `MultiTapCount` and `MultiTapGapMs`), `CommandLongPressing` with their parameters, `CommandPressed`, `AnimationTapped`, `AnimationPressed`, `TouchEffectColor`

What wins, as on MAUI: a visual state, then a trigger, then the control's own value, then its style.

Change colors for the whole app while it runs: use them as `{DynamicResource}` and set the key again, `Application.Current.Resources["Accent"] = color`, or replace a dictionary in `MergedDictionaries`.

Not in the drawn version, the build stops with file and line: `MultiTrigger`, `EventTrigger`, `ControlTemplate`, `AdaptiveTrigger` and the other state triggers of MAUI.

A `Style` without `x:Key` in the app's resources reaches every control of its type. In the resources of a control it reaches the controls of its type in that control and below it, written in the same file, templates included. It does not reach into a control with a XAML file of its own, nor controls made in C#: give it a key and name it there, or put it into the app's resources.

`IsVisible`, `InputTransparent` and `IsEnabled` are plain C# properties outside MAUI: bindings and setters reach them through `PlainProperties`. A control with `IsEnabled="False"` takes no input.

## In this repository

- `src/Shared/Addons/DrawnUi.Xaml.SourceGen`: the generator. `Maui/` is .NET MAUI's own XAML generator, written there by `dev/xaml/import-maui.py`; change the script, not the files.
- `src/SharedXaml`: what generated code calls at runtime, and the build file of the packages.
- `src/<head>/Addons/DrawnUi.<head>.Xaml`: the packages. They compile the same files, WPF and WinUI with the `DESKTOP` symbol.
- `dev/xaml/test.ps1`: all checks, for the web, WPF and WinUI (Windows).
- A project in this repository imports `src/SharedXaml/DrawnUi.Xaml.Source.targets` at its end instead of using a package.

`src/Shared/Addons/DrawnUi.Xaml.SourceGen/Maui` comes from [dotnet/maui](https://github.com/dotnet/maui) 10.0.80, MIT, see `LICENSE.txt` there.
