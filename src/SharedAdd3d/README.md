# DrawnUI 3D add-on

> **Alpha.** Ready to build with today on every platform below. Names in the API can still change before the final version.

Real 3D inside a [DrawnUI](https://github.com/DrawnUi/DrawnUi.Net) screen, drawn on the GPU next to your labels, lists and buttons.

- **SkiaModel3D**: one glTF model or shapes made in code. Turn, zoom, play animations, react to taps on its parts.
- **SkiaScene3D**: many animated objects on one 2D field, for games.
- **SkiaWorld3D**: a full 3D world with its own camera, lights, shadows, rain, fog and reflections.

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

## What's New 11.0.1

- Full 3D worlds: `SkiaWorld3D` draws a scene with its own camera, sun, shadows, fog, rain, wet surfaces, particles and reflections, on Windows, Android, iPhone, Mac, Linux and in the browser
- 3D without MAUI: packages for WPF, WinUI 3, Android, iOS, Mac Catalyst, macOS, OpenTK, Blazor and pure WebAssembly
- Animated glTF models in worlds too: play, hold and blend clips, every copy with its own pose
- New models appear while the picture keeps moving, and detailed models are ready sooner on iPhone
- Glass and clear coat in every 3D control, brushed metal in `SkiaModel3D` and `SkiaScene3D`, from code or from your glTF file
- Textures: WebP, and compressed KTX2 with the package `DrawnUi.Add3d.Ktx2`. Transparent pictures keep their color at the edges
- Studio lights for models and scenes: add soft boxes to an HDR panorama with `StudioPanel`
- Soft shadows with 1, 4, 9 or 16 samples (`ShadowSamples`), and spot light shadows with finer detail
- Soft shade in corners, HDR light and sharp shadows near the camera for worlds, on every platform, phones included. Your app turns them on: `SetAmbientOcclusion`, `SetHdr`, `SetNearShadows`
- Your own shaders in `SkiaModel3D`, `SkiaScene3D` and `SkiaWorld3D`: write one SkSL text, it runs on OpenGL, WebGL2, Vulkan and Metal. In a world, write only what is different in `void surface(inout Surface3D s)` and call `world.SetMaterialShader(roof, new MaterialShader3D(sksl))`
- Browser apps work on websites with a strict Content Security Policy: `script-src` needs only `'wasm-unsafe-eval'`, as for every .NET web app
- Apps with 3D are smaller on iPhone, Android, Windows and Linux
- Upgrading: use DrawnUI 1.11.0.16 or newer, and `DrawnUi.Add3d.Ktx2` in the same version as your 3D package
