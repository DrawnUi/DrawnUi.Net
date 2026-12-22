---
description: "Frequently asked questions about DrawnUI: what it is, where it runs, how it works with your framework, and how to get the best performance."
---

# Frequently Asked Questions

If you are using DrawnUI in the browser or inside a Blazor app, also see the dedicated [Blazor FAQ](blazor/faq.md).

## 🤔 Onboarding

**Q: What is the difference between DrawnUi and other drawn frameworks?**  
A: DrawnUI is an umbrella for multiple .NET targets. It doesn't tend to replace those, but to marry them. It gives you the same drawn layout and controls model across:

- `DrawnUi.Maui` for .NET MAUI
- `DrawnUi.Blazor.Wasm` for browser-side Blazor rendering
- `DrawnUi.Blazor.Server` for server-backed Blazor rendering
- `DrawnUi.Web` for pure WebAssembly apps without Blazor
- `DrawnUi.Wpf` for WPF apps
- `DrawnUi.OpenTk` for OpenTK desktop windows on Windows and Linux
- `DrawnUi.Net` for console/server and headless .NET scenarios

If you are choosing a host first, start with [Platforms and Packages](platforms.md).

**Q: Which package do I install?**  
A: Choose by host:

- install `DrawnUi.Maui` for native MAUI apps
- install `DrawnUi.Blazor.Wasm` when DrawnUI should render locally in the browser
- install `DrawnUi.Blazor.Server` for Blazor Server and `InteractiveServer`
- install `DrawnUi.Web` for a standalone WebAssembly app without Blazor
- install `DrawnUi.Wpf` for WPF apps
- install `DrawnUi.OpenTk` for OpenTK desktop apps and games
- install `DrawnUi.Net` for platform-agnostic, headless, or harness-style .NET usage

See also [Platforms and Packages](platforms.md), [Blazor FAQ](blazor/faq.md), and [DrawnUi.Net](net/index.md).

**Q: Why choose drawn over native UI?**  
A: Rather a freedom choice to draw what you want and how you see it.  
It also can be more performant to draw a complex UI on just one canvas instead of composing it with many native views.

**Q: Do I need to know how to draw on a canvas??**  
A: No, you can start by using prebuilt drawn controls and customize them. All controls are initially designed to be subclassed, customized, and almost every method is virtual. 

**Q: Can I still use XAML?**  
A: Yes, in the **MAUI** and **WPF** hosts. DrawnUI on MAUI supports both XAML and code-behind; on WPF, drawn controls are declared in WPF XAML. In **Blazor**, the host surface is Razor with a `Canvas` component instead of XAML. In `DrawnUi.Net`, there is no XAML host at all.

**Q: Can I avoid using XAML at all costs?**  
A: Yes. You can build DrawnUI entirely in C#.

- on MAUI, use code-behind instead of XAML
- on Blazor, build your drawn tree in C# and host it inside Razor `Canvas`
- on `DrawnUi.Net`, use the same drawn control tree without a UI framework host

**Q: How do I create custom controls with DrawnUI?**  
A: Inherit from `SkiaControl` for basic controls or `SkiaLayout` for containers etc. Override the `Paint` method to draw with SkiaSharp.

**Q: Can I embed native MAUI controls inside DrawnUI?**  
A: Yes, on the **MAUI** host. Use `SkiaMauiElement` to embed native MAUI controls like WebView inside your DrawnUI canvas. That answer is MAUI-specific and does not apply to Blazor or `DrawnUi.Net`.

**Q: Can I use DrawnUI in Blazor?**  
A: Yes. Use `DrawnUi.Blazor.Wasm` when the DrawnUI surface should stay local in the browser, and `DrawnUi.Blazor.Server` when the surface should be server-owned. See [Blazor FAQ](blazor/faq.md).

**Q: Can I use DrawnUI without MAUI or Blazor?**  
A: Yes. Use `DrawnUi.Wpf`, `DrawnUi.OpenTk` or `DrawnUi.Web` for apps with a window or a browser page, and `DrawnUi.Net` for platform-agnostic .NET scenarios such as headless rendering, image/PDF generation, control harnesses, and shared-layout debugging. See [DrawnUi.Net](net/index.md).

**Q: Possible to create a game with DrawnUI?**  
A: Well, since you draw, why not just draw a game instead of a business app. DrawnUI comes with gaming helpers and custom accelerated platform views to assure a smooth display-synched rendering.

**Q: Why is SkiaWhatever control is missing from DrawnUI?**  
A: Initially this library was created to allow one to create custom drawn controls with ease, and it is a toolbox for crafters. Please consider making a  PR with your drawn control or open a discussion about a drawn control to be included along with DrawnUI.


## Technical Questions

**Q: How do I create custom controls with DrawnUI?**  
A: Subclass `SkiaControl` for custom, `SkiaLayout` for container etc, . Override the `Paint` method to draw with SkiaSharp on the canvas provided inside drawing context.

**Q: Can I embed native MAUI controls inside DrawnUI?**  
A: Yes, on the **MAUI** host. Use `SkiaMauiElement` to embed native MAUI controls like WebView inside your DrawnUI canvas.

**Q: Can I use MAUI's default `Resources/Images` folder?**  
A: Yes: `native://` loads the app's own `Resources/Images` in a `SkiaImage` (`Source="native://dotnet_bot.png"`, an svg as `native://logo.svg`), at the density of the screen, on Android, iOS, Mac Catalyst and Windows. The same `native://` code works on the other heads too: on WPF it loads project images with build action `Resource`, elsewhere the file next to the exe or on the site. DrawnUI's own assets (svg, Lottie, shaders, images by plain file name) live in `Resources/Raw` and its subfolders. Use lowercase file names for resources: iOS reads only those. See [Images](controls/images.md#loading-from-different-sources).

**Q: How do I change SkiaSvg source not from file/url?**  
A: set `SvgString` property to svg text string.

**Q: Why my scroll is resetting at all time while I properly use ObservableCollection for LoadMore?**  
A: Check that your custom ObservableRangeCollection sends one `Add` event when adding a range of items, not `Reset`. A `Reset` rebuilds the list and scrolls it back to the start.

**Q: How do I change SkiaImage source not from file/url?**  
A: set directly: `mySkiaImage.SetImageInternal(skiaImage)`.

**Q: How do I prevent touch events from passing through overlapping controls?**  
A: Use the `BlockGesturesBelow="True"` property on the top control. Note that `InputTransparent` makes the control itself avoid gestures, not controls below.

**Q: How do I internally rebuild the ItemsSource?**  
A: Directly call `layout.ApplyItemsSource()`.

**Q: How to make images to Fade-In when loaded?**
A: Subclass `SkiaImage` to define your animation:

```csharp
public class BannerImage : SkiaImage
{
    public override void OnSuccess(string source)
    {
        base.OnSuccess(source);

        this.Opacity = 0.01;
        _ = this.FadeToAsync(1, 300, Easing.SinIn);
    }
}
```

**Q: How to expand button hitbox?**

A: Every drawn control can do that:

```csharp
public override SKRect CreateHitRect()
{
    var ret = base.CreateHitRect();
    ret.Inflate(10*RenderingScale, 10*RenderingScale);
    return ret;
}
```

**Q: How to reduce battery drain/heat on iPhone in constant sceen updates scenarios?**
A: Might be Apple Metal specifics, cap FPS:

```csharp
#if IOS //spare battery because apple metal is draining much. android is not affected at the same level.
            Super.MaxFps = 30;
#endif
```

## Troubleshooting
 
**Q: Why is scrolling/rendering slow?**  

**Solutions:**
1. Always use cache for layers of controls:
   * Do NOT cache scrolls/heavily animated controls and above
   * `UseCache = SkiaCacheType.Operations` for labels and svg
   * `UseCache = SkiaCacheType.Image` for complex layouts, buttons etc
   * `UseCache = SkiaCacheType.ImageComposite` for complex layouts where a region changes while others remain static, like a stack with different user-handled controls.
   * `UseCache = SkiaCacheType.ImageDoubleBuffered` for equally sized recycled cells. Will show old cache while preparing new one in background.
   * `UseCache = SkiaCacheType.GPU` for small static overlays like headers, navbars.
   * A control with a shader effect reading `iImage1` needs an image-backed cache — `Image`, `ImageDoubleBuffered`, `GPU` or `ImageComposite`. `Operations` stores a picture and no image, so the effect gets no texture of the control (`SkiaControl.Shared.cs:417`, `CachedObject.cs:209-215`).
2. Check that you do not have some logging running for every rendering frame.

**Q: Why isn't my UI updating when ViewModel properties change:**  

**Solutions:**
1. Ensure ViewModel implements `INotifyPropertyChanged`
2. Check that property either has a static bindable property or calls `OnPropertyChanged()` in the setter.
3. Check that property names match exactly; use `nameof()`.
4. Ensure all your overrides, if any, of `void OnPropertyChanged([CallerMemberName] string propertyName = null)` have a `[CallerMemberName]` attribute.

---


**Can't find the answer to your question?** → 
* Please start with [Platforms and Packages](platforms.md) to pick the correct host and sample lane.
* For MAUI-oriented walkthroughs, check out [MAUI Tutorials and Host Notes](maui/tutorials.md).
* For browser-hosted questions, check out [Blazor FAQ](blazor/faq.md).
* [Ask in GitHub Discussions](https://github.com/DrawnUi/DrawnUi.Net/discussions) - The community is here to help!


