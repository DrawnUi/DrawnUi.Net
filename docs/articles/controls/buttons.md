---
description: "DrawnUI button controls: SkiaButton with platform-specific styles, custom drawn content and tap handling, in XAML and fluent C#."
---

# Button Controls

DrawnUi provides highly customizable button controls with platform-specific styling and support for custom content.

## SkiaButton

`SkiaButton` is a versatile button control supporting different button styles, platform-specific appearance, and custom content. You can use the default content or provide your own child views. If you use conventional tags (`BtnText`, `BtnShape`), SkiaButton will apply its properties (like `Text`, `TextColor`, etc.) to those views automatically.

> **Note:** If you provide custom content, use the tags `BtnText` for your main label and `BtnShape` for the button background to enable property binding.

### Basic Usage

```xml
<draw:SkiaButton
    Text="Click Me"
    WidthRequest="120"
    HeightRequest="40"
    BackgroundColor="Blue"
    TextColor="White"
    CornerRadius="8"
    Tapped="OnButtonTapped" />
```

### Custom Content Example

```xml
<draw:SkiaButton>
    <draw:SkiaShape Tag="BtnShape" BackgroundColor="Red" CornerRadius="12" />
    <draw:SkiaLabel Tag="BtnText" Text="Custom" TextColor="Yellow" />
</draw:SkiaButton>
```

### Button Style Types

SkiaButton supports multiple style variants through the `ButtonStyle` property:

- `Contained`: Standard filled button with background color (default)
- `Outlined`: Button with outline border and transparent background
- `Text`: Button with no background or border, only text

```xml
<draw:SkiaButton
    Text="Outlined Button"
    ButtonStyle="Outlined"
    BackgroundColor="Blue"
    TextColor="Blue" />
```

### Platform-Specific Styling

Set the bindable `ControlStyle` property (XAML or code) to pick a look; `UsingControlStyle` is the resolved read-only value (`Platform` resolved to the running OS). Styles include:

- `Unset`: the DrawnUI default look
- `Platform`: the style matching the current OS
- `Cupertino`: iOS-style button
- `Material`: Android Material Design 2 button
- `Material3`: Android Material Design 3 (Material You) button
- `Windows`: Windows-style button

```xml
<draw:SkiaButton Text="Platform" ControlStyle="Platform" />
```

`ControlStyle` can be changed at runtime, the button rebuilds its content for the new style (see [platform styling](../advanced/platform-styling.md#changing-the-style-at-runtime)).

### Properties

| Property | Type | Description |
|----------|------|-------------|
| `Text` | string | Text displayed on the button |
| `TextColor` | Color | Color of the button text |
| `BackgroundColor` | Color | Background color of the button |
| `CornerRadius` | CornerRadius | Corner radius of the button (applied via `BtnShape`, default 8) |
| `ButtonStyle` | ButtonStyleType | Button style (Contained, Outlined, Text) |
| `ElevationEnabled` | bool | Whether the button has a shadow effect |
| `TextCase` | TextTransform | Text case transformation (None, Uppercase, Lowercase) |
| `FontSize` | double | Font size of the button text |
| `FontFamily` | string | Font family of the button text |
| `RespondsToGestures` | bool | False switches the button off: no taps, presses or keyboard, a tap on it stops there, screen readers report it disabled (default true). On MAUI `IsEnabled = false` does the same. `IsDisabled` is its obsolete opposite |
| `IsPressed` | bool | True while the button is pressed |
| `IconPosition` | IconPositionType | Position of icon (icon support planned) |
| `ApplyEffect` | SkiaTouchAnimation | Touch animation effect (`None`, `Ripple` (default), `Shimmer`) |

### Events

- `Tapped`: Raised when the button is tapped (use this one in XAML)
- `Up`, `Down`: Raised when the button is released or pressed down
- `Clicked`, `Pressed`, `Released`: `Action<SkiaButton, SkiaGesturesParameters>` callbacks for code-behind (tapped, pressed down, released). They are fields, not events, so XAML cannot set them.

### Icon Support

Icon support is planned. The `IconPosition` property exists, but icon rendering is not yet implemented.

---

### Accessibility and keyboard

A `SkiaButton` becomes an accessibility node when you give it a role: `AccessibilityRole = Aria.RoleButton` (its `Text` is the label), or `SkiaButton.DefaultAccessibilityRole = Aria.RoleButton` once at startup for every button. Then Tab reaches it and Enter or Space presses it; a button with `RespondsToGestures = false` (or `IsEnabled = false` on MAUI) is skipped by Tab, and screen readers read it as unavailable. Buttons in a container with `AccessibilityRole = Aria.RoleToolbar` are one Tab stop, the arrow keys move between them. See [Accessibility](../advanced/accessibility.md#keyboard-navigation).

## API XML Documentation

> The following methods in SkiaButton have been updated with XML documentation in the codebase:
> - `OnDown`, `OnUp`, `OnTapped`, `ApplyProperties`, `CreateDefaultContent`, `CreateCupertinoStyleContent`, `CreateMaterialStyleContent`, `CreateWindowsStyleContent`, `OnButtonPropertyChanged`, `FindViews`, `CreateClip`.

For more details, see the source code in `src/Shared/DrawnUi/Controls/Button/SkiaButton.cs`.