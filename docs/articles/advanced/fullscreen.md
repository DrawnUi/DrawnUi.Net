---
description: "Make a DrawnUI app fill the screen and bring its window back with one call, on Windows, Mac Catalyst and in the browser, and follow every change with one event."
---

# Fullscreen

`Super.SetFullscreen(true)` makes the app fill the screen, `Super.SetFullscreen(false)` brings back its window. `Super.IsFullscreen` tells where the app is now, and `Super.FullscreenChanged` reports every change.

| Host | What `SetFullscreen(true)` does |
|---|---|
| Windows: WPF, OpenTK, MAUI | borderless window over its monitor; `false` restores the window's size and place |
| Mac Catalyst | the window's own full screen, in its own Space, as the green window button does |
| Browser: Blazor, DrawnUi.Web | the page goes fullscreen; the user leaves with Esc |
| Android, iOS | nothing: phone apps fill the screen already, see `MobileIsFullscreen` in [Safe Insets](../layouts.md#safe-insets) |

## Fullscreen button

```csharp
SkiaButton _fullscreenButton;

SkiaControl BuildFullscreenButton()
{
    Super.FullscreenChanged += OnFullscreenChanged;

    return new SkiaButton(Super.IsFullscreen ? "Exit fullscreen" : "Fullscreen")
        .OnTapped(me => Super.SetFullscreen(!Super.IsFullscreen))
        .Assign(out _fullscreenButton);
}

void OnFullscreenChanged(object sender, bool on)
{
    _fullscreenButton.Text = on ? "Exit fullscreen" : "Fullscreen";
}

// when the page goes away
// Super.FullscreenChanged -= OnFullscreenChanged;
```

- `FullscreenChanged` comes on the UI thread, once per change. It also comes when the user or the system changes it: Esc in the browser, a restored window.
- In the browser, call `SetFullscreen` from a tap or a key handler: browsers allow fullscreen only right after the user's input. When the browser refuses, `IsFullscreen` keeps the state the app stayed in.
- `FullscreenChanged` is static: unsubscribe when the page that listens goes away.
