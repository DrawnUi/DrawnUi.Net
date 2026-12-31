# DrawnUI 3D add-on

> **Alpha.** Ready to build with today on every platform below. Names in the API can still change before the final version.

Real 3D inside a [DrawnUI](https://github.com/DrawnUi/DrawnUi.Net) screen, drawn on the GPU next to your labels, lists and buttons.

- **SkiaModel3D**: one glTF model or shapes made in code. Turn, zoom, play animations, react to taps on its parts.
- **SkiaScene3D**: many animated objects on one 2D field, for games.
- **SkiaWorld3D**: a full 3D world with its own camera, lights, shadows, weather and reflections.

```csharp
using DrawnUi.Add3d;

new SkiaModel3D(glbBytes)
{
    Animation = "Idle",
    PinchZoom = true,
    Shadows = true,
}
```

## Packages

| Your app | Package |
|---|---|
| .NET MAUI | DrawnUi.Maui.Add3d |
| iOS, Android, Mac Catalyst, macOS without MAUI | DrawnUi.iOS.Add3d, DrawnUi.Android.Add3d, DrawnUi.MacCatalyst.Add3d, DrawnUi.MacOS.Add3d |
| WPF, WinUI 3 | DrawnUi.Wpf.Add3d, DrawnUi.WinUI.Add3d |
| OpenTK on Windows, Linux and macOS | DrawnUi.OpenTk.Add3d |
| Blazor WebAssembly, WebAssembly without Blazor | DrawnUi.Blazor.Add3d, DrawnUi.Web.Add3d |
| KTX2 textures, with any package above | DrawnUi.Add3d.Ktx2, same version |

Browser apps with SkiaWorld3D set `<Add3DEnableWorld>true</Add3DEnableWorld>` in their project file.

[Guide](https://drawnui.net/articles/add3d.html) · [Live gallery](https://add3dnet.drawnui.net) · [Source](https://github.com/DrawnUi/DrawnUi.Net)
