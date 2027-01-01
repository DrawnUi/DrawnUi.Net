---
description: "Common problems and fixes when using DrawnUI with OpenTK on Windows and Linux."
---

# OpenTK FAQ

Common problems and fixes when using DrawnUI with OpenTK.

---

## White flash appears before the first frame

The window briefly shows white before content appears.

**Cause:** Window becomes visible before the first GL frame is rendered.

**Fix for `DrawnUiWindow`:** Handled automatically — the base class sets `StartVisible = false` internally and sets `IsVisible = true` after the first `SwapBuffers()`.

**Fix for `CanvasHost` / custom `GameWindow`:** Pass `StartVisible = false` in `NativeWindowSettings`, track a `_firstFrameDone` bool, and reveal the window after the first `SwapBuffers()`:

```csharp
private bool _firstFrameDone;

// In NativeWindowSettings:
StartVisible = false,

// In OnRenderFrame, after SwapBuffers():
SwapBuffers();
if (!_firstFrameDone)
{
    _firstFrameDone = true;
    IsVisible = true;
}
```

---

## 3D scene is invisible — geometry doesn't render

Scene is black or geometry is missing despite correct draw calls.

**Cause:** Skia leaves GL state dirty after rendering. Without restoring it, 3D draw calls fail silently.

| State | What Skia does | Effect if not restored |
|---|---|---|
| `GL_VIEWPORT` | Sets its own viewport | Vertices map off-screen — invisible |
| `GL_STENCIL_TEST` | Enables with its own ref/func | All fragments fail stencil → nothing draws |
| `glDepthMask` | Sets to `false` | Depth clear has no effect; depth test corrupts |
| Color mask | May be partial | Some color channels don't write |

**Fix:** Restore all four states before every raw GL draw, and call `ResetGrContext()` before Skia renders:

```csharp
// Before your GL draw:
GL.Viewport(0, 0, ClientSize.X, ClientSize.Y);
GL.Disable(EnableCap.StencilTest);
GL.DepthMask(true);
GL.ColorMask(true, true, true, true);

// ... your scene ...
GL.Finish();

// Before DrawnUI renders:
_host.ResetGrContext();
_host.Render();
```

See [Window Patterns](window.md) for the full frame order.

---

## 3D scene disappears when the DrawnUI overlay renders

Background goes white or the GL scene is overwritten by Skia's clear.

**Cause:** `Canvas.RenderingMode` is not `AcceleratedRetained`, or `BackgroundColor` is opaque.

**Fix:**

```csharp
new Canvas
{
    BackgroundColor = Colors.Transparent,
    RenderingMode = RenderingModeType.AcceleratedRetained,
    ...
}
```

`AcceleratedRetained` skips Skia's internal `canvas.Clear()` so the GL framebuffer is preserved when the overlay composites on top. Your own `GL.Clear(...)` still runs every frame before your scene draw — that resets the buffer without involving Skia, so there is no alpha accumulation.

This mode is **required** for any overlay that uses `SkiaBackdrop` — without it, `SkiaBackdrop` has no framebuffer content to sample and appears blank.

---

## `SkiaEditor` loses focus on mouse release

Clicking inside `SkiaEditor` focuses it on mouse down, but focus is lost immediately when the mouse button is released.

**Cause:** `Canvas.ProcessNetGestures` runs two passes for the `Up` event. The editor correctly claims `Up` in the first pass (HadInput). In the second pass, the gesture walks the control tree; the editor returns `null` (already counted via `SignalInput` dedup) and the traversal falls through to the next sibling — typically `SkiaBackdrop`, which unconditionally returns `this` from `ProcessGestures`. The canvas sees `consumed (SkiaBackdrop) != FocusedChild (SkiaEditor)` and clears the editor's focus.

**Status:** Fixed in `Canvas.Gestures.Net.cs`, `Canvas.cs` (MAUI), and `Canvas.Gestures.Blazor.cs`. The `consumed != FocusedChild` focus-reassignment guard no longer fires on `Up` events — focus ownership is established on `Down` only.

**If you write a custom control** that sits behind an editor in z-order: do not return `this` unconditionally from `ProcessGestures`. Return `null` for `Up` when the control did not capture the gesture on `Down`.

---

## Mouse clicks or drags don't reach the DrawnUI overlay

Controls don't respond to mouse input.

**Cause:** Input events not forwarded to the canvas (`CanvasHost` only — `DrawnUiWindow` wires this automatically).

**Fix:** Forward the mouse events and text input in your `GameWindow` to the `CanvasHost` handlers:

```csharp
protected override void OnMouseDown(MouseButtonEventArgs e)
{
    base.OnMouseDown(e);
    _host?.Gestures.OnMouseDown(e, MousePosition, ClientSize, MouseState);
}

protected override void OnMouseMove(MouseMoveEventArgs e)
{
    base.OnMouseMove(e);
    _host?.Gestures.OnMouseMove(e, MousePosition, MouseState.IsAnyButtonDown, ClientSize, MouseState);
}

protected override void OnMouseUp(MouseButtonEventArgs e)
{
    base.OnMouseUp(e);
    _host?.Gestures.OnMouseUp(e, MousePosition, ClientSize, MouseState);
}

protected override void OnMouseWheel(MouseWheelEventArgs e)
{
    base.OnMouseWheel(e);
    _host?.Gestures.OnMouseWheel(e, MousePosition, ClientSize);
}

protected override void OnTextInput(TextInputEventArgs e)
{
    base.OnTextInput(e);
    _host?.Input.OnTextInput(e);
}
```

---

## `SkiaEditor` doesn't type — keyboard input is lost

Clicking the editor focuses it but keys produce no text and navigation keys don't work.

**Cause:** Editor-key events not forwarded (`CanvasHost` only — `DrawnUiWindow` handles this automatically).

**Fix:** Override `OnKeyDown` and forward it to `CanvasHost.Input`, which dispatches Backspace, Delete, Enter, the arrows, Home / End, Ctrl+A and Tab (four spaces) to the focused editor:

```csharp
protected override void OnKeyDown(KeyboardKeyEventArgs e)
{
    base.OnKeyDown(e);
    _host?.Input.OnKeyDown(e, KeyboardState);
}
```

`OnTextInput` must also be forwarded (see [Mouse clicks don't reach the overlay](#mouse-clicks-or-drags-dont-reach-the-drawnui-overlay) above).

---

## `SkiaBackdrop` / glass effect appears blank or white

`SkiaBackdrop` renders as a solid white or transparent rectangle instead of blurring the scene behind it.

**Cause:** `RenderingMode` is not `AcceleratedRetained`. Skia clears the canvas before drawing, so `SkiaBackdrop` has no framebuffer pixels to sample.

**Fix:** Set `RenderingMode = RenderingModeType.AcceleratedRetained` and `BackgroundColor = Colors.Transparent` on the `Canvas`. Both are required for backdrop effects in an overlay.

---

## Running on Linux / WSL2

### App crashes with `EGL: Failed to create context: Arguments are inconsistent`

**Cause:** GLFW's bundled `libglfw.so.3` uses EGL; Mesa D3D12 (WSLg) cannot create a desktop OpenGL Core context via EGL.

**Fix:** Replace the bundled GLFW with the system X11/GLX build:

```bash
sudo apt install libglfw3
cd /path/to/publish
mv libglfw.so.3 libglfw.so.3.bak
ln -s /usr/lib/x86_64-linux-gnu/libglfw.so.3 libglfw.so.3
```

---

### App crashes with `GLX: Failed to create context: GLXBadFBConfig`

**Cause:** Mesa D3D12 (WSLg) does not expose an OpenGL 4.6 framebuffer config via GLX. Requesting `APIVersion = new Version(4, 6)` fails.

**Fix:** Use OpenGL 3.3 on Linux — Mesa fully supports it:

```csharp
var nativeSettings = new NativeWindowSettings
{
    API = ContextAPI.OpenGL,
    APIVersion = OperatingSystem.IsLinux() ? new Version(3, 3) : new Version(4, 6),
    Profile = ContextProfile.Core,
    WindowState = WindowState.Normal,   // required on WSLg — see below
    ...
};
```

---

### App starts fullscreen on WSLg, then crashes with `D3D12: Removing Device`

**Cause:** WSLg presents large windows fullscreen by default. The fullscreen→windowed transition triggers a D3D12 device reset in Mesa, which causes a segfault.

**Fix:** Set `WindowState = WindowState.Normal` in `NativeWindowSettings`. This prevents the mode switch and keeps the D3D12 device stable.

---

### FPS is uncapped on Linux (400+ FPS in Constant mode)

**Cause:** Mesa/WSLg ignores the OpenGL swap interval — `VSync = VSyncMode.On` has no effect. `SwapBuffers()` returns immediately, so the render loop runs at CPU speed.

**Fix:** `DrawnUiWindow` spaces frames one monitor refresh apart by itself where the driver ignores vsync: a `Constant` window detects it in its first 60 frames, a `Dynamic` window always paces. No app-level change needed. This is handled inside the library.

If you use a custom `GameWindow` (not `DrawnUiWindow`), add this after `VSync = VSyncMode.On`:

```csharp
if (OperatingSystem.IsLinux())
    UpdateFrequency = targetFps; // e.g. 60
```

---

### WSL2 one-time setup for DrawnUI OpenTK apps

```bash
# Install required native libs
sudo apt install libglfw3 libopenal1 libgl1 libgles2-mesa unzip

# Verify GPU/GL works
glxinfo | grep "OpenGL renderer"

# Launch with X11 display
DISPLAY=:0 ./YourApp
```

WSLg is required (included in WSL 2.x). Audio works automatically via WSLg's built-in PulseAudio.

---

### Build on Windows, run the Linux version under WSL2

You do not need the .NET SDK inside WSL. Publish a self-contained Linux build on Windows and run it through WSLg; the Linux window opens on your Windows desktop.

1. Reference the Linux Skia natives in the app (harmless on Windows):

   ```xml
   <!-- on .NET 9 it is 4.148.0 -->
   <PackageReference Include="SkiaSharp.NativeAssets.Linux" Version="4.159.0" />
   ```

2. Publish from Windows:

   ```powershell
   dotnet publish -c Release -r linux-x64 --self-contained -o out\linux
   ```

3. Copy the output into the Linux file system and make it executable:

   ```powershell
   wsl -e bash -c "rm -rf ~/myapp && cp -r /mnt/c/path/to/out/linux ~/myapp && chmod +x ~/myapp/MyApp"
   ```

   The bundled GLFW (OpenTK 4.9, `opentk.redist.glfw` 3.4) ran fine under WSLg on Ubuntu 22.04 in September 2026, including a trimmed single-file build. Only if you hit the EGL error above, link the system GLFW next to the executable: `ln -sf /usr/lib/x86_64-linux-gnu/libglfw.so.3 ~/myapp/libglfw.so.3`.

4. Run it:

   ```powershell
   wsl -e bash -c "cd ~/myapp && DISPLAY=:0 ./MyApp"
   ```

Things to know:

- Keep the app in the foreground of that `wsl` command. `nohup ./MyApp &` inside `wsl -e bash -c` dies as soon as the command returns. To keep your terminal free, run the whole `wsl` command as a background job instead.
- The window shows up as a regular Windows window with the distro name in its title, e.g. `MyApp (Ubuntu-22.04)`. A `[WARN:COPY MODE]` prefix means WSLg is presenting through its copy path instead of shared GPU memory; the app still runs.
- Mouse, wheel and keyboard input reach the app, including input simulated from Windows (useful for automated checks).
- With WSL's default NAT networking, a service listening on `localhost` in Windows is not reachable as `localhost` from the Linux app.
- `Environment.SpecialFolder.LocalApplicationData` is `~/.local/share` on Linux, so data an app saved on Windows is not there; copy it over if the app needs it.

---

## Related

- [OpenTK Guide](index.md)
