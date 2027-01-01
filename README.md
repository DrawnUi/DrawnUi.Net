# DrawnUI for .NET

![DrawnUI for .NET: the Hello app in WPF windows and in .NET MAUI on Android phones](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Net/main/.github/images/banner.png)

![NuGet DrawnUi.Net](https://img.shields.io/nuget/v/DrawnUi.Net.svg)
![License](https://img.shields.io/github/license/DrawnUi/DrawnUi.Net.svg)
[![PRs Welcome](https://img.shields.io/badge/PRs-Welcome-brightgreen.svg?style=flat)](https://github.com/DrawnUi/DrawnUi.Net/blob/main/CONTRIBUTING.md)

Build rich, fluid UI by drawing it. Every control is painted on one hardware-accelerated canvas by DrawnUI, a
rendering engine on [SkiaSharp](https://github.com/mono/SkiaSharp) that works along your framework: .NET MAUI,
WPF, WinUI 3, OpenTK, Blazor and WebAssembly, or a native .NET app for Android, iOS or Mac. Compose it in C# code,
XAML or Razor, the way you already work.

**.NET 9 apps:** use [1.10.9.20](https://github.com/DrawnUi/DrawnUi.Net/releases/tag/1.10.9.20), which targets .NET 9 and .NET 10. Version 1.11 and later target .NET 10 and .NET 11.

**Try in browser:**

| [![Hello app in DrawnUI for Blazor](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Net/main/.github/images/try-hello.jpg)](https://helloblazor.drawnui.net) | [![Dungeon Run game in DrawnUI for Blazor](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Net/main/.github/images/try-dungeon.jpg)](https://dungeonblazor.drawnui.net) | [![DrawFiddle playground](https://raw.githubusercontent.com/DrawnUi/DrawnUi.Net/main/.github/images/try-fiddle.jpg)](https://drawfiddle.com) |
| :---: | :---: | :---: |
| **[Hello app](https://helloblazor.drawnui.net)** | **[Game proto](https://dungeonblazor.drawnui.net)** | **[Playground](https://drawfiddle.com)** |
| Blazor sample, same app available for other frameworks | Blazor pseudo-3D runner | Write C#, TSX or Rust and run it |

More samples for .NET, React and Rust, in the browser and on devices: [Sample apps](https://drawnui.net/articles/sample-apps.html)

Docs: [drawnui.net](https://drawnui.net)

```csharp
Content = new Canvas
{
    RenderingMode = RenderingModeType.Accelerated,
    Gestures = GesturesMode.Enabled,
    Content = new SkiaStack
    {
        Spacing = 8,
        VerticalOptions = LayoutOptions.Center,
        Children =
        {
            new SkiaLabel("Hello World") { FontSize = 32, HorizontalOptions = LayoutOptions.Center },
            new SkiaButton("Tap me") { HorizontalOptions = LayoutOptions.Center }
                .OnTapped(me => me.Text = "Tapped!"),
        }
    }
};
```

## Packages

DrawnUI for .NET MAUI:

* `DrawnUi.Maui` - Android, iOS, Mac Catalyst and Windows.

DrawnUI.NET, no MAUI needed:

* `DrawnUi.Wpf` - drawn controls inside WPF windows.
* `DrawnUi.WinUI` - drawn controls inside WinUI 3 windows.
* `DrawnUi.Android` - native Android apps.
* `DrawnUi.iOS` - native iPhone and iPad apps.
* `DrawnUi.MacCatalyst` - Mac Catalyst apps.
* `DrawnUi.MacOS` - native Mac apps (AppKit), macOS 15 or newer.
* `DrawnUi.OpenTk` - Windows, Linux and macOS desktops.
* `DrawnUi.Blazor.Wasm` - Blazor WebAssembly in the browser.
* `DrawnUi.Blazor.Server` - drawn surfaces served by Blazor Server.
* `DrawnUi.Web` - pure WebAssembly in the browser, no Blazor needed.
* `DrawnUi.Net` - rendering on any .NET host: console, server, tests.

## One family

DrawnUI for .NET is the same engine as [DrawnUI for React](https://github.com/DrawnUi/DrawnUi.React) (TypeScript on
CanvasKit in the browser) and [DrawnUI for Rust](https://github.com/DrawnUi/DrawnUi.Rust) (Windows, macOS, Linux,
iOS, Android and the web): the same controls, property names, layout and drawing rules. What you learn here works
there, and screens move between them.

## What you get, all drawn on one canvas

* **Layouts:** stacks, rows, grids, wrap and masonry, layers with any alignment.
* **Lists that stay smooth:** recycled cells over huge collections, items of different heights, load more at both ends.
* **Animations:** a frame loop for anything, Lottie and GIF, spritesheets, at the display's full frame rate.
* **Transforms in 2D and 3D:** rotate, scale, skew, perspective and depth; taps still land on the right control.
* **Gestures:** tap, long press, pan, pinch, swipe, drag to reorder, mouse hover, right-click menus.
* **Effects and shaders:** filters, shadows, blur and glass, SkSL shaders on any control, shader transitions.
* **Navigation:** shell with pages, popups, modals, toasts, carousel and drawer.
* **Text:** rich spans, markdown, right-to-left scripts, emoji and symbols, a drawn text editor.
* **Keyboard:** Tab, arrows, Enter and Escape move through every control, list, menu and dialog.
* **Accessibility:** screen readers read your drawn UI on every platform (Narrator, NVDA, VoiceOver, TalkBack, Orca, browser readers).
* **Fast:** caching, drawing only what is on screen, an idle canvas that uses no CPU.
* **Tested:** covered by 1k+ automated tests.
* **Games:** a game loop and sprites.
* **AI-ready:** [skill files](https://drawnui.net/llms.txt) teach coding agents to build with it.

## MIT, everywhere

DrawnUI is MIT licensed in every language and on every platform: desktop, mobile, web and embedded devices. Ship it in commercial products with no attribution badge, no about screen and no per-device royalty.

Please star ⭐ if you like it!

## Addons

* Create games: `DrawnUi.Maui.Game`, `DrawnUi.Wpf.Game`, `DrawnUi.WinUI.Game`, `DrawnUi.Android.Game`, `DrawnUi.iOS.Game`, `DrawnUi.MacCatalyst.Game`, `DrawnUi.MacOS.Game`, `DrawnUi.OpenTk.Game`, `DrawnUi.Blazor.Game`, `DrawnUi.Web.Game`, `DrawnUi.Net.Game`.
* Real 3D models inside your screens: `DrawnUi.Maui.Add3d`, `DrawnUi.Wpf.Add3d`, `DrawnUi.WinUI.Add3d`, `DrawnUi.Android.Add3d`, `DrawnUi.iOS.Add3d`, `DrawnUi.MacCatalyst.Add3d`, `DrawnUi.MacOS.Add3d`, `DrawnUi.OpenTk.Add3d`, `DrawnUi.Blazor.Add3d`, `DrawnUi.Web.Add3d` - see [3D](https://drawnui.net/articles/add3d.html). `DrawnUi.Add3d.Ktx2` adds KTX2 textures.
* One MAUI XAML file with DrawnUI controls for several apps: `DrawnUi.Wpf.Xaml`, `DrawnUi.WinUI.Xaml`, `DrawnUi.Blazor.Xaml` - see [how to use it](https://github.com/DrawnUi/DrawnUi.Net/blob/main/src/SharedXaml/README.md).
* .NET MAUI only: `DrawnUi.MauiGraphics`
* .NET MAUI only: `DrawnUi.Maui.MapsUi` - maps with OpenStreetMap tiles, see its [README](https://github.com/DrawnUi/DrawnUi.Net/blob/main/src/Maui/Addons/DrawnUi.Maui.MapsUi/README.md).
* .NET MAUI only: `DrawnUi.Maui.Camera` - [Separate repo](https://github.com/taublast/DrawnUi.Maui.Camera).

---

## Quick start

1. You need an AI coding agent (Claude Code, Codex, Cursor) and Node.js.
2. Add the skills: `npx skills add DrawnUi/DrawnUi.Skills`
3. In an empty folder, ask your agent: "build me a habit tracker for desktop, phone and web"

It checks your machine, builds the app in Rust (or C# or React, if you ask for it) and runs it on desktop, in the browser and on your phone.

## Resources

👉 [Docs and Samples](https://drawnui.net)   
🤖 [AI skills](https://drawnui.net/llms.txt)   
🤩 [Fiddle](https://drawfiddle.com)   
⛹️ [Pong in pure WASM](https://pong.appomobi.com/)

## What's New 1.11.0.16

  * Submenus: `PopupWindowOptions.Beside` opens a popup next to the menu line it belongs to, or on its other side where the screen ends. The menu keeps its lines in place while its submenu is open
  * ScrollToIndex puts a row exactly in the middle or at the end of the view, also in a scroll with a Header
  * Android, with and without MAUI: the Vulkan canvas keeps drawing when a GPU driver interrupts a wait

### 1.11.0.15

  * New platforms, no MAUI needed: DrawnUI.NET for WinUI 3, Android, iOS, Mac Catalyst and macOS, each with its own package and [starter app](https://github.com/DrawnUi/DrawnUi.Net/tree/main/tpls)
  * One MAUI XAML file for several apps: `DrawnUi.Wpf.Xaml`, `DrawnUi.WinUI.Xaml` and `DrawnUi.Blazor.Xaml` compile it to C# while your app builds. See [how to use it](https://github.com/DrawnUi/DrawnUi.Net/blob/main/src/SharedXaml/README.md)
  * WPF XAML: data templates, styles, triggers and dynamic resources work on drawn controls, and bindings use the mode each property declares
  * Symbols and color emoji on every platform: add `fonts.AddSymbols()` and `fonts.AddEmojis()` in ConfigureFonts, then set `FontFamilyFallback = "FontSymbols, FontEmoji"` on a label
  * Double tap, or any number of taps, in one line: `OnTapped(2, ...)` in C#, `AddGestures.CommandMultiTapped` in XAML. A short tap stays a tap while your app is busy
  * A long press belongs to a finger that rests: once a finger has moved 16 points, it only scrolls or drags. Works the same on phones and in browser
  * Hold a row for a moment, then drag it: the drag stays with that row
  * Lists keep their place when rows are added or removed at the top, and rows take their right places at once after an insert, a replacement or a removal; snapping lists come to rest on an item, and ScrollToIndex works before the first frame too
  * `ScrollToTop` and `ScrollToBottom` go to the first and last item of lists of any size
  * Lists with rows of different heights reach their last row, also when a row changes its size on screen, and a list pulled past its edge springs back
  * SkiaScroll with a Header or Footer: a tap always goes to the control you see at that place
  * SkiaEditor: drag the mouse to select text, and a click puts the caret at the nearest letter edge
  * Native text fields: on iOS a tap puts the caret under the finger; on Android the Enter key follows ReturnType and the field keeps the caret in view. The focused field moves above the phone keyboard
  * Screen readers read every text of a list row, walk whole lists, and read a text field with its name, text and hint
  * Keyboard: going back returns focus to the control that opened the page, and Enter or Space opens a SkiaPicker on its chosen item
  * SkiaButton in MAUI apps is blue until you set a color, same as on every other platform
  * SkiaCarousel follows slow drags, shows slides added while it is on screen, and turns with the arrow keys
  * SkiaWheelPicker rests on the chosen row at any height and shows your own ItemTemplate; pull-to-refresh started from code shows its indicator above the list
  * Easing shapes TranslateToAsync, ScaleToAsync, RotateToAsync, FadeToAsync and color animations
  * SkiaImage effects: Brightness 1 shows a picture as it is, Darken and Lighten take a share from 0 to 1, and InvertColors inverts the colors
  * Shader effects give GPU memory of their pictures back as soon as their control goes away
  * Path shapes fill their box with any SVG path data, and Bevel and Emboss follow path outline
  * Path shapes with a stroke fill their box exactly, with the stroke inside, as rectangles do
  * .NET 10 desktop, mobile and Blazor Server apps draw with SkiaSharp 4.159, same as on .NET 11
  * Web (Blazor and pure WebAssembly): touch input stays exact when iPhone Safari takes a finger for its own page swipe
  * Pure WebAssembly apps need only `DrawnUi.Web`: SkiaSharp for the browser comes with it
  * MAUI on Android with .NET 11: Release builds precompile DrawnUI and SkiaSharp for a quicker start; `DrawnUiPrecompile=false` turns it off
  * Windows: MAUI and WinUI 3 apps build and start with the .NET 10 SDK as well as with the .NET 11 SDK
  * Mac Catalyst: MAUI apps open centered, at the size you set with `DesktopWindow`, fixed size included
  * iPhone and Mac Catalyst: PNG files of your app go into .NET 11 Release builds unchanged, ready for SkiaSharp. Set `OptimizePNGs` in your project to choose yourself
  * Upgrading web apps: reference `Microsoft.AspNetCore.Components.WebAssembly` 11.0.1 (10.0.16 on .NET 10). If a pure WebAssembly project lists `SkiaSharp.NativeAssets.WebAssembly` and `HarfBuzzSharp.NativeAssets.WebAssembly` itself, remove both lines
  * Upgrading MAUI apps on .NET 10: use MAUI 10.0.110 or later
  * Upgrading code that draws its own meshes: SkiaSharp 4.159 has `SKMesh` types too, so name DrawnUI's with [aliases](https://drawnui.net/articles/maui/net11.html#skiasharps-own-mesh-types)
  * Upgrading stroked path icons: a `SkiaShape` with `Type="Path"` and a `StrokeWidth` now fills its box, so icons can look slightly larger or smaller. Adjust `WidthRequest` / `HeightRequest` where you tuned them by eye
  * Upgrading: SkiaCarousel.LinearSpeedMs is real time on every screen. If you tuned it by eye on a phone, divide your value by that phone's density to keep the same speed

### 1.11.0.14

  * SkiaPicker opens its list on WPF, OpenTK and pure WebAssembly
  * SkiaRadioButton: TextColor sets the caption color
  * SkiaWheelPicker follows VisibleItems and TextSelectedColor, SkiaSpinner shows its slices in both directions, SkiaTabsSelector selects its last tab for an index past the end
  * Scroll bar with AutoHide = false shows from the start and keeps the colors you give it
  * Long lists: keyboard focus stays with its item while you scroll, and Tab continues from rows on screen
  * Lists: a new ItemTemplate updates the rows of a list on screen
  * SkiaShell: tabs and toasts use your app's label font
  * SkiaShape with a path clips its children to the outline you see
  * Images: Source can change at any moment during a load, and pictures on screen stay there whatever the image cache limit
  * Images in fast scrolling lists: pictures already on the device or in memory keep loading, only downloads wait
  * Android: the image cache is sized to the phone's memory, `SkiaImageManager.CacheBudgetMb` sets your own limit
  * ImageComposite redraws changes in place after a scroll, and grids redraw only the cells that changed
  * Blazor: SkiaImage loads files your app saved (file:// sources)

### 1.11.0.13

  * Mac Catalyst: UseDrawnUi() works without startup settings
  * Content replaced on a still canvas shows at once
  * Range slider: a drag moves only the thumb under your finger
  * GPU caches keep drawing after the browser or the system resets graphics
  * MAUI on Windows: a canvas keeps drawing when it moves to another place in the page
  * Lists: ScrollToIndex reaches rows added at the top and the end in one go
  * Controls with their own Style show every later property change
  * WPF and OpenTK free memory of closed canvases and windows

### 1.11.0.12

  * Focused text field stays above keyboard when phone turns
  * Text inside outlined shapes gets its full height
  * SkiaMasonry sizes itself without a set width
  * Rows beside a changed row stay complete in cached lists
  * Browser: two fingers zoom maps, 3D viewers and zoomable content
  * Windows: Home and End move to start and end of line in text fields
  * MAUI apps on Windows free memory of closed canvases
  * OpenTK release builds write log messages

### 1.11.0.10

  * Taps react to the left mouse button, a finger and a pen; a right click opens the context menu without pressing buttons
  * Images that leave the screen with a failed load stop trying until they are shown again
  * A right-to-left single-line label wider than its box starts at the right edge
  * Blazor: a control clicked or tapped shows no focus ring; the keyboard still shows it

### 1.11.0.9

  * Shell: pages, popups and modals get OnAppearing, OnAppeared, OnDisappearing, OnDisappeared and OnRemoved; quick tab changes always end on the tab you picked. See [Page lifecycle](https://drawnui.net/articles/page-lifecycle.html)
  * Images: a failed load is tried again with RetryLoading (default 1; 0 turns it off; -1 keeps trying until the source changes), waiting 1 s, 4 s, then 15 s. Images showing the same address share one timer, and on MAUI apps, failed images load again when the network comes back. See [Image loading and retry](https://drawnui.net/articles/images-retry.html)
  * Maps: OpenStreetMap tiles in one line with CustomizeDownloadedTiles.CreateOpenStreetMapLayer("MyApp/1.2 (+https://myapp.com)"), with your app's User-Agent and tiles cached on disk. See [Maps](https://drawnui.net/articles/maps.html)
  * Browser: a long press on the canvas never selects page text or opens the browser callout, in every gesture mode
  * Windows: full-page accelerated canvases stay steady while you resize the window

### 1.11.0.8

  * Static search-engine pages for Blazor and WebAssembly apps: each screen gets its own page with its own title, description and share picture (ShellPrerender, PageMeta)
  * Clean addresses for every screen, like /pong-game/, that reload and share with that screen's card
  * Sites in a folder (example.org/app/) work as well as sites at the root
  * The browser tab shows the title of the screen on display (BrowserHost.FollowRoutes(shell, appTitle))
  * Android (Vulkan): up to 24% more frames per second on GPU-heavy screens
  * Shader effects on uncached controls draw over the control's own area, the same as on cached ones
  * ShaderDoubleTexturesEffect reads the image from PrimarySource on every frame
  * A cache too big for the phone's GPU is named in the log once, with the setting that keeps scrolling at full speed (UseCache = Operations for tall scroll content)
  * Blazor and WebAssembly starter projects (tpls/Blazor, tpls/Wasm in the repo): users get your new version without clearing the cache. The app reloads once after a deploy, or shows a "New version available" bar with Reload. Settings saved in the app survive reloads
  * WebAssembly app template: the page fits the phone screen, above the browser's bottom bar
  * Lists load the next page earlier during a fast scroll, so new items are ready when the scroll stops.
  * New LoadMoreLatencyMs: tell the list how long a page takes to arrive, and it asks for it in time. Without it, the list measures that time itself.
  * Faster drawing of see-through text, shapes and cached rows: more frames and smoother scrolling in lists with translucent content.
  * Fullscreen from the app: Super.SetFullscreen, IsFullscreen and FullscreenChanged on Windows, Mac and in the browser.
  * SkiaShell BackText and HomeText: the nav bar's Back and Home buttons in your app's language.
  * .NET 11 packages use MAUI 11.0.10.
  * Smoother recycled lists: drawing keeps full speed while rows are prepared ahead, also as the list grows (long list on a mid-range phone: 9% more frames drawn, slowest frame twice as fast)
  * Smoother scrolling of lists with rows of different heights: saved row images reuse GPU memory
  * Text labels drawn on different threads now work in parallel
  * Android: GPU cache sized to 12 screens by default, so more images stay on the GPU and image-heavy pages draw faster (Super.GpuResourceCacheBytes)
  * Shell: Back, Home and tabs show a tint under the mouse (SkiaShell.NavButtonHoverColor, TabHoverColor)
  * Shell: build your own nav bar and tab bar, or switch them off (NavBarTemplate, TabBarTemplate, ShowNavBar, ShowTabBar, TabSelected)
  * A new Background brush set while the app runs redraws the control at once
  * Pictures on screen load first: a visible image already being preloaded takes the next free network slot
  * DrawnUi.Maui works with .NET MAUI 11.0.0 and newer
  * Lists use same speed for fling
  * A fling keeps going when LoadMore adds rows during it
  * Long feeds keep the rows on screen in place while new pages load
  * Recycled cells show their own content as soon as they are reused
  * Downloaded images can be kept in a disk cache: SkiaImageManager.UseDiskCache, DiskCacheMaxBytes, DiskCacheFolder, ClearDiskCache(); on by default on Android, where web images now load through SkiaImageManager
  * Picture loading follows the scroll: an image nobody shows any more frees its slot at once, and fast flings, wheel and touchpad scrolls wait to start new loads until the list slows down
  * Idle windows use almost no CPU on Windows: WPF, MAUI Windows and minimized OpenTK windows
  * Smoother list scrolling on phones ([setup guide](https://drawnui.net/articles/controls/smooth-lists.html)):
    * Lists create fewer temporary objects while scrolling, so memory cleanup pauses come less often.
    * Recycled lists with GPU-cached rows prepare each row's drawing ahead, off the render thread.
    * Faster drawing of SkiaLabel, SkiaSvg and every control with the Operations cache: less GPU and CPU work per frame.
    * GPU caches do less work per frame: one flush less per cache, and their GPU context is read once.
    * A moving control with a plain rectangle clip uses a fast rectangle clip.
    * ImageComposite caches redraw their changed parts without copying the whole picture.
  * Faster shadows: SkiaShape with a solid fill draws its shadows many times faster, with the same look.
  * New `SkiaScroll.ScrollBy(dx, dy)`: scroll from code by a distance, with the same smooth path as a fling when called every frame.
  * Fixed a crash when a list's ItemsSource changes while the list loads more items or refreshes.
  * Android: a backgrounded app runs no frame loop and no orientation sensor; its CPU use matches plain SkiaSharp.
  * Fonts: a font added without a weight is its family's Regular face, so plain text and spans use Regular.
  * Popup menus: a click outside that closes a menu taps nothing under it, and the mouse wheel works right after.
  * Operations-cached controls draw content that reaches past their bounds, like uncached controls.
  * CustomizeLayerPaint applies once to a control's layer, whatever its cache type.
  * The placeholder an ImageDoubleBuffered control shows before its first image follows the control's Opacity, transforms and clip.
  * Blazor and Wasm:
    * Keys DrawnUI uses (menu arrows, Alt) stay with the app; the browser does not act on them too. Your own key handlers can claim a key with `KeyboardManager.MarkKeyHandled`.
    * Menu lines show the keyboard position with their highlight, without the browser's focus ring.
    * Apps on .NET 11 can be compiled ahead of time (`RunAOTCompilation`).
    * `AddEmojis()` covers common symbol emoji too.
  * Right-to-left text has its own section in the Text docs: https://drawnui.net/articles/controls/text.html
  * Mac: a two-finger trackpad swipe glides on with macOS's own momentum, as in every Mac app, and a tap or click on the trackpad stops it on the first try. That tap only stops the list, the next one taps a row (AppoMobi.Maui.Gestures 3.11.12).
  * .NET MAUI: after `SkiaShell.PopToRootAsync` the shell reports the root: `CurrentRouteAuto`, `RouteChanged` and `Navigated` name it, and the navigation stack holds no screens.
  * SkiaMasonry with `Split = 0` and `MinimumColumnWidth` lays out on Apple Silicon Macs and iPhones from the first measure, also before the window has a size.
  * .NET 11: DrawnUi.Maui and its add-ons target net11.0 for Android, iOS, Mac Catalyst and Windows, with no MAUI Compatibility package needed, and DrawnUi.Net, DrawnUi.OpenTk, DrawnUi.Wpf and their add-ons target net11.0 too. See [Moving to .NET 11](https://drawnui.net/articles/maui/net11.html).
  * The packages target .NET 10 and .NET 11, and the main branch is now this line. .NET 9 apps stay on the 1.10.9.x packages (.NET 9 and .NET 10); new features come in 1.11.
  * Icons showing the same SVG share one parsed picture, so pages with many icons open faster and scroll smoother.
  * SkiaMasonry with `Split = 0` fits as many columns as its `MinimumColumnWidth` allows and recomputes them on resize: one column on a phone, more on a desktop.
  * A menu line that puts the keyboard on another control leaves it there when the menu closes.
  * .NET MAUI: popups with an overlay blur the page behind them (`SkiaShell.PopupsBackgroundBlur`).
  * Changing `Split` lays out a layout with plain children again.
  * Split columns (Column, Wrap, Masonry) always fit inside their layout.
  * Lists answer like phone lists: a swipe never taps the row under it, and a press on a list that is still flinging no longer taps the row under it.
  * WPF and OpenTK: a click whose mouse moves a pixel or two stays a click.
  * Desktop: menus and tooltips close when the window is moved, resized or its title bar is pressed (WPF, OpenTK, MAUI Windows).
  * Menu lines show the keyboard position with their highlight, without a focus ring.
  * Faster recycled lists: rows with an Image cache are drawn ahead of time, so scrolling stays smooth on slow phones.
  * Endless feeds keep loading for as long as you scroll, also in very long lists.
  * Lower memory use while scrolling.
  * MAUI views inside SkiaMauiElement show on Android also when MAUI wraps them in a container (a WebView, a view with a shadow or clip).
  * MAUI views inside SkiaMauiElement are measured at the size they are given on Android, so their text wraps at words.
  * Keyboard size on Android is 0 when the keyboard is hidden, also with gesture navigation.
  * Fixed a crash on Android when a page with a CPU-rendered canvas closed right after a tap on it.
  * New: `native://` loads the images your app framework keeps for you. .NET MAUI: the app's `Resources/Images` on Android, iOS, Mac Catalyst and Windows, `Source="native://logo.png"` (or `native://logo.svg`), the same file MAUI's `Image` uses, in the version made for the screen. WPF: images with build action Resource, `native://Images/logo.png` (or `pack://application:,,,/Images/logo.png`). OpenTK, DrawnUi.Net and the web: the file a plain name loads, so code written with `native://` works on every head. See [Images](https://drawnui.net/articles/controls/images.html).
  * An image that cannot load raises `Error`, so a missing picture is reported instead of leaving an empty box.
  * `resource://` images set from C# code load on .NET MAUI.
  * Android: images from a full file path, such as the app's cache folder, load.
  * iOS and Mac: images from streams and embedded resources load.
  * Fixed a crash on iOS when a page with a list closes while the app is in the background.
  * Fixed a crash on Windows when a tap opens another page.
  * Pages opened quickly one after another lay out correctly every time.
  * Keyboard works in Blazor apps that mix Server and WebAssembly on one page (Auto render mode).
  * Apps that build DrawnUI from source can be packaged as MSIX: import `src/Maui/DrawnUi/DrawnUi.Maui.Source.targets`.
  * Timers, tooltips and double-click detection keep working after the computer wakes from sleep.
  * SkiaEditor on iOS: number, decimal and phone keyboards open without an extra toolbar.
  * Shader effects on images stay correct after the image changes size.
  * New SkiaImage Recolor effect: paints the picture's brightness in ColorTint, with Contrast.
  * SkiaImageTiles: tiles keep their thin lines when shrunk, and effects apply to the whole tiled result.
  * OpenTK: frames keep reaching the window after it is resized.
  * Windows: popup menus and tooltips no longer stay above dialogs and other apps, and a menu closes before a dialog opened from it shows.
  * New: the 3D add-on. Real 3D models (glTF), a product viewer that turns and zooms, 3D characters on a 2D field, shapes made in code, inside any DrawnUI screen: DrawnUi.Maui.Add3d, DrawnUi.Blazor.Add3d, DrawnUi.Web.Add3d, DrawnUi.Wpf.Add3d, DrawnUi.OpenTk.Add3d. See [3D](https://drawnui.net/articles/add3d.html).
  * Multiple crash and memory leaks fixes
  * Much lower memory for images: every image that shows the same file or URL now shares one decoded copy instead of holding its own. 69 images of one photo take about 7 MB instead of over 900 MB. Code that disposes or edits bitmaps it gets from SkiaImageManager sets `SkiaImageManager.ReuseBitmaps = false`.
  * Image memory stays within a budget: `SkiaImageManager.CacheBudgetMb` (128 MB by default) caps the decoded pictures the cache keeps; pictures on screen always stay.
  * `SkiaImageManager.CancelAll` also cancels waiting network loads on the Net and Blazor heads.
  * Forms follow the on-screen keyboard by themselves: set `AdaptToKeyboardAuto = true` on a SkiaScroll and the focused field rises above the keyboard on any page, with room for the last field; the page settles back when the keyboard closes (Android, iOS and the web).
  * `SkiaScroll.AdaptToKeyboardGap` sets the space between the focused field and the keyboard (8 by default).
  * Phones: tapping a text field focuses it, and a drag that starts on a field scrolls the page, as native fields do.
  * The mouse wheel keeps scrolling the page while a text field is focused.
  * A touchpad pinch over a zoomable control zooms it instead of scrolling the page.
  * Windows (MAUI): a drag that leaves a control keeps going until the button is released, as on the other platforms.
  * Tab and Shift+Tab reach every control of a scrolling page or list, also the ones out of view, and scroll each into view.
  * When the control with the keyboard focus disappears, the focus moves to the next control; choosing an item of a menu leaves the page where it is.
  * Screen readers hear a menu's items as soon as it opens.
  * Screen readers never hear what is typed in a password field: it is announced by its placeholder, and Windows reports it as a password field.
  * Screen readers hear a button's, radio's or tab's own text once.
  * A long press on a phone or tablet opens the app's context menu (`OnContextMenu`), on every platform, Android and iPhone apps included.
  * A long press comes after 0.75 s by default on every platform (was 1.5 s); set your own with `TouchEffect.LongPressTimeMsDefault`.
  * Web (DrawnUi.Web): long press works on the pure WebAssembly head too.
  * Blazor on phones: tapping a text field opens the phone's keyboard, and a long press shows the app's menu instead of the browser's selection.
  * Web on phones (Blazor, DrawnUi.Web): the keyboard's Done / Go / Search / Send key ends editing in a single-line field and closes the keyboard, as in the MAUI apps; a physical keyboard's Enter keeps the focus.
  * iPhone Safari: a double tap reaches drawn controls.
  * Blazor on desktop: drawn text fields take input from Chinese, Japanese, Korean and other input methods, with the candidate window next to the field.
  * Text selection with the mouse works like on a web page: start beside or above the text, and one drag selects across several labels; Ctrl+C copies them one per line.
  * Page text selection: a mouse drag keeps selecting past the canvas edge and the page scrolls with it; a drag on a scroll bar moves the bar.
  * A right click on selected text, in a label or a text field, keeps the selection, so its context menu sees it.
  * A long press on selected text keeps the selection for that menu.
  * WPF: GPU canvases draw at full frame rate on every device, including Windows on ARM.
  * Mac Catalyst: frames follow the screen's own refresh, with less CPU spent between frames; drawing keeps going while the window is resized.
  * Mac Catalyst: the MAUI template and samples run as Mac apps, drawn at full size (an iPad-style app is drawn at 77% on a Mac).
  * iPhone: the MAUI template and samples run at 120 Hz on ProMotion screens (`CADisableMinimumFrameDurationOnPhone` in Info.plist).
  * MAUI desktop: the window opens centered and never larger than the screen.
  * Web (DrawnUi.Web): a page at rest draws nothing, saving battery and CPU.
  * Pure WebAssembly template: scripts get fingerprinted names through the import map, so a new deploy never runs old scripts.
  * Recycled list cells never show the previous item's picture while their own is prepared.
  * Shader effects that paint only part of their control now sample the control where it really is, for example a transition clipped to its photo.

### Previously

  * **Tooltips and menus:** hover hints that stay by their control and wrap long text, icon buttons that show their accessibility name as a tooltip, right-click menus, dropdown lists and desktop menu bars, all usable from the keyboard; on Windows they can go past the app window's edge. On Mac, right click, two-finger click and Control-click open context menus, and two-finger trackpad scrolling glides on. A fresh default look with a blue accent and a slightly larger switch.
  * **Layout:** a `SkiaStack` without a set width (`HorizontalOptions` Center, Start or End) is as wide as its widest child, Fill children included, up to its `MaximumWidthRequest`, as in DrawnUI for React and Rust. Stacks of cards and labels lay out about twice as fast. `SkiaMasonry` (`LayoutType.Masonry`) lays items of different heights in columns without gaps, like a photo feed, with children or `ItemsSource`, recycled cells, `LoadMore`, `ScrollToIndex`, taps and keyboard arrows. See [Layouts](https://drawnui.net/articles/layouts.html). A control with a set width or height keeps exactly that size inside a row or a column, with its margins around it. Grids size auto rows at their real width, so text wraps on phones.
  * **Text:** Arabic, Hebrew and the other right-to-left scripts are shaped in every label, mixed directions read in the right order, a right-to-left paragraph starts at the right edge, and in `SkiaEditor` the caret, taps, selection and arrow keys follow the text on screen. Text is measured with exact widths, so a label wraps the same way on every platform and engine. The hook of a "j" and italic slants are drawn whole, emoji runs with `AutoFindFont` get their own room, and text after an italic span keeps normal spacing. Japanese and Chinese text wraps properly, symbols and emoji use `FontFamilyFallback`, people can select and copy a label's text (`AccessibilityTextSelectable`), and no text is cut at in-between screen scales. In `SkiaEditor`, the caret moves with each typed character in the same frame, an editor focused from code shows its caret at once, number keyboards type on Android, the iOS keyboard closes when you leave the page, and only one editor shows a caret when several are on screen. In a rich (markdown) label, a single character that only a fallback font has is drawn too. Text with an outline or a drop shadow keeps its letters together across styles and markdown runs. Double-click selects a word, and typing stays instant on Mac and iPhone while heavy 3D draws.
  * **Lists:** templated lists of any length scroll smoothly with the wheel and the touchpad, in columns, grids (`Split`) and `SkiaWrap` grids, and a cell that changes size moves the cells below it. Recycled lists create new cells in the background while they scroll. A templated `SkiaRow` reports the items on screen in `FirstVisibleIndex` / `LastVisibleIndex`, a templated `SkiaWrap` fires `LoadMore` and reaches `ScrollToIndex`, a `SkiaScroll` with a `Header` places its `Footer` right after the content, and images keep loading after a page closes mid-fling. `ItemsSourceChangesApplied` comes after every change, and drag to reorder keeps every row drawn. The mouse wheel scrolls a list inside a page first, then the page.
  * **Preview: DrawnUI Designer Agent.** Debug builds of your app carry the DrawnUI Designer agent: the Designer can attach to the running app, show its screens and controls, and edit them live. Apps can declare named states with `DesignerActions` (a level, a dialog) that the Designer jumps to, and the control tree updates as controls are added or removed (`Super.ChildrenChanged`). Debug builds of OpenTK apps carry it too, and `DrawnUiWindow.Current` and `DrawnUiWindow.Canvas` give tools the window and its canvas. Release builds do not reference it. Pages built in code (`BasePageReloadable`) redraw on every hot reload, also under `dotnet watch`.
  * **Android:** hardware-accelerated canvases draw with Vulkan where available (about 11% less CPU per frame than OpenGL on a Mali-G57 phone) and fall back to OpenGL by themselves; `UseVulkan = false` keeps OpenGL. A Vulkan canvas can draw Android hardware buffers straight, for libraries such as the camera. The screen-reader bridge works with every `Xamarin.AndroidX.Core` version, and `DrawnUi.Maui` no longer brings the `AppoMobi.Maui.Native.Android` package. SKMesh runs on Mali GPUs too.
  * **3D, glass and gradients:** `TranslationZ` moves a control toward you or away from you (closer is bigger), and with `RotationX` / `RotationY` it turns cards and panels in 3D with perspective. Cached content stays smooth under any rotated, scaled or skewed parent, and taps still reach the right control. A `SkiaBackdrop` in a transformed parent shows exactly what is behind it (set `UseCache = None` on a picture-cached `SkiaShape` around it for live glass). Gradient text and backgrounds show the same colors on every platform, and a round gradient fills the whole circle by default. An `ImageComposite` layer keeps drawing its content when a shader effect on it is removed.
  * **Platforms:** the game base (`DrawnGame`) also comes as `DrawnUi.Net.Game` for every .NET host, `Super.UseDrawnUi()` sets up fonts and styles the same way everywhere, and `OnToggled`, `WithLuminosity` and `WithPoints` work on every head, and OpenTK windows follow the window focus from the moment they open. On iOS and Mac Catalyst, pages and popups with a `Canvas` close cleanly ([#361](https://github.com/DrawnUi/DrawnUi.Net/issues/361)), a finger tap on iOS 26 is a plain tap, and native views inside a `SkiaMauiElement` complete their taps ([#374](https://github.com/DrawnUi/DrawnUi.Net/issues/374)). A `SkiaMauiElement` that starts hidden shows its native view when it becomes visible ([#372](https://github.com/DrawnUi/DrawnUi.Net/issues/372)). `canvas.SystemTheme` and `SystemThemeChanged` report the system light or dark appearance on every head, and `Super.OnFrame` ticks every frame on OpenTK too.
  * **Scrolls, drawers, modals and carousels:** looped carousels move exactly one slide for a drag past the middle, also from the last slide to the first, shader carousels stay smooth when swiped fast across that wrap, and shader effects follow the content of scrolled pages. A scroll that started panning keeps the finger until it lifts, also outside its bounds. A `SkiaCarousel` swipe lands on the next or the previous slide, and a moving `SkiaShaderCarousel` takes a second swipe. Drawers keep the gestures of scrolls inside them and finish their moves, `SnapVelocityThreshold` sets how fast a flick is, `PopModalAsync` closes any modal in the stack, and the `ModalRemoved` event comes when a modal is fully gone. `FadeToAsync`, `ScaleToAsync`, `TranslateToAsync` and `RotateToAsync` started again on a control that is still animating end the previous animation cleanly.
  * **Faster and lighter:** a canvas tells its host when it needs a frame, so an idle screen uses no CPU at all, handy for putting DrawnUI inside another UI framework, and screens you leave free their memory right away. Animated shader effects keep the cache of the control under them, `UseCache = GPU` uses the GPU on every head, WebAssembly and OpenTK included, and drawing a frame creates far fewer objects (69.6 KB down to 12.9 KB per frame while scrolling uncached cards). GIFs and Lotties keep their speed while a list flings, `ImageDoubleBuffered` caches render in the background, a control updating behind another screen leaves the canvas idle, a canvas hidden in the view tree starts drawing again by itself when it shows, and iOS frames show on the very next refresh. Resizing a window keeps memory steady, WPF keeps the content on screen while you resize, and `ImageDoubleBuffered` controls appear the moment they are ready. A canvas, a WPF `DrawnUiElement` or a `SkiaShell` you drop without calling `Dispose` is freed together with everything it shows. A page you leave is freed with everything on it, even when it is not disposed, and a control you take off the screen pauses its animations and stops listening to keys until you put it back. Drawing does fewer property lookups per frame on every platform, SKMesh is faster everywhere, and WPF holds a steady 60 FPS and sleeps while minimized.
  * **Accessibility, mouse and keys:** Tab, Enter, Space, the arrow keys and Escape work the same in menus, lists and popups on every platform, and one key press does one thing; your app still gets every key and knows which ones the screen already used. Arrow keys can go round a menu or list, your code can move the focus, and on WPF a drawn menu bar works with Alt and the arrows. Menus and dropdown lists tell screen readers whether they are open or closed, and on WPF and OpenTK a long press is just a long press, never also a tap. TalkBack (Android), VoiceOver (iOS, Mac Catalyst), Orca (Linux) and browser screen readers read drawn controls, next to Narrator and Blazor, and Tab, a focus ring, Enter / Space and the arrow keys work on every head. Touchpad scrolling follows your fingers on MAUI Windows, WPF and OpenTK, Mac Catalyst mouse clicks arrive as mouse clicks, a right click or the Menu key reaches `SkiaControl.ContextMenu`, and `ReceivesHover` / `.OnHovered(...)` let any control take mouse hover. A drawn dialog marked with `AccessibilityModal` (Shell popups and modals do it by themselves) keeps screen readers, Tab, Enter and the arrow keys inside it and is announced by its name, also in the browser; the focus follows what's on screen, and Windows screen readers read radio groups as groups. A live region's new text (`AccessibilityLive`) reaches screen readers on the next frame, in the browser too. The tap ripple plays for a finger, a pen or the left mouse button, and a right click opens its menu without it. The Menu key and Shift+F10 open the menu of the control in keyboard focus on WPF, OpenTK, WebAssembly and MAUI Windows. A focused `SkiaEditor` hides its caret while another app has the keyboard and shows it again when you come back. On Blazor and WebAssembly the canvas focus follows the browser focus, so keys go on to the app when a focused control leaves the screen. Guide: [Accessibility](https://drawnui.net/articles/advanced/accessibility.html). Dialogs return the keyboard to the control that opened them.
  * **Changed behavior:** a shader effect on a `SkiaShape` / `SkiaLabel` works on the control's own content (`UseCache = None` on the control for a see-through effect); `RespondsToGestures = false` switches input off on every interactive control (`SkiaButton.IsDisabled` is obsolete), and on .NET MAUI `IsEnabled = false` switches a drawn control and everything inside it off ([#368](https://github.com/DrawnUi/DrawnUi.Net/issues/368)); in a `SkiaWrap` a `Fill` child without `WidthRequest` takes a whole line; `SkiaStack` and `SkiaRow` honor `ZIndex`; `LockChildrenGestures` works on layouts; `TranslationZ` moves a control in depth (since 1.10.7.12; before, it only set the strength of the perspective); `SpeedRatio` means the real speed (0.5 is half); on Android with `UseDesktopKeyboard` text fields keep their keys; templated layouts default to `MeasureItemsStrategy="MeasureAll"` (set `MeasureFirst` for rows of one height).

---
MIT | Free to use and customize

---

DrawnUI is built and maintained by Nick Kovalsky, who is available for commercial work: full mobile and desktop app development, custom controls, performance and rendering work, Xamarin → MAUI migrations, and support contracts. Get in touch via [LinkedIn](https://www.linkedin.com/in/nick-kovalsky-92a770174/) or taublast(at)gmail.com.

