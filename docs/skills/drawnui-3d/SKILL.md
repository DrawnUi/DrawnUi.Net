---
name: drawnui-3d
description: Real 3D inside a DrawnUI screen with the 3D add-on (Add3D) — SkiaModel3D (one glTF / GLB model with its animations, a model viewer that turns, zooms and resets), SkiaScene3D (many 3D objects on one field, for games and product scenes) and SkiaWorld3D / World3D (a full 3D world with its own camera, sun, shadows, fog, rain, reflections and particles), shapes made in code, lights, glass and clear coat, materials of your own in SkSL, the Lit / Toon / Flat looks with an outline, loading from the app or a URL, how a model behaves inside a scroll, shader warm-up, phone settings and performance, and what assets to use. Load before adding 3D, a model viewer, glTF / add3d models, 3D mobs or a 3D world to any DrawnUI app, and before changing Add3D rendering or platform support.
version: 1.1.0
tags: [drawnui, 3d, gltf, dotnet, react, rust]
---
<!-- Copy of skills/drawnui-3d in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI 3D

Works with: DrawnUI for .NET 1.11.0.16 (.NET 10 and 11) with Add3D 11.0.1 (`DrawnUi.*.Add3d`), DrawnUI for Rust 1.8.18 or newer with `drawnui-add3d` 1.1.1, DrawnUi.React 1.5.0 with `drawnui-react-add3d` 1.0.2. Alpha: ready to build with, names in the API can still change.

The 3D add-on draws real 3D (depth buffer, textures, light, skeletal animation) through the GPU
context Skia already uses, into a texture the control then shows like an image. Everything around it
(layout, caching of the cards around it, gestures, text, buttons) works as for any DrawnUI control.

Load `drawnui` for engine semantics and the skill of your engine (`drawnui-rust`, `drawnui-react`, ...) for its build.
Making a 3D game: load `drawnui-3d-game` too.

In this skill: install, the three controls, models and scenes, shaders on 3D surfaces, product shots, glTF files, worlds
(`SkiaWorld3D`), speed, API lists per engine, rules for work inside Add3D.

## Install

| Engine | Install | Import |
|---|---|---|
| DrawnUI for .NET | the NuGet package of your head, version 11.0.1 (table below) | `using DrawnUi.Add3d;` |
| DrawnUI for Rust | `drawnui-add3d = "1.1.1"` in `[dependencies]` | `use drawnui_add3d::prelude::*;` |
| DrawnUI for React | `npm i drawnui-react drawnui-react-add3d` | `import { SkiaModel3D } from "drawnui-react-add3d";` |

| .NET app | Package |
|---|---|
| .NET MAUI (Android, iOS, Mac Catalyst, Windows) | `DrawnUi.Maui.Add3d` |
| Android, iOS, Mac Catalyst, macOS without MAUI | `DrawnUi.Android.Add3d`, `DrawnUi.iOS.Add3d`, `DrawnUi.MacCatalyst.Add3d`, `DrawnUi.MacOS.Add3d` |
| WPF, WinUI 3 | `DrawnUi.Wpf.Add3d`, `DrawnUi.WinUI.Add3d` |
| OpenTK on Windows, Linux and macOS | `DrawnUi.OpenTk.Add3d` |
| Blazor WebAssembly, pure WebAssembly | `DrawnUi.Blazor.Add3d`, `DrawnUi.Web.Add3d` |
| KTX2 pictures, added to any of them | `DrawnUi.Add3d.Ktx2`, in the same version as Add3D |

- No startup registration: add the package, use the controls. The canvas draws with `RenderingMode = Accelerated`.
- Browser apps in .NET that use `SkiaWorld3D` set `<Add3DEnableWorld>true</Add3DEnableWorld>` in the project file and need
  the `wasm-tools` workload. Apps with models and scenes only leave it out and stay smaller.
- Without MAUI, put the canvas (`DrawnUiView`, on WinUI `DrawnUiElement`) beside native views. Controls and code are the same.

Live galleries: [.NET WebAssembly](https://add3dnet.drawnui.net), [Blazor](https://add3dblazor.drawnui.net),
[React](https://add3dreact.drawnui.net), [Rust](https://add3d.drawnui.net).

## Engines

| | DrawnUI for Rust | DrawnUI for .NET | DrawnUI for React |
|---|---|---|---|
| Controls | `SkiaModel3D`, `SkiaScene3D`, `SkiaWorld3D` | `SkiaModel3D`, `SkiaScene3D`, `SkiaWorld3D` | `SkiaModel3D`, `SkiaScene3D` |
| Browser | WebGL2 | WebGL2 | WebGL2, on CanvasKit's own context |
| Windows | OpenGL | OpenGL ES through ANGLE (MAUI, WPF, WinUI 3), desktop OpenGL 3.3+ (OpenTK) | - |
| Linux | OpenGL | OpenGL 3.3+ (OpenTK, worlds on x64) | - |
| macOS | Metal | Metal (MAUI, Mac Catalyst, AppKit), OpenGL 4.1 (OpenTK) | - |
| iOS | Metal | Metal | - |
| Android | Vulkan, or OpenGL ES | Vulkan, or OpenGL ES | - |

- Every effect in this skill draws on all of them. Nothing is switched off on phones by the library: your app decides per
  device what is on.
- Android takes OpenGL ES by itself where Vulkan does not work, also when it fails while the app runs.
- The API is the same in all engines; names follow each language (`play_once` / `PlayOnce`, `on_tapped_3d` / `Tapped3D`;
  React uses the .NET names as props). Where one example is shown it is Rust or C#, the other follows from the name.

## Where it fits

- Product viewers (furniture, shoes, gadgets), a model that answers a tap, an avatar, a reward chest,
  a globe with pins, a card that tilts toward the hand.
- Games: many animated characters on a 2D field, moved like sprites.
- Full 3D worlds with a free camera: driving, flying, walking through a building (`SkiaWorld3D`). Physics and game rules
  are your app's.
- Vector illustrations and designer animations stay Lottie / SVG: the Flat look is a style for 3D models, not a
  replacement for those.

## The three controls

- `SkiaModel3D`: one scene framed by its own camera. Drag to turn it.
- `SkiaScene3D`: one 3D layer over a 2D game field. Objects are placed in the layer's own points like
  sprites, each with its own animations. All of them are drawn in one pass, and each model is loaded
  once whatever the number of objects.
- `Model3D` / `Mesh3D`: shapes made in code: `sphere`, `cylinder`, `torus`, `cuboid`, `lathe` (a
  turned profile), `extrude` (any 2D path made 3D). Parts by name, placed with `at`, `turned`,
  `scaled`, `inside(parent)`. Shown with `SkiaModel3D::from_model(&model)` or
  `SkiaScene3D::model_from(name, &model)`. In .NET also `Mesh3D.RoundedCuboid(w, h, d, radius, atlas)`: a box with
  rounded edges and corners (a die, a phone, a soap bar); with `atlas: true` one image split 3 x 2 gives each face its
  own cell (top row +X, -X, +Y; bottom row -Y, +Z, -Z), e.g. a die's six faces. Production look: never a sharp cube
  where the real object is rounded.

```rust
use drawnui::prelude::*;
use drawnui_add3d::prelude::*;

SkiaModel3D::new(include_bytes!("assets/boss.glb"))
    .animation("Idle")
    .view_angles(25.0, 10.0)
    .on_tapped_3d(|me, _app: &mut App, _cx, hit| {
        me.play_once("Hit");
    })
```

## Loading

- glTF 2.0 binary (`.glb`). Embedded in the app: `SkiaModel3D::new(bytes)`. Controls showing the
  same bytes share one copy.
- From a URL: `SkiaModel3D::from_url(url)`, later `set_source(url)`. Nothing is drawn while it loads.
  `load_state()` / `on_load_state` say `Loading`, `Ready` or `Failed`; `error()` says why. Show your
  own message for `Failed` (a broken link, a file that is not a model): the control stays empty.
  Controls asking for the same url share one load and one copy (30 list rows of 6 pieces: 6 fetches).
  What you set before it arrives (`animation`, `playing(false)`, `speed`) holds once it is there.
  A `SkiaScene3D` takes a model from a url with `model_url(name, url)`; `add` returns false until it
  is loaded, so place objects again when it fails.
- Web apps that start fast: embed only what the first screen shows and load the rest from urls. The
  app's download shrinks by the models' size and the page shows sooner; models below the first
  screen arrive while the visitor looks at it.
- Warmed ahead automatically, no call to make: a model within one screen height above or below the
  visible area is rendered once off screen while the frame has time left, so it shows at once when it
  scrolls in, and the 3D program is compiled early, before the first model draws (games precompile
  shaders while loading for the same reason). Measured in DrawnUI for Rust: first render of a viewer
  26-48 ms instead of 184-300 ms.

## Animations, nodes, materials

- `animation(name)` plays in a loop from the start; `play`, `play_once` (plays, then returns to the
  loop), `hold` (plays and stays on its last frame), `play_layer` / `stop_layer` (on top of the loop),
  `crossfade_ms`, `speed`, `set_playing`. `on_animation_ended` runs after `play_once` / `hold`.
- Names come from the file: `animations()`, `node_names()`, `material_names()`. Look them up there,
  never guess them.
- Nodes by name: `set_node_visible`, `set_node_translation`, `set_node_rotation`, `set_node_scale`,
  `reset_node`.
- Materials by name: `set_material_color` (a swatch), `set_material_roughness` (glTF roughness:
  0 shiny, 1 matte; leather a little shiny, fabric matte; shows in the Lit look), `set_material_image` with a `Texture3D`
  (`Texture3D::decode(png_or_jpeg_bytes)`, or any Skia image: a photo, a pattern drawn in code),
  `set_material_visible`. `None` puts back what the file had.
- Taps: `on_tapped_3d` tells the node, the material and the 3D point hit; a tap on empty space around
  the model is not a 3D tap. `screen_position(point)` gives where a 3D point is on screen and whether
  the model hides it: anchor labels and pins there in `on_view_changed`.

### First view of a model

- A new object, material or shader is made ready beside the frames and appears a few frames later; scrolling and animation go
  on meanwhile. An object already on screen keeps its picture while its new look is built. Design the place it will
  take (a card color, a soft shadow), not a blocking loading screen.
- Everything in the first picture at once (a hero product, a screenshot test): prepare the programs while loading with
  `canvas.PrepareShaders(...)` / `prepare_shaders(...)`, below.
- .NET: load models on a pool thread (`Source`, or `Task.Run` around your own reading). Bounding boxes, outlines and
  pictures are then ready before the first frame needs them.
- Large models go to the GPU in portions of about 3 ms per frame, pictures first.
- Windows through ANGLE (MAUI, WPF, browsers): switch motion blur on while the scene loads, its first frame takes longer.

## Framing

A viewer fits its model by itself, like an image in fit mode, with a little air, and never cuts it:
- A view the user turns fits the model's real outline turned around the vertical (per height band, how far it
  reaches), at the current tilt: turning never cuts it, and a ball keeps its size at every tilt (turning a globe to a
  city never zooms it).
- A view nobody turns (orbit off, no tilt to pointer, no auto turn) fits its box exactly as seen.
- The fit covers the model at rest and through every animation of the file. When the file has big animations the app
  never plays (a jump, a fall), name the ones it plays: `FrameAnimations` (.NET) and the model shows larger.
- Parts the app moves itself past that (dice it tumbles, a node it turns) need room: `FrameMargin` (.NET, model units).
- `Zoom` above 1 sets a model back with more room around it (a globe in space); never set `Zoom` below 1 to make a
  model bigger: it cuts it in narrow views.

## Light and looks

A key light, a soft fill from the other side and the sky, set by the add-on. The look is chosen per
control:

| Look | What it gives |
|---|---|
| `Look::Lit` (default) | shaded by the light and the sky |
| `Look::Toon` | two tones, lit and shade, like a cartoon |
| `Look::Flat` | each color as it is, no shading: an illustration |

- `outline(width_pt, color)`: an ink line around every shape (0 = none). Toon or Flat plus an outline
  gives a drawn look.
- "Drawn" preset used in the gallery: `Look::Toon`, outline 2 pt, color #2B2540.
- Switch live with `set_look` / `set_outline` (both controls): models, places and animations stay.
- `antialias(true)` smooths edges (multisampling); it costs GPU time, so keep it for large viewers.

## SkSL shaders on 3D surfaces (slots)

**add3d shaders are written in SkSL and are cross-platform.** One SkSL text is a 3D shader for every platform and GPU
API: OpenGL (Windows, Linux, Android), WebGL2 (browsers), Vulkan (Android) and Metal (iOS, macOS). Write no GLSL, MSL
or SPIR-V. It is the same text a 2D `SkiaShaderEffect` takes (`half4 main(float2 fragCoord)`), so one shader can run
on a 2D control and a 3D surface.

How the translator picks it up: hand the text to a slot below (a property or builder call on SkiaModel3D /
SkiaScene3D, or per material). Nothing else is registered or compiled by the app. add3d inserts the slot into its own
3D program, then compiles it for the GPU the canvas runs on: as GLSL on OpenGL / WebGL2, translated to SPIR-V on
Vulkan and to MSL on Metal. For the translator to take it, the text must:

- be one complete SkSL effect: its `uniform` lines, helper functions, and `half4 main(float2 fragCoord)`;
- declare every input it reads as a `uniform` (`iTime`, `iResolution`, `iOffset`, `iPosition`, your own names...);
- read images only through `uniform shader name;` with `name.eval(point)`;
- follow the portable rules at the end of this section.

Draws the same on every engine and GPU API named above: `.glow_shader(..)` in Rust, `GlowShader` in .NET.

| Slot | What its result does | Rust (build / set) | .NET |
|---|---|---|---|
| glow | added on top, unlit (emissive) | `.glow_shader(sksl)` / `set_glow_shader(Some(..))` | `GlowShader` |
| color | replaces the material's color and texture, then lit | `.color_shader` / `set_color_shader` | `ColorShader` |
| normal | rgb = tangent-space normal map, green up | `.normal_shader` / `set_normal_shader` | `NormalShader` |
| movement | rgb added to the vertex position, in model units | `.movement_shader` / `set_movement_shader` | `MovementShader` |
| alpha | `.a` multiplies the surface's alpha | `.alpha_shader` / `set_alpha_shader` | `AlphaShader` |

- On SkiaModel3D and SkiaScene3D. `null` / `None` turns a slot off. A material can have its own:
  `set_material_glow_shader(material, ..)` (SkiaScene3D: `(object, material, ..)`), .NET `SetMaterialGlowShader`, the same for
  every slot; a material's slot wins over the control's.
- Inputs, as in 2D: `fragCoord` = the surface's uv times the shader size (y down), `iResolution` = that size (512 x 512;
  `.shader_size(w, h)`, .NET `ShaderWidth` / `ShaderHeight`), `iOffset` = 0, `iTime`, `iMouse` (a press or drag on the
  surface, in the same units; per object in a scene). Write `(fragCoord - iOffset) / iResolution` and the same text works
  in 2D and 3D.
- 3D-only inputs, declared like any uniform: `uniform float3 iPosition;` (the surface point, the model fitted to about
  -1..1, z up; in a movement slot the vertex in the model's own units, y up), `iNormal` (facing the
  viewer), `iViewDirection` (toward the viewer), `uniform int iMaterialIndex;` (-1 = none), and
  `uniform shader iMaterialImage;` + `iMaterialImageResolution` (the material's own texture, so a color slot can tint it
  instead of replacing it).
- Your own uniforms: `.shader_uniform(name, &[..])` / .NET `SetShaderUniform(name, ...)`; an image child
  (`uniform shader x;`): `.shader_image(name, texture)` / `SetShaderImage(name, texture)`.
- A slot that reads `iTime` redraws every frame while the control is on screen; one without it costs nothing per frame.
- Movement-slot surfaces are tapped where they are drawn (the hit test runs on the GPU).
- Colors: return premultiplied colors as in 2D; add3d linearizes them before lighting.
- Compile errors: the surface draws without the slot; the reason is in `error()` / `shader_error()` (Rust), `ShaderError`
  (.NET), one line per failing program, named by object and material.
- World3D: a shader the GPU refuses takes away only its own objects or its own effect, the rest of the world keeps drawing;
  the reason is in the log once.
- Build programs while loading, before the 3D shows: `prepare_shaders(cx, &[ShaderSet::new().glow(t).lit(true)])` (Rust),
  `canvas.PrepareShaders(...)` (.NET); else the first frame that draws a new slot text compiles it.
  Covers models without shadows and without a skeleton; with either of them the first frame still builds its programs.
- Lights: `LIGHTS_SKSL` (Rust) / `Lights.Sksl` (.NET), prepended to a slot or 2D effect, gives `lightSurface(...)`,
  `lightToon(...)`, `toLinear` / `fromLinear` and the app's lights (`.lights(..)` / `Lights`), so a 2D layer and a 3D model
  light the same way.

Portable SkSL (one text for every GPU): index uniform arrays only with a loop counter; no Skia-only helpers inside a
slot beyond `child.eval(p)`; keep names free of the prefixes `u_`, `v_`, `a_`, `o_`, `dui_` (add3d's own).

```csharp
model.GlowShader = """
    uniform float iTime;
    uniform float2 iResolution;
    uniform float2 iOffset;
    half4 main(float2 fragCoord) {
        float2 p = (fragCoord - iOffset) / iResolution - 0.5;
        float rings = pow(0.5 + 0.5 * sin(length(p) * 40.0 - iTime * 4.0), 8.0);
        half3 c = half3(0.1, 0.9, 1.0) * rings;
        return half4(c, max(max(c.r, c.g), c.b));
    }
    """;
```

## Interaction

A model viewer behaves the same everywhere:

- Inside a scroll, a drag decides its direction at the start: vertical scrolls the page, sideways
  turns the model (yaw, with tilt). Without a scroll around it the drag turns freely in every
  direction (full orbit).
- A plain mouse wheel scrolls the page. Ctrl / Cmd + wheel, or a touchpad / two-finger pinch, zooms
  (`pinch_zoom(true)`, `min_zoom`, `max_zoom`).
- Double tap resets the view (`reset_on_double_tap(true)`), with a short glide.
- `lock_pitch(true)` keeps the horizon level; `orbit(false)` turns dragging off (a model that only
  plays); `auto_rotate(degrees_per_second)` turns it slowly at rest.
- `tilt_to_pointer(degrees)`: a card that turns toward the mouse or finger, up to `degrees` at its
  edge, and glides back when the pointer leaves. Drags no longer turn it, so the scroll keeps them.
- Tell the user how to use it, under the viewer: "Drag to turn · pinch or Ctrl+scroll to zoom ·
  double-tap to reset".

## Many objects (games, mobs)

```rust
SkiaScene3D::new()
    .model("slime", include_bytes!("assets/slime.glb"))
    .tilt(30.0)            // how much of their tops the player sees
    .fill()
    .assign(&mut app.field)
    .on_tapped_3d(|me, _app: &mut App, _cx, hit| {
        me.play_once(&hit.object, "Hit");
    })

// later, from the game loop:
field.add("mob7", "slime", x, y, 48.0);      // name, model, place in points, height
field.set_position("mob7", x, y);
field.set_facing("mob7", 90.0);
field.play("mob7", "Walk");
```

- One layer, one pass, each model loaded once. Objects are moved by points, like sprites; the layer
  never re-measures for that.
- Measured, browser, 100 animated mobs over a parallax field: CPU frame median 3.0 ms, p99 5.6 ms
  (Lit) and 5.9 ms (Toon + outline).
- Off screen, a layer stops its animations and asks for no frames until a scroll brings it back.

## Physics-driven motion (dice, tossed objects)

Motion that must look physical comes from a small simulation, not from eased angles: easing each axis on its own
and adding a scripted hop reads as fake, because the spin never answers the bounces. Pattern (the gallery's dice):
rigid bodies with velocity and spin, contacts at the corners against the table (impulse with restitution, then
Coulomb friction), fixed physics steps advanced inside the animation callback by the real elapsed time, each body
written with `SetNodeTranslation` + the quaternion `SetNodeRotation`. Advance the simulation frame by frame instead
of computing the whole throw on the tap, so the page stays responsive (on the web a full throw up front costs about
half a second). Let the outcome be what the physics
lands on; a body propped on an edge gets a tiny nudge so it tips over as a real one would.

## iOS with .NET 11: math over many vertices

In loops over vertices, bones or particles, write point transforms, lerps and matrix products with plain `*` and `+`.
`Vector2/3/4.Transform`, `TransformNormal`, `Lerp` and the `*` of `Matrix4x4` and `Quaternion` call
`float.MultiplyAddEstimate`, which the iOS compiler of .NET 11.0.1 leaves to the interpreter ("requires runtime JIT"); the
same holds for `float.Lerp` and `MathF.ReciprocalEstimate`. A few calls per frame cost nothing you can see. Measured on an
iPhone: the first view of a skinned model went from 275 to 23 ms with the sums written out. Other platforms are as fast
either way.

```csharp
static Vector3 Transform(Vector3 p, in Matrix4x4 m) => new(
    p.X * m.M11 + p.Y * m.M21 + p.Z * m.M31 + m.M41,
    p.X * m.M12 + p.Y * m.M22 + p.Z * m.M32 + m.M42,
    p.X * m.M13 + p.Y * m.M23 + p.Z * m.M33 + m.M43);
```

## iOS Release: float structs as arguments

On arm64 Release builds (iOS AOT, Android LLVM) a method that takes more float-struct values by value than fit the 8
float argument registers (Vector2 = 2, Vector3 = 3, Quaternion / Vector4 = 4, float = 1, counted left to right) can
receive the later ones as garbage (dotnet/runtime#135197). Desktop and Debug builds are fine, so it shows only on the
phone: a mesh built from code shows broken triangles. Pass such parameters with `in`
(`void Quad(in Vector3 a, in Vector3 b, ...)`), in add-on code and in app code that builds meshes or poses.

## First frame and first interaction in 3D apps

For product configurators, model galleries, architectural walkthroughs and games, measure time to first useful frame and first interaction separately. For simple previews, compare lazy rendering with preparation before adding loading UI.

- Prepare visible content and likely next variants such as first paint finish change, instanced LOD or first shadowed view. Include enabled reflection and post passes. Uniform-only changes can reuse programs. Avoid compiling every possible combination.
- Match preparation to renderer. For World3D see "Preparing World3D shaders behind a splash screen" below. For C# model and scene slots use `canvas.PrepareShaders(...)` with matching `ShaderSet` flags where available. Check `IsDone` and `Errors` since `Built` includes failed attempts. Verify APIs against installed package.
- Keep target context alive and painting under overlay. Show "Compiling shaders…" with actual ready/total during linking. Time uploads, first draw and host composition separately. Reveal after first composed frame, then start playback, guided camera moves or countdowns. Repeat preparation after context replacement.
- Compare cold launch, reload and warm-up disabled at fixed resolution. On WebGL2 verify actual `COMPLETION_STATUS_KHR` polls and test fallback without extension. Trace links through first interaction. Count unique final vertex/fragment source pairs and check variant flags and bindings before diagnosing duplicates. Driver stalls can occur even with zero new links.

## Performance rules

- Phone defaults on Android: 3D is drawn at 0.8 of the control's pixels and scaled up smoothly,
  and shadow maps are read with 4 filtered taps, the settings mobile game engines use. A lit city
  scene runs up to 1.7x faster on a mid-range phone. iPhone, iPad and Mac (Metal) draw every pixel
  and read shadows with 4 taps too; Windows, Linux and the browser draw every pixel with 16 taps in
  models and scenes. Worlds use 4 taps everywhere. Set the share app-wide with `Add3dSettings.RenderScale` (.NET) or
  `drawnui_add3d::set_render_scale` (Rust; a control's own `pixel_ratio` takes priority), 0.25 to
  1; `RenderScale = 1` / `set_render_scale(1.0)` draws every pixel on Android too.

- .NET apps with many 3D objects on Android: compile every method ahead of time for Release,
  `<AndroidEnableProfiledAot>false</AndroidEnableProfiledAot>` and `<EnableLLVM>true</EnableLLVM>`
  in an Android Release PropertyGroup. The default compiles only startup code ahead and leaves
  the per-object 3D work to the JIT; full AOT runs it about 2.5x faster (2,000 barrels: 32 ms to
  12 ms of CPU per frame on a mid-range phone). The APK grows and the build takes longer.

- Models made of big meshes are drawn with simpler versions of themselves when small on screen
  (levels of detail, made in the background after the model loads, error under a pixel).

- Cache the cards around a resting model the usual way. Never cache a control that changes every
  frame (an animated model, a turning viewer): its cache would be rebuilt every frame for nothing.
- A model that is still (no animation, no drag, no auto-rotate) asks for no frames.
- Size the viewer to what the design needs: render cost grows with pixels (about 1 ms plus 1 ms per
  30 000 pixels for a first render).
- Layers behind a game field (parallax scenery): draw each as one continuous cached strip that slides,
  not two copies side by side, or a line shows where the copies meet.

## Assets

- Production-quality models only: realistic (Poly Haven class) or smooth, well-made stylized
  characters. Never blocky low-poly kits or placeholder art in a showcase.
- Check the license of every model and texture and keep a license file next to the assets.
- Keep files small: one `.glb` per model, textures at the size they show (1-2K), unused animations
  removed.

## Worked example: the 3D gallery

Every engine ships the same gallery: [Rust `examples/gallery3d`](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples/gallery3d),
[.NET `src/Shared/Samples/Add3dGallery.Shared`](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Shared/Samples/Add3dGallery.Shared)
(one shared page, run by the MAUI, WPF, OpenTK, Blazor and WebAssembly samples), [React `samples/add3d`](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/add3d): a single scrolling page with every pattern above, in this order:
- A globe with flashing city lights; tap one for its callout (city and country).
- A card that flips and tilts toward the hand, both faces drawn in code.
- A product viewer: a sofa with fabric swatches (image and roughness), hotspots, a price, a model
  loaded from a URL with its loading and failed states.
- A furniture shop list with a live 3D thumbnail per row.
- Small 3D touches: confetti falling, a product box wearing a label drawn in code, a reward chest.
- A sign-up form with a 3D mascot that watches what you type.
- Games: a field of 10 / 40 / 100 mobs over parallax scenery, with a "3D | Drawn" switch (a segmented
  control) that flips every mob between `Look::Lit` and the Drawn preset in place. A Boss fight tab.

### Lights on a 3D surface (the globe's flashing cities)

A spot of light is a 2D flare drawn at the point's screen position (`screen_position`, hidden when
the model covers it), not a 3D object: a small lit sphere reads as a ball, never as light. The flare
is a white core, a tight warm radial bloom (gone by 30% of its radius) and four thin rays fading at
their ends, every part drawn in the SCREEN blend mode so it only brightens what is under it. A normal
blend mixes the gold into a dark blue ocean and draws a grey smudge around the light. Animate the
flash with scale and rotation, never with opacity: an opacity layer draws the flare offscreen first,
where the screen blend has nothing under it.

The 3D gallery shows its FPS label in every build, Release included, bottom right: it is a performance
showcase, so the number stays visible.

## Lights, finishes and effects on models and scenes

Properties of `SkiaModel3D` and `SkiaScene3D`. .NET names; Rust has builder calls and setters of the same names
(`.lights(..)` / `set_lights`, `.depth_of_field(..)` / `set_depth_of_field`).

| Want | .NET |
|---|---|
| Lamps | `Lights` (`Light.Directional`, `Point`, `Spot`, `Sky`) |
| Surroundings in metal and glass | `Environment = new Environment3D(EnvironmentImage.FromHdr(bytes))`, a Radiance `.hdr` panorama; turn it with `Rotation` |
| Shadows | `Shadows = true`, `GroundShadow`, `ShadowSoftness`, `ShadowReach`, `ShadowSamples` (1, 4, 9 or 16) |
| Soft shade in corners | `AmbientOcclusion` |
| Glow of bright parts | `Bloom` |
| Lens blur | `DepthOfField = new DepthOfField(focusDistance)` |
| Blur of movement, light shafts, fog, mirror floor | `MotionBlur`, `LightShafts`, `Fog`, `MirrorFloor` |
| Snow, rain, confetti, fire, smoke | `Particles` (`Particles3D.Snow(300)`...) |

Each one is off until you set it and costs nothing then. On phones add one at a time and measure.

### Clear coat, brushed metal, glass

- From the glTF file by themselves: `KHR_materials_clearcoat`, `KHR_materials_anisotropy`, `KHR_materials_transmission`,
  `KHR_materials_ior`, `KHR_materials_volume`. Single numbers per material; pictures that vary them over the surface are not read.
- From code, by material name (`SkiaScene3D` takes the object name first). `null` / `None` gives the file's values back.

```csharp
viewer.SetMaterialClearcoat("dial", (1f, .12f));             // strength, roughness
viewer.SetMaterialAnisotropy("bezel", (.8f, 0f));            // strength, direction in radians
viewer.SetMaterialTransmission("crystal", (1f, 1.77f, .04f)); // amount, index of refraction, thickness in world units
scene.SetMaterialClearcoat("watch", "dial", (1f, .12f));
```

```rust
viewer.set_material_clearcoat("dial", Some((1.0, 0.12)));
viewer.set_material_anisotropy("bezel", Some((0.8, 0.0)));
viewer.set_material_transmission("crystal", Some((1.0, 1.77, 0.04)));
```

- Judge them under an HDR `Environment`: a coat shows as reflections at flat angles.
- Glass bends what is behind it in the picture. It shows no other glass behind it and nothing outside the picture. It costs one
  copy of the picture, only in frames with glass in view.
- `Mesh3D.LatheSmooth` / `lathe_smooth` for curved domes, `Lathe` for crisp turned edges. Both carry the directions brushed
  metal needs.

### Lens blur

`DepthOfField(FocusDistance, FocusRange = .36, Aperture = .087, MaxBlur = .035)`. Distance and range in world units; aperture and
blur in parts of the control's height. Ease the distance each frame for a focus pull, `null` turns it off.

### Post passes of your own

Up to 16 SkSL passes over the finished 3D picture, before bloom and tone mapping:

```csharp
scene.PostChain = new PostChain3D(
    new PostPass3D("mask", maskSksl, 2),                 // half size
    new PostPass3D("finish", finishSksl, Input: "mask"));
scene.SetShaderUniform("amount", .6f);
```

- Rust: `PostChain3D::new` of `PostPass3D` entries with `.divisor(2)` and `.input("mask")`, set with `.post_chain(chain)` /
  `set_post_chain(Some(chain))`. One pass only: `.post_shader(sksl)`. Both replace each other.
- Entry point of every pass: `half4 post(float2 uv, half4 color)`. `uv` starts at the bottom left; `color` is premultiplied
  linear light, above 1 where the scene is bright.
- Read with `dui_previous(uv)` (the pass before), `dui_scene(uv)` (the 3D picture), `dui_input(uv)` (the pass named in
  `Input`), `dui_depth(uv)` (distance, 1e30 for the background) and `dui_world(uv)` (the surface point; check the depth first).
- Uniforms: `uniform float2 iResolution;` (size of this pass), `uniform float iTime;`, your own by name.
- Divisors 1, 2 and 4; the last pass runs at full size. Build the chain once and change uniforms, not the text.
- A text that does not compile is logged and the chain is left out.

## Objects in full 3D (product scenes, configurators)

`SkiaScene3D` places objects on a 2D field by default. With a camera it becomes a small 3D stage, Y up:

- Rust `SkiaScene3D::new().camera(camera)`, C# `scene.Camera = ...`. Register parts with `model` / `Model`.
- `add_xyz(name, model, [x, y, z])` and `set_transform(name, position, degrees, scale)`, C# `SetTransform`.
- `attach("strap", "watch", Some("lug"))` / `Attach`: the strap follows the watch's node `lug`, also while it is animated, and
  hides with it. Detaching keeps it where it is.
- `set_node_pose(object, node, position, degrees)` overrides the animation of one node, `None` gives it back.
- Selected part: `set_selection_outline(Some(("watch", Some("crown"))), width, color)` / `SetSelectionOutline`; `None` for the node
  selects the whole object. Take the names from the tap's hit.
- Many copies of one rigid mesh in C#: `scene.AddInstances(name, model, [MeshInstance3D.World(matrix), ...])`, then
  `batch.SetTransforms(matrices)`. Copies have no selection of their own.
- Scrub an animation (a slider over an exploded view): `pose_at(object, clip, seconds)` / `PoseAt`. `Play` or `Hold` goes on.
- Many small still parts made in code: Rust `Model3D::batch_static(|name| name.starts_with("seam"))` joins them into one draw.
  Keep parts you move, tap or recolor out of it.

## Product shots: metal, dials, jewelry (Rust and .NET, same settings)

- Environment plus at least one light: with an environment and no `Lights` nothing casts a shadow, whatever `Shadows` says. Add one lamp.
- Small parts need a narrow lamp: use a spot whose cone just covers the product. A directional light spreads its shadow map over every visible object, and thin parts lose their shadow.
- Studio light strips (`StudioPanel`) give polished edges their long highlights. Free while drawing. They are painted into
  the surroundings while the picture is read. Center and size in degrees, longitude 0 on +X and 90 on +Z:

```csharp
EnvironmentImage.FromHdr(bytes, 1024,
[
    new StudioPanel(Longitude: 139, Elevation: -17, Width: 3.5f, Height: 43, Radiance: new(2.4f, 2.7f, 3.1f), Roll: 24, Feather: 1.7f),
])
```

```rust
let bytes = include_bytes!("studio.hdr").to_vec();
EnvironmentImage::from_hdr_with_panels(bytes, 1024, &[
    StudioPanel { center: [139., -17.], size: [3.5, 43.], roll: 24., feather: 1.7, radiance: [2.4, 2.7, 3.1] },
])
```

- Mix finishes: brushed next to polished. Brushed = anisotropy plus a normal shader with fine scratches (Atelier `brushed.sksl`); keep the slope small (about 0.05) or metal starts to look like wood.
- Sunburst or radial brushing: a lathe disc (its tangents run in rings) with anisotropy rotation of 90 degrees. Circular brushing: rotation 0. A flat extruded disc has one direction only.
- Give small bars facets with flat normals (`Mesh3D.FromIndexed` / `Mesh3D::from_indexed`), not plain boxes: each side catches light on its own.
- Print as thin extruded text paths stays sharp in close-ups.
- Neighbouring lathe parts that share an edge need the same segment count, or bright dots show through the seam.
- Clear crystal over a dial: give the glass parts a nearly transparent base color (alpha about 7 to 22 of 255) besides transmission. An opaque white one mirrors the studio at full strength and greys what is behind it.
- `AmbientOcclusion` radius counts in parts of the scene layer's diagonal on screen: for a wanted size in points divide by the diagonal.

## glTF files

- **Files with pictures or buffers beside them**: C# `SkiaModel3D.FromGltf(bytes, resolve, variant)` and
  `SkiaScene3D.ModelFromGltf(name, bytes, resolve, variant)`, Rust `GltfAsset3D::resolve(bytes, |uri| ...)` with
  `SkiaModel3D::from_asset(&asset)` / `.model_asset(name, &asset)`. Your function returns the bytes for an exact address, from a list
  you know: the library opens no file and no address by itself. Have the bytes loaded before.
- **Product variants** (`KHR_materials_variants`): names with `SkiaModel3D.VariantNames(bytes)` / `GltfAsset3D::variant_names`, then
  `new SkiaModel3D(bytes, "Cobalt")` / `GltfAsset3D::resolve_variant`. An unknown name is an error.
- **Animation**: steps, straight lines and cubic curves for movement, turning, size and shape keys (up to 8 per mesh part).
- **Vertex colors, a second set of texture coordinates, moved or turned pictures** (`KHR_texture_transform`) are read.
- **Compressed meshes**: `EXT_meshopt_compression` and `KHR_meshopt_compression`, nothing to add. Draco is not read: convert with
  `gltf-transform` or `gltfpack`.
- **Pictures**: PNG and JPEG everywhere, WebP in .NET, KTX2 as below. Transparent PNG pictures keep the file's colors under their
  transparent pixels: save them with the shape's color there, not black or white, and edges stay clean.

### KTX2 pictures (optional)

- Turn it on only when the app opens KTX2: Rust `drawnui-add3d = { version = "1.1.1", features = ["ktx2"] }`, .NET package
  `DrawnUi.Add3d.Ktx2` in the same version as Add3D (browser and iPhone builds check it). No code to write. It adds about half a
  megabyte to the download.
- Without it a file that also carries JPEG or PNG uses those; a file with KTX2 only reports what to add.
- Models and scenes unpack KTX2 to plain pixels. Worlds keep them compressed on the GPU, see "KTX2 maps" below.
- Read: 2D, ETC1S and UASTC, sides that are multiples of 4, up to 8192.

## Worlds: SkiaWorld3D

A full 3D world in one control: your camera, a sun with shadows, and everything below. Right-handed, Y up.

```csharp
int car = 0;
var view = new SkiaWorld3D
{
    Camera = new Camera3D(new(4, 2, 6), Vector3.Zero, 50, .1f, 300),   // position, look at, angle, near, far
    Build = w =>                                                       // runs again for every new GPU context
    {
        w.SetLighting(sun: new(-.5f, 1, .6f), radiance: new(1.1f), sky: new(.12f), ground: new(.06f),
            clear: new(.1f, .17f, .26f), shadowSize: 1024, span: 30);
        w.Add(Mesh3D.Cuboid(20, .1f, 20), new(.35f, .37f, .4f), roughness: .6f);
        car = w.Add(Mesh3D.RoundedCuboid(2, 1, 1, .1f), new(.6f, .05f, .05f), metallic: .4f, coat: .9f);
    },
    Frame = (v, t) => v.Transforms[car] = Matrix4x4.CreateRotationY(t),
}
.Fill()
.UpdateNonStop();                                                      // a world that moves all the time
```

```rust
use drawnui::{Build, prelude::*};
use drawnui_add3d::{Mesh3D, world::*};

fn viewport() -> Build<SkiaWorld3D> {
    let mut camera = Camera3D::perspective(50., 0.1, 300.);
    camera.eye = Vec3::new(4., 2., 6.);
    let mut world = World3D::new(camera);
    let mesh = world.mesh(Mesh3D::cuboid(2., 1., 1.));
    let paint = world.material(Material3D {
        shading: Shading::MetallicRoughness,
        color: Vec4::new(0.6, 0.05, 0.05, 1.),
        ..Default::default()
    });
    let car = world.add(None, mesh, paint, Mat4::IDENTITY);
    SkiaWorld3D::animated(world, move |w, _dt| {
        w.node(car).local = Mat4::from_rotation_y(w.time);
    }).fill()
}
```

- C#: `Add` returns the index you use everywhere: `Transforms[index]`, `SetVisible`, `SetTint`, `SetMap`. `copies: 12` takes 12 places in
  `Transforms`, drawn together. Add meshes once in `Build`, move them in `Frame`. Colors are linear RGB.
- Rust: `SkiaWorld3D::fixed(world)` for a still scene. Nodes that share mesh and material are drawn together by themselves.
- Parts that move together: `world.SetParent(wheel, car)` / `world.set_parent(wheel, Some(car))`, the parent added first; empty
  parents with `AddGroup()` / `group`. A child keeps its own matrix, hiding the parent hides it.
- No perspective (maps, editors): `view.OrthoHeight = 12` / `camera.ortho_height = Some(12.)`, world units over the picture's height.
- Distance to draw to: `view.VisibilityDistance = 300` / `world.visibility_distance = Some(300.)`. Shadows and probes keep their own.
  Hide the edge with fog.
- On MAUI Windows `Frame` is the world's callback and hides `VisualElement.Frame`.

**Errors.** Mistakes in your code throw and say what is wrong: an empty scene, a camera that looks straight up or down, a matrix that is
not a number. When the device cannot draw the scene, one line goes to the log, the 3D area stays empty and `World` is null, the rest
of the canvas goes on. Put a 2D picture under the control if the page needs one there. A material the GPU refuses takes only its own
objects away.

**A new GPU context is a new world**: `Build` runs again, so keep game state outside of it.

### Materials in SkSL

- A material's own look is one SkSL text for OpenGL, WebGL2, Vulkan and Metal. Write only what is different: light, shadows, fog, reflections, depth and the app's settings stay the library's work.
- Rust `material.shader = Some(MaterialShader3D::new([TEXT]))`, C# `world.SetMaterialShader(index, new MaterialShader3D(text))`.

```glsl
// Snow settles on whatever faces up.
uniform float cover;
void surface(inout Surface3D s) {
    float settled = smoothstep(.55, .8, s.normal.y) * cover;
    s.color = mix(s.color, float3(.85, .9, 1.), settled);
    s.roughness = mix(s.roughness, .7, settled);
}
```

- Where a look belongs: paint, dirt, snow, decals in `surface` (before light); a lamp's own light in `light` or `added`; what a mirror shows in `mirror`; a last tone in `finish`; flags, grass and waves in `vertex`, the shadow moves with them (and is drawn every frame, so keep `vertex` to what really moves); a change of the place on screen in `place`. Functions you leave out cost nothing.
- Values: one material `uniforms` / `SetUniform`, every material that declares it `scene_uniforms` / `SetSceneUniform`. Use the scene form for wetness, wind and lamps, so one call per frame serves the whole world. Arrays: `uniform float4 lamps[16];`, index them with a loop counter that has a constant end.
- Pictures: `uniform shader moss;` reads the texture of that name (`textures`, `SetMap(index, "moss", texture)`), coordinates 0 to 1. Six per material, built-in maps included. Put code that needs a picture into `.when("moss", TEXT)` / `.When("moss", text)`: without the picture nothing of it is in the program.
- One text for a near and a far version: `const bool FAR = false;` in the text and `.fixed("FAR", true)` / `.Fixed("FAR", true)`. What it turns off is not compiled.
- Glow and sparks that must come out exactly as written: an unlit material with `.raw()` / `.Raw()`.
- Check texts while you build the app, not on the user's phone: `check()` / `Check()` names text and line. Write `2.` where a float is meant. `s.cut = true` drops a pixel and slows phones down: only where something is really cut out.
- To change a look while the world is drawn, prepare it first (`prepare_state` / `PrepareState`), then no frame waits for the new program.
- C#: the table of functions and inputs is the Rust guide's section
  [Materials in SkSL](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/drawnui-add3d/WORLD3D.md#materials-in-sksl); the SkSL text is the
  same in both.

| Function | Runs |
|---|---|
| `void surface(inout Surface3D s)` | after pictures and decal, before light |
| `void light(inout Surface3D s, inout Light3D l)` | sun and fill are known, not used yet |
| `void mirror(inout Surface3D s, inout Light3D l, inout Mirror3D m)` | each look into the surroundings |
| `void added(inout Surface3D s, inout Light3D l, inout float3 rgb)` | all light is in, before exposure |
| `void finish(inout Surface3D s, inout Light3D l, inout float3 rgb)` | after haze, before display encoding |
| `void vertex(inout Vertex3D v)` | moves points of the mesh, the shadow moves with them |
| `void place(float3 position, inout float4 clip)` | changes where a point lands on screen |

- Inputs, declared as uniforms: `float3 iPosition`, `float3 iNormal`, `float3 iViewDirection`, `float2 iUV`, `float4 iColor`,
  `float3 iEye`, `float3 iSun`, `float3 iSunColor`, `float3 iSkyLight`, `float iTime`.

### GLB files and taps in a world

C#, a model in the world and a tap that selects a part:

```csharp
ImportedModel3D model = null!;
(float X, float Y, float Aspect)? tap = null; // set by the pointer handler, then update the canvas
int selected = -1;

view.Build = w => { model = w.ImportGlb(bytes); selected = -1; }; // runs again for every new GPU context
view.Frame = (v, t) =>
{
    v.Transforms[model.Root] = Matrix4x4.CreateRotationY(angle); // moves the whole model
    if (tap is { } p)
    {
        tap = null;
        var hit = v.World!.Pick(p.X, p.Y, p.Aspect);
        if (selected >= 0) v.World.SetTint(selected, Vector4.One);
        selected = hit?.Index ?? -1;
        if (selected >= 0) v.World.SetTint(selected, new Vector4(1.8f, 1.4f, .6f, 1));
    }
};
```

- `ImportGlb` belongs in `Build`. `model.Parts` holds `Index`, `Name`, `Material` (null for a transform group) and `Local`; `model.Warnings` lists what was left out or simplified. Bytes that cannot be imported throw `InvalidDataException` with the reason.
- A model that can be wrong (user files): let the exception out of `Build`, or catch it and add fallback geometry before returning. An uncaught `InvalidDataException`, or a `Build` that adds no objects (`ArgumentException`), is thrown once per GPU context and the area stays empty without another try on every frame. Try again with other bytes: assign `Build` again (the same callback is enough) and request a redraw. A new GPU context tries again by itself. `WarmUpAsync` reports the same exception. Other exceptions from `Build` still come on every frame.
- Same model several times: `ImportGlbCopies(bytes, 2)` returns one `ImportedModel3D` per copy. The copies share geometry, textures and materials; each has its own `Root`, part indices, transforms and tints, and can be hidden on its own. A material change shows on every copy, the tint is per copy. Copies start at the same place: move the roots apart. Two separate `ImportGlb` calls load the file twice.
- `Index` is the slot in `Transforms`, and the one `SetTint` and `SetVisible` take. A mesh with several materials gives one part per material, all with the name of their node: tell parts apart by `Index`, show `Material` to the user.
- SkiaWorld3D fills the start pose by itself. With World3DGl directly, call `InitializeTransforms(pose)` once after everything is added. Move an imported part from its `Local`, not from identity.
- `Pick(x, y, aspect)`: x and y from 0 to 1 from the top left corner of the 3D area, aspect = its width / height. Call it in `Frame`, on the render thread, never in the tap handler. Read `World.Stats` in `Frame` too: it needs the canvas' GPU context to be current, and it holds the numbers of the frame drawn before (0 in the first one). A still scene may draw only one frame: ask for one more with `Update()` when you need its numbers. It tests the pose of the last drawn frame, so call it after the first one.
- `WorldHit3D`: `Index`, `Triangle`, `Point` (world), `UV` (top left origin), `Distance` from the near plane. Null = nothing hit. UI changes from `Frame` go to the UI thread.
- Picking works on exact triangles on the CPU, on demand, without reading the GPU back. It respects visibility, view distance and distant LODs. It skips blended, cutout and billboard materials and custom vertex shaders. Do not call it every frame for hover on heavy models without measuring.
- World3D has no outline call for the selected part: use `SetTint`, restore with `Vector4.One`. Keep a list beside the 3D view so selection also works from the keyboard and a screen reader.
- Import takes a self-contained GLB: solid, cut-out and see-through materials, transmission as thin glass, a second set of coordinates for
  baked shade, skins of up to 341 joints, and clips. A mesh without normals gets flat faces and a warning. Pictures: PNG and JPEG, WebP in .NET,
  KTX2 with the `ktx2` feature or `DrawnUi.Add3d.Ktx2`. Shape keys (morphs) are refused with a message: show such a model with SkiaModel3D
  or SkiaScene3D. Imported data lives as long as the world: hide a model with `SetVisible(model.Root, false)`.

Rust: `let model = world.import_glb(&bytes)?;` gives `root`, `parts` (`node`, `name`, `material`, `local`) and `warnings`; the start pose is already set on the nodes. `world.import_glb_copies(&bytes, 2)?` returns a `Vec` with one model per copy. `world.pick(x, y, aspect)` returns `Option<WorldHit3D>` with `node`, `triangle`, `point`, `uv`, `distance`.

Animated models, every copy with its own pose and time:

```rust
let models = world.import_glb_copies(&bytes, 12)?;      // shared geometry, own pose and time
for (i, m) in models.iter().enumerate() {
    let player = world.animator(m.animator.unwrap());
    let walk = player.clip("walk").unwrap();
    player.play(walk);
    player.set_time(i as f32 * 0.2);
}
world.advance_animations(delta_seconds);                // once per frame, for every model
```

```csharp
var mobs = world.ImportGlbCopies(bytes, 12);               // in Build
var player = mobs[0].Animator!;
player.Play(player.Clip("walk") ?? 0);
world.AdvanceAnimations(seconds);                          // in Frame, once
```

- `blend(clip, weight)` mixes a second loop over the playing one (walk and run by speed); `play_once` goes back to the loop, `hold` stays on the last frame, `stop` returns to the file's pose, `take_ended()` tells which clip ended.
- A clip writes the nodes it moves on every advance. Put an app's own turn (a wheel, a head) on a node no clip moves, or on a parent.
- C#: `model.Bounds`, `model.Clips`, `model.Animator` (`Animator3D`: `Clip(name)`, `Play`, `PlayOnce`, `Hold`, `Stop`, `Blend`, `Speed`, `IsPlaying`, `SetTime`, `SetCrossfade`, `Playing`, `TakeEnded`), `ImportedPart3D.MaterialId`. Call `world.AdvanceAnimations(seconds)` in `Frame`. While a clip plays or is held it places its nodes, `Transforms` place all others and take over again after `Stop`. `world.SetMaterial(index, color, metallic, roughness)` changes the paint of every slot that shares the material, `SetTint` one copy; `Transforms[i] = world.Detach(i)` takes a part off where it is.
- Keep one rig per crowd small: copies of a part share a draw call while their joints fit 1,024 rows (3 per joint: 11 copies of 30 joints).

### Sky, sun, shadows, lamps

- Daylight and reflections of a world from one HDR sky picture, with smooth change of weather or time of day: Rust `world.set_sky(Some(Sky3D::new(EnvironmentImage::from_hdr(bytes, 1024))), fade_seconds)`; C# `int dusk = world.AddSky(hdrBytes); world.SetSky(dusk, fadeSeconds: 8)`. Load every sky of a level while it loads, set the first one before shader warm-up, and fade sun direction and color along with the picture. A new sky set during a fade goes on from the light of that moment: give all panoramas of a level the same size. It lights and reflects, it is not drawn as a background.
- Clean walls under a flat sun: in Rust set `ShadowMap3D::normal_bias` to about 3 texels of the map, `3. * span / resolution`; it is in world units. In C#, `World3DGl` derives it from span and size.
- Shadow samples: `view.ShadowSamples` / `world.shadow_samples`, 1, 4, 9 or 16; 4 when you set nothing.
- Lamps: `SetPointLights([new PointLight3D(position, color, intensity, radius)])` and `SetSpotLights`, Rust `set_point_lights`,
  `set_spot_lights`. 12 in total, spot lights first, then point lights in the order given. Sort them by what matters to the viewer.
  They light standard materials and cast no shadow; the sun does.
- The halo you see around a lamp: `AddGlow(position, new Glow3D(color))` / `add_glow`, dimmed with `SetGlowTints`. Put it just outside the lamp.
- Glowing surfaces: `SetEmissive(index, color, strength)` with an optional `Map.Emissive` picture, Rust
  `material_mut(id).set_emissive(color, strength)?`. It lights nothing around it; bloom makes it shine.
- Baked light: a shadow picture with its own coordinates, `SetOcclusionUv(index, uv)` + `SetMap(index, Map.AmbientOcclusion, texture)`, Rust
  `aoMap` + `occlusion_uv2: true`; from a GLB by itself. It dims fill light only, never the sun.
- Color pictures on materials made by hand are read as written; files with sRGB colors need `SetSrgbMaps(index)` / `srgb_maps: true`.

Sharp shadows near the camera:

- Rust `world.near_shadows = [13., 50.]`, C# `world.SetNearShadows(13, 50)`, on top of the shadow map the world has (`shadow`, `SetLighting`), which stays the far one. The numbers are widths in world units; each about four times the one before, the nearest as wide as what stands in front of the camera.
- They follow the camera by themselves and do not crawl. Keep placing the far map ahead of the car as before, with the camera inside it.
- One extra map is often enough: `[20., 0.]` in a far map of 80. Use two when the far map is 150 wide or more.
- Draws the same on OpenGL, WebGL2, Vulkan and Metal, phones included. Off by default: your app decides where it is on. Set it before warm-up; switch with `NEAR_SHADOWS` / `NearShadows`.

Soft shade in corners and under objects:

- Rust `world.ambient_occlusion = Some(AmbientOcclusion3D { radius: 0.6, intensity: 1. })`, C# `world.SetAmbientOcclusion(new AmbientOcclusion3D(.6f, 1))`. Radius in world units: about the size of the gap to shade (under a car 0.6 to 0.8).
- It dims sky and ground light only, never sun, lamps or reflections. In full sun it shows little; in shadow, tunnels and at night under a sky picture it shows most. Judge it there.
- Draws the same on OpenGL, WebGL2, Vulkan and Metal, phones included. Off by default: your app decides where it is on, so measure it on a phone first. It costs one more half-size draw of the opaque scene. Set it before warm-up; switch with `AMBIENT_OCCLUSION` / `AmbientOcclusion`.

### Paint, glass, wet ground

- Lacquer: `coat` and `coatRoughness` of `Add`, Rust `world.material_mut(paint).set_clearcoat(Some((0.85, 0.12)))`.
- Car and shop windows in a world: thin glass. Rust `thin_glass: true` with `Shading::MetallicRoughness`, `Blend::Alpha`, `depth_write: false` and `reflectivity: 1.`; C# `world.SetSurface(index, reflection: 1, alphaBlend: true)` then `world.SetGlass(index)`. Alpha dims the tint and what is seen through, highlights and sky reflection stay at full strength. Files with `KHR_materials_transmission` get it by themselves. Model each pane as its own mesh so they sort by distance.
- Wet ground: a picture in `Map.Wear` whose alpha says where it is wet, then `SetWetness(index, strength, roughness, darkening, flatten)`,
  Rust `wearMap` and `set_wetness(Some((1.0, 0.12, 0.32, 0.85)))`. Wet parts mirror, dry parts stay dry. Add screen reflections or a
  mirror plane for what stands on it.

### Reflections

From cheapest to richest. Combine them: each fills what the other cannot see.

- **Sky picture**: `reflection: 1` on a surface, with `SetSky` or `SetEnvironmentHdr`.
- **A lit room or tunnel around the object**: `SetLocalEnvironment(new LocalEnvironment3D(...))` with up to two light strips, Rust
  `set_local_environment`. Calculated, no extra drawing.
- **Water or a mirror floor over the whole scene**: `view.MirrorY` with `SetReflected(index)` on what shows in it, Rust `mirror_y`,
  `material.reflected`. `MirrorDivisor` 1 is sharpest, 3 the default, 10 a soft blur for choppy water and cheaper.
- **Chosen objects on a flat road**: `SetPlane([car, lamp], y: 0, divisor: 2)` and `SetReceiver(road, planar: true)` with
  `view.ScreenReflections = true`. Rust `PlanarReflection::new(0., 2)`, `include(root)`, `planar_receiver = true`.
- **What is on screen**: `view.ScreenReflections = true` and a surface's `reflection`, tuned by
  `ScreenReflectionSettings = new ScreenReflections3D(Steps: 24, Distance: 25, Thickness: .35f)`. Things outside the picture do not show.
- **Moving objects around a shiny one**: a small cube picture taken from one point, `SetProbe([other cars], center, radius, size: 64,
  facesPerFrame: 2)` and `SetReceiver(car, false, probe: .85f)`, Rust `ReflectionProbe`. Leave the shiny object out of the list and move the
  center with it. Two faces a frame make a full round in three frames.

A lighter mesh in mirrors:

- A mirror floor or calm water shows a smaller, blurred picture, so a detailed object can show a simpler mesh there. Rust `world.node(car).set_planar_mesh(Some((light_mesh, paint)))`; C# `world.SetPlanarMesh(car, template)`, where `template` is another object with the simpler mesh and its material, hidden with `SetVisible`.
- Both meshes need the same local origin. `None` / `null` shows what the camera sees. Skinned objects keep their own mesh.
- Make the far distance a quality setting: `node.set_distant_range(far * 0.95, far)` for each node, C# `SetDistantRange(index, far * .95f, far)`. Infinity keeps everything full. It moves `set_distant_lod` / `SetDistantLod` distances too.

### Air and weather

- Haze that lies low and sun shafts, in the same draw: `density`, `falloff`, `shaftStrength`, `shaftSamples` of `SetLighting`, colors with
  `SetEnvironmentLight`; Rust `world.atmosphere = Some(Atmosphere { density: 0.002, height_falloff: 0.018, ..Default::default() })`.
- Thick fog with depth that drifts: `SetVolumetricFog(new VolumetricFog3D(Density: .036f, Distance: 135))`, Rust
  `world.volumetric_fog`. Lamps shine in it. `Steps` 4 to 32, `Divisor` 1 to 4. It is a pass of its own, so lower the haze with it, and on phones
  raise the haze instead. Fade `Strength` to 0 in a tunnel.
- Rain: `AddRain(center, new Rain3D())`, each frame `SetRainState(rain, center, seconds, intensity, scroll, speed)`, Rust `add_rain`,
  `set_rain_state`. `RippleRadius = 0` leaves out rings on the ground.
- Hot air over a fire or an exhaust (Rust): `world.heat_haze[0] = Some(HeatHaze { start, end, radius, strength, flow_speed })`, two sources at most.

### Particles

- `AddParticles(origin, new ParticleSystem3D(...))`, then `SetParticleState(index, origin, seconds, opacity)`, Rust `add_particles`,
  `set_particle_state`. Up to 16,384 each, one draw per emitter, moved on the GPU. Use the simulation's time so a pause holds them.
- Smoke, flames, dust, debris: Rust `ParticleSystem3D { sheet: Some(ParticleSheet3D { rotation: PI, spin: 0.7, fade: [0.05, 0.6], ..ParticleSheet3D::new(image, 4, 4) }), .. }`, C# `Sheet = new ParticleSheet3D(world.AddPicture(png), 4, 4) { Rotation = 180, Spin = 40, FadeOut = .6f }`.
- One white or gray sheet with straight alpha serves many effects: the emitter's color tints it, `additive` turns it into fire. Share one image between emitters.
- Cost follows covered pixels, not particle count: small sizes near the camera, low alpha instead of more particles.
- `depth_fade` / `DepthFade` softens the cut at the ground; it is close to free when screen reflections or object motion blur run, else it adds a depth copy of the whole picture. Keep it 0 on phones.
- Smoke, dust and exhaust of something that moves: `world_space: true` / `WorldSpace = true`. Particles stay where they were born, spread evenly along the way at any speed. Attach the emitter to the car (parent) and drive it with the state opacity: at 0 nothing new is born and what is in the air lives on.
- Set the emitter's state every frame, also at opacity 0: it learns the speed from it, so a respawn leaves no line of smoke.
- Smoke, steam and dust take the light of the scene with `lit: 1.` / `Lit = 1` (sky, sun, point and spot lights in reach) and `exposure` equal to the ground's. Flames and sparks keep 0. Particles do not read shadows: lower `lit` in a tunnel.

### Picture finish: HDR, bloom, lens blur, grading

- `SetPostProcessing(new PostProcessing3D(Bloom: .23f, Saturation: 1.1f))`, Rust
  `world.post_processing = Some(PostProcessing3D { bloom: 0.23, ..Default::default() })`. Also `Exposure`, `Contrast`, `Balance`, and lens blur with
  `FocusDistance`, `FocusRange`, `BlurPixels`. `null` leaves the pass out.
- Blur of movement: `SetShutter(1f / 60)` for the camera, `SetObjectMotion(index)` for objects that move by themselves. Call
  `ResetMotionHistory()` on a camera cut or a jump.
- A world drawn below the screen's resolution: `view.Sharpen = .5f` / `world.sharpen = 0.5`, 0 to 1, off by default. Use it with SMAA or MSAA on.

HDR light:

- Rust `world.hdr = true`, C# `world.SetHdr(true)`, together with bloom, lens blur or exposure. Lamps then glow in their own color while a sunlit white wall stays a wall, and a darker exposure leaves the lamps shining. Screen reflections of lamps keep their color.
- The brightness of a lamp is its `emissive` color (Rust) or the strength of `SetEmissive` (C#): 10 to 30 for lamps and headlights, 1 to 2 for a lit sign.
- Tune exposure, balance and bloom with HDR on: they work on light there. A scene without any effect looks the same with and without it.
- Draws the same on OpenGL, WebGL2, Vulkan and Metal, phones included. Off by default: your app decides where it is on, so measure it on a phone first. Set it before warm-up; switch with `HDR` / `Hdr`.

A look without a pass of its own, for phones:

- Rust `world.set_color_look(Some(ColorLook3D { exposure: 0.35, contrast: 1.15, saturation: 1.2, ..Default::default() }))?`, C# `world.SetColorLook(new ColorLook3D(.35f, 1.15f, 1.2f))`. Grades while materials draw, no pass over the picture.
- Same numbers and same look as `PostProcessing3D`, so one set of values serves phone and desktop. It replaces the grading there and is never applied twice.
- Set the default look before warm-up when the real one comes later (time of day, a menu): numbers then change without new shaders.
- Color table: a 256 x 16 PNG strip, red across a tile, green down, blue from tile to tile. 1024 x 32 costs more to read.
- C#: mirror-like surfaces take the sky through `SetSurface(index, reflection: 1)`; `reflection` of `Add` is for screen reflections only.

### Big ground, far objects, scattered things

- Add big still surfaces with `add_stretches` / `AddStretches` instead of one mesh: only the stretches in view are drawn, and far ones as a simple version that meets the full ones without a gap. Rust `world.add_stretches(None, terrain, grass, Mat4::IDENTITY, Stretches3D { size: 128., far: 180., error: 1.1, far_material: Some(plain) })` returns one node per stretch; C# `world.AddStretches(terrain, color, new Stretches3D(Size: 128, Far: 180, Error: 1.1f, FarMaterial: plain))` returns one index for all of it.
- `far` counts to the nearest point of a stretch. Take `error` near one pixel at `far`: `far * 2 * tan(field_of_view / 2) / picture_height`; more for rough rock, less for straight edges beside the road.
- `far_material` is one that reads fewer pictures (no normal map, no detail layer). In C# it is the material of another object, hidden with `SetVisible`.
- Call it while loading: the simple versions are made in the call. The surface must not bend later.
- Far objects: `SetDistantLod(index, template, near, far)`, where `template` is another object with the lighter mesh, hidden with
  `SetVisible(template, false)`; Rust `world.node(tree).set_distant_lod(35., 45., card_mesh, leaves)`. From 45 units on it shows the lighter one, below 35 the
  full one again. Both meshes need the same origin. Trees become two crossed pictures far away.
- Scatter trees and stones at load: `new Scatter2D(seed, min, max, spacing)` gives the same points for the same seed in both engines:

```rust
let field = Scatter2D::new(42, [-100., -50.], [100., 50.], 2.5)?;
for p in field.generate(2000, |p| p.x.abs() > 6.) {        // keeps a road free
    let yaw = p.random(0) * std::f32::consts::TAU;
    let scale = 0.85 + 0.3 * p.random(1);
}
```

- Leaves and fences: `Texture3D.DecodeWithAlpha(color, mask)` with `SetSurface(index, alphaCutoff: .4f)`, Rust
  `Texture::decode_with_alpha(..).with_alpha_coverage(0.4)`: crowns stay as dense far away as near.
- Many small see-through things: give each such material its own `order` (Rust: ripples on the ground -2, drops 1, streaks 2), so each group is one draw.

### Trails, tire tracks, stamps

- Trails: `AddRibbon(64, color)`, each frame `UpdateRibbon(index, points, normal, tailWidth, headWidth)` with points from tail to head, Rust
  `world.ribbon(64)` and `strip.update(..)`. Two-sided material for sharp turns back.
- Dirt, cracks, road paint, oil, grime on walls: Rust `let mut marks = world.marks(None, material, 4000)`, then `marks.place(&mut world, &Mark3D { position, direction, up, size, depth, cell, ..Default::default() }, &[road])?`; C# `int marks = world.AddMarks(4000)`, then `world.PlaceMark(marks, new Mark3D(position, direction, up, width, height) { Cell = ... }, road)`.
- Name the receivers: a mark lies only on them and what is under them. Cars on the road stay clean. Dirt on a car is its own group with the body as parent and receiver; it travels with the car.
- One group is one draw. Put all kinds of marks on one picture and pick them with `cell`, each with a transparent edge.
- Make the group with the scene (its shaders then warm up with the rest) and place, fade and remove marks at any time. No depth is read, so marks suit phones too.
- Size the room to the marks you want to see: a mark takes about as many triangles as the surface has under it, plus those cut at its edges. When full, the oldest eighth goes.
- Rain on the road: change the marks with it. Rust `world.material_mut(marks.material()).set_wetness(..)`, C# `SetWetness(marks, ...)` with a `Map.Wear` picture on them.
- For moving trails such as tire tracks keep `ribbon` / `AddRibbon`; marks are for single stamps.

### KTX2 maps and reading files ahead

- With Cargo feature `ktx2` (Rust) or the package `DrawnUi.Add3d.Ktx2` (.NET), World3D keeps KTX2 / Basis pictures compressed on the GPU (ASTC, BC7, BC1 / BC3, ETC2: what the device reads) with the mipmaps of the file: a quarter to an eighth of the memory of RGBA. Works for every map, normal maps included, from a GLB (`KHR_texture_basisu`) or one by one: Rust `Texture::decode(&file, repeat)`, C# `world.SetMapFile(index, World3DGl.Map.Normal, bytes)`.
- Make files with ALL mipmaps and sides that are multiples of 4. UASTC for normal maps and close surfaces, ETC1S for color where download size matters: `toktx --t2 --encode uastc --uastc_quality 2 --uastc_rdo_l 1 --zcmp 18 --genmipmap --assign_oetf linear n.ktx2 n.png`, `toktx --t2 --encode etc1s --clevel 4 --qlevel 192 --genmipmap --assign_oetf srgb c.ktx2 c.png`.
- UASTC files are larger to download than JPG (1024 px asphalt: 1.1 to 1.3 MB against 0.35 to 0.56 MB), ETC1S smaller (0.2 MB). Choose per map: the gain is GPU memory.
- Files without mipmaps, alpha-mask materials and textures changed at run time are unpacked to RGBA.
- Read big models off the render thread: Rust `GlbFile3D::read(bytes)` on any thread, then `world.import_file(file, copies)`; C# `await GlbFile3D.ReadAsync(bytes)`, then `world.ImportGlb(file)` on the render thread. Browsers have no threads: there C# `ReadAsync` reads a picture at a time between frames, and in Rust call `GlbFile3D::open(bytes)?`, then `step(4.)?` every frame until it gives the file. Do it behind the loading screen: a 1K KTX2 picture takes 20 to 70 ms.

### Shaders ready before the scene shows

Build the scene, its lights and effects first, then prepare. Keep the control on the page and drawing under your splash screen.

- C#: `var result = await view.WarmUpAsync(progress, token);` on the UI thread before the first picture. `Ready` and `Total` feed a progress bar.
- Rust: `world.warm_up_shaders()` before the control is mounted, then `world.shader_warmup()` for ready, total and complete, or an error.
  `world.warming_shaders()` says it still runs; `sky_busy()` covers only the sky picture.
- Without it the first picture waits until its shaders are built: about a second for a few materials on a PC the first time, a few hundredths
  once the driver has them on disk.
- Hide the splash after the first real picture, not when the count is complete: pictures and meshes go to the GPU in that frame.
- Models and scenes have their own call, `canvas.PrepareShaders(...)` / `prepare_shaders(...)`.

C# recipe for a scene with pictures, the page stays responsive the whole time: decode pictures on a background thread, then set `Build` and await `WarmUpAsync` on the UI thread. The control draws nothing until the shaders are ready, so show a placeholder over it and hide it after the await. Decoding needs no GPU. Setting `Build` first matters: preparation starts once the scene exists.

```csharp
async void ShowStreet(SkiaWorld3D view, SkiaControl placeholder) // called on the UI thread
{
    try
    {
        var pictures = await Task.Run(DecodePictures);
        view.Build = world => BuildStreet(world, pictures);
        await view.WarmUpAsync();
    }
    catch (Exception e)
    {
        Super.Log(e); // after a failed preparation the scene still draws and builds each shader when needed
    }

    placeholder.IsVisible = false;
}
```

Measured on a Mali-G57 phone (Vulkan), a night street with 3 starts each: the first frame of the scene took 65-81 ms with this recipe and 454-1193 ms without it; the scene showed up to about half a second later.

### Changing weather, time of day or quality during play

A new look of a running World3D scene (rain, night, another quality level) needs programs the scene has not drawn with yet. Prepare it first, then switch:

- .NET: `var state = view.PrepareState(world => ApplyRain(world));` on the drawing thread, for example in the `Frame` callback. The change runs on a copy, the picture on screen stays. In later frames, when `view.IsStateReady(state)` is true, call `ApplyRain(view.World!)` and `state.Dispose()`. `World3DGl` has the same two methods. Before the world exists `PrepareState` returns null and `IsStateReady(null)` is true.
- Rust: `let state = world.prepare_state(apply_rain);`, then `world.is_state_ready(&state)`, apply the same change, drop the state.
- Keep the change in one method and use it for both calls, so the prepared look and the real one match.
- The change may set visibility, lights, fog, effects, material values and uniforms, SMAA, MSAA. Add objects, maps and particles before the call: in .NET they throw inside it.
- Settings of the `SkiaWorld3D` control (`DisabledFeatures`, `Smaa` and others): set them on `world` inside the change, and on the control when the state is ready.
- For a fade prepare its middle and its end, one state per frame.
- Vulkan, Metal, and OpenGL / WebGL2 with parallel shader compile (most drivers and browsers) prepare in the background. OpenGL without it makes one program per frame on the render thread, and a large one can hold a frame: prepare known looks behind a loading screen. Same code on every platform.

`SpecializedShaders` (.NET, `SkiaWorld3D` and `World3DGl`) / `specialized_shaders` (Rust), off by default: World3D makes a smaller shader per material during play, in the background on the same platforms as above; same picture, a little less GPU time per frame. OpenGL without parallel shader compile, such as some phone browsers, makes them in the warm-up instead and never while drawing: turn it on before the warm-up, warm up the states the game will show, and expect longer loading there.

### Steady speed: resolution that adapts

- C# `view.AdaptiveResolution = true` with `MinimumScale` and `MaximumScale`, Rust `world.set_quality(Quality3D::default())`. Only the 3D
  picture changes size, text and buttons stay sharp. `view.CurrentScale` tells where it is.
- Goal: `view.TargetFps = 60`, Rust `resolution.auto_target_fps`; without one, half of the display's rate. It stops lowering once the goal is met and
  never caps the frame rate.
- Same sharpness on every screen: `view.Density = new Density3D(1.65f, 1_300_000)` (pixels per point, most pixels), Rust
  `r.density = Some(Density3D { pixels_per_point: 1.65, pixel_budget: 1_300_000 })`.
- Pace: `view.AdaptiveTiming = new AdaptiveTiming3D(DownshiftMs: 250, UpshiftMs: 6000)`, Rust `set_adaptive_timing`.
- Driving `World3DGl` yourself: call `SampleResolution` once per frame, multiply the size by its answer once.

### Min and Max resolution sliders

Use these rules in app settings. Apps synchronize sliders and any Adaptive toggle. Keep one range and last non-pinned range per preset. Percentages refer to linear scene dimensions. HUD keeps native resolution.

| Input | Result |
| --- | --- |
| Min reaches 100% or user switches Adaptive Off | Save previous adaptive range. Set Min and Max to 100% and render at native size. |
| Lower Min from 100% | Keep Max at 100% and resume adaptation. |
| Switch Adaptive On | Restore previous non-pinned range or configured adaptive defaults. Ultra starts at 100/100 and can unlock by lowering Min. |
| Move either slider past its partner | Last edit wins. Move other bound to match and clamp current scale immediately. |
| Equal bounds below 100%, e.g. 70/70 | Show **Fixed 70%**. Reopen range to resume previous Auto or manual FPS target. |

For native Off in Rust, set both `target_ms = None` and `scale = 1.0`. Clearing target alone freezes current scale. Keep preset effects intact. In hosted C#, `AdaptiveResolution = false` bypasses slider bounds. Native output also requires global `Add3dSettings.RenderScale` at 1. For fixed percentages below 100%, keep controller enabled with equal bounds. Density and pixel budget guide open ranges. Explicit limits take priority. Verify both drag directions, touch scrolling, preset switching, toggle round trips and actual texture dimensions.

### Edge smoothing

Edge smoothing defaults of SkiaWorld3D: `Msaa` on, `Smaa` off (`bool?`, null means off). Use one kind of edge smoothing at a time: **with MSAA on, keep SMAA off**. SMAA over an MSAA picture softens it and costs a full-screen pass. `Msaa` is on by default, so choosing SMAA means setting both: `view.Msaa = false; view.Smaa = true;` (`world.msaa = false; world.smaa = true;` in Rust). In a settings panel, let turning one on turn the other off. A preset set that works: phones and light desktop presets SMAA, strong desktop presets MSAA 2x or 4x.

- `view.MsaaSamples = 2` / `world.msaa_samples = 2` takes 2 or 4. A device without 2x draws with 1x then, never more than you asked for.

### Switches for a settings page

`view.DisabledFeatures = WorldFeatures3D.Probes | WorldFeatures3D.Bloom;`, Rust
`world.set_disabled_features(WorldFeatures3D::PROBES | WorldFeatures3D::BLOOM)`. `None` gives everything back as you set it up.
Names: `Atmosphere`, `Shafts`, `VolumetricFog`, `Clearcoat`, `Ssr`, `Planar`, `Probes`, `SeaMirror`, `ObjectMotion`, `PostProcessing`, `Bloom`,
`DepthOfField`, `Grading`, `PointLights`, `Glow`, `Particles`, `Rain`, `Wetness`, `Smaa`, `AmbientOcclusion`, `Hdr`, `NearShadows`.
Set them before the warm-up. Hide `SeaMirror` while no water is in view.

### Phone settings of a World3D scene

A starting point for mid-range phones, C# `SkiaWorld3D` (Rust names in brackets). Tune per scene and measure on the phone.

```csharp
Add3dSettings.RenderScale = 1;                              // Android default .8 multiplies the scale below
view.MinimumScale = .5f;                                    // lowest sharpness you accept
view.MaximumScale = .8f;
view.TargetFps = 38;                                        // resolution.auto_target_fps; null = half the display's refresh rate
view.AdaptiveTiming = new AdaptiveTiming3D(250, 2500);      // resolution.set_adaptive_timing
view.Msaa = false;
view.Smaa = true;
view.ScreenReflectionSettings = new ScreenReflections3D(Steps: 8, Distance: 12);   // world.screen_reflections
view.SpecializedShaders = true;                             // world.specialized_shaders
```

- `ScreenReflections3D(Steps = 24, Distance = 25, Thickness = .35)`: 4 to 64 steps. Fewer steps and a shorter distance cost less.
- Leave bloom, volumetric fog and the finishing pass off, and raise the lighting fog density for foggy weather instead.
- Keep small plants out of `SetPlane`: a planar mirror draws every listed mesh a second time.

### What makes a World3D scene fast on phones

Measured on a mid-range phone (Mali-G57) in a full racing scene. Take them in this order, one at a time, and measure the same drive before and after.

0. **Polygon budgets and pictures come first, while the art is made.** Count triangles over all passes: main picture, shadow map, mirrors. Give each object a budget by its size on screen and lighter versions for far, mirror and shadow (a car: 30,000 on phones, 3,000 far away; a tree: 900 near, two crossed pictures far). Use pictures for sky, clouds, smoke and dust (`ParticleSheet3D`), far trees and houses, lamp glow and contact shadows. The steps below tune what is left.

1. **Pixels first.** Cost follows the 3D picture's size, so use automatic resolution with a floor you accept (40 to 50 %) and a goal of 38 FPS. 35 % instead of 50 % drew about 1.6x the frames. The HUD stays sharp at any 3D size.
2. **Then the surface shader.** Give far and plain surfaces a material that reads fewer pictures (`far_material`), and set `alpha_cutoff` only on real cutouts such as leaves and fences: every other surface then lets the phone skip covered pixels, about 20 % more frames.
3. **Draw only what counts.** Cut land, road and walls into stretches (`add_stretches`), switch to far meshes by size on screen, and merge small roadside things into one mesh per stretch.
4. **Turn off passes that show nothing now.** No sun shadow map at night, in a tunnel or under closed sky; screen reflections and the road mirror only on a wet road; interiors such as a tunnel only near them.
5. **Lighter mirrors.** `set_planar_mesh` with a simple mesh, only for the nearest few objects.
6. **One edge smoother.** SMAA on phones with MSAA off, or MSAA alone, never both: together they cost more and look softer.
7. **Cache the UI over the scene.** The scene repaints every frame, and everything drawn over it with it. Give each panel section, button row and icon an `Image` cache (`UseCache = SkiaCacheType.GPU` in C#), leave only live gauges uncached. See "Cache plan" in `drawnui-rust` and the caching rules in `drawnui`.
8. **Paint skies from a picture** (a 4096 px wide panorama), drawn late and just before the far plane, so covered sky costs nothing.

Inside its polygon budget (this scene: 0.6 to 0.8 million triangles a frame) pixels decide: a quarter of a million triangles fewer then gave 5 % more frames.

**More that pays off**

- **Far meshes by size on screen**, one setting in points for all objects, windows and devices: `distance = size * window height in points / (2 * tan(field_of_view / 2) * points)`, then `set_distant_lod(distance * 0.85, distance, mesh, material)`. 40 points suit a phone, 20 a computer.
- **Resolution target = the frame rate you promise.** Automatic resolution stops lowering the picture once its target is met, so a 60 FPS game needs a 60 FPS target.
- **Few real lights:** each is weighed on every lit pixel. Real lights for the player and the nearest objects, `add_glow` for the rest.
- **Environment picture with ground** in its lower half, so surfaces facing down get ground light.
- **Exposure and color look act on the whole picture.** Change them at a tunnel or a door only where no wall of the place you leave is in view, spread over some tens of metres.
- **Car paint that holds in every weather:** metalness 0.4, roughness 0.5, clearcoat 0.9 with roughness 0.1, on the standard material.

**Measuring**

- Same run, same weather, resolution held fixed, at least three runs in turn. Automatic resolution answers a heavier scene with a softer picture at the same FPS.
- Try a small and a large window. Equal FPS means resolution is not the limit: look at passes, draw calls and CPU work.
- Keep the game window visible with the screensaver off and no builds running: Windows slows a covered window down.
- Android landscape: `adb shell dumpsys SurfaceFlinger` shows `DEVICE` for a layer the display hardware puts on screen itself, `CLIENT` when the GPU composes it once more.

**Phone browsers**

- Keep every texture at 4096 pixels a side or less, long strips along a road or river included: this is the limit of Chrome on many phones, and a larger picture is refused, which leaves the surface dark. Installed Vulkan apps take 8192, so look at the scene in the phone's browser too. The page can read the limit with `gl.getParameter(gl.MAX_TEXTURE_SIZE)`.
- Measure from the second visit on. The first one also builds the shaders and runs slower for a while.
- Warm up behind the loading screen and read the result: a warm-up that ends with an error leaves the remaining shaders to be built while the player moves.
- One WebAssembly file over 25 MB: store it compressed with brotli and serve it with `Content-Encoding: br`, some hosts refuse larger files.

### Night scenes

- **Count spot lights in the 12.** The surface shader takes 12 lights in total, spot lights first, then point lights in the order given; the rest are left out and the console says so once ("World3D: 1 spot + 12 point lights asked, 12 drawn"). Read that line after every light you add. Let two lights that never matter together share a place (a rim light steps aside while a flash is on), and fade a shared place through zero when it moves from one subject to another.
- **Fill light for a dark subject on a wet road:** put a small point light just above the ground, close to the subject's front. It lights the front from below and its reflection on the road reads as the subject's own lamp mirrored in the water. A light at chest height leaves a loose bright patch on the road instead.
- **Volumetric fog over close cards** (drops on a lens, a window frame): these sit nearer than the fog's `Start`, so they stay clear. Check them again after changing it.

## DrawnUI for .NET

Same contract: looks, interaction rules, warming ahead, one-pass scenes. Properties instead of
builder calls, events instead of closures, fluent helpers in `Add3dFluent`.

```csharp
using DrawnUi.Add3d;

new SkiaModel3D(glbBytes)
{
    Animation = "Idle",
    Yaw = 25, Pitch = 10,
    PinchZoom = true,
    ResetOnDoubleTap = true,
}
.OnTapped3D((me, hit) => me.PlayOnce("Hit"));
```

`SkiaModel3D` (constructors `(byte[] glb)`, `(Model3D model)`, `()`):
- Loading: `Source` (URL or app file, loads async), `LoadState` (`LoadState3D.Loading` / `Ready` /
  `Failed`), `Error`, event `LoadStateChanged`.
- Names: `Animations`, `NodeNames`, `MaterialNames`, `CurrentAnimation`.
- Playing: `Animation`, `IsPlaying`, `Speed`, `CrossfadeMs`, `AutoRotate` (degrees per second),
  `Play`, `PlayOnce`, `Hold`, `PlayLayer`, `StopLayer`, event `AnimationEnded`, `IsAnimating`.
- View: `Yaw`, `Pitch`, `Zoom`, `Orbit` (default true), `PinchZoom` (default false), `MinZoom` (0.5),
  `MaxZoom` (2.5), `ResetOnDoubleTap`, `LockPitch`, `TiltToPointer` (degrees, 0 = off), `ResetView()`,
  event `ViewChanged`.
- Looks: `Look` (`Look.Lit` / `Toon` / `Flat`), `OutlineWidth` (points), `OutlineColor` (black),
  `Antialias`.
- Nodes: `SetNodeVisible`, `SetNodeTranslation(name, x, y, z)`, `SetNodeRotation` (x, y, z degrees, or a
  `Quaternion` for turns worked out in code), `SetNodeScale`, `ResetNode`.
- Materials: `SetMaterialColor`, `SetMaterialImage(name, Texture3D)`, `SetMaterialRoughness(name,
  float?)` (null = the file's), `SetMaterialVisible`; fluent `.MaterialImage(name, texture)`.
- Taps: event `Tapped3D` with `ModelHit(Node, Material, Point)`, `HitTest(x, y)`,
  `ScreenPosition(Vector3)` returning `PointOnScreen(X, Y, Occluded)`.

`SkiaScene3D`:
- Models: `.Model(name, byte[] glb)` / `.Model(name, Model3D)` (chainable).
- Objects: `Add(name, model, x, y, size)`, `Remove`, `ClearObjects`, `SetPosition`, `SetFacing`, `SetSize`,
  `SetVisible`, `ObjectNames`, `Errors`.
- Playing: `Play(name, animation)`, `PlayOnce`, `Hold`, `SetSpeed`, `IsPlaying`, `SetPlaying`,
  `CurrentAnimation(obj)`, event `AnimationEnded` (`SceneAnimationEnded(Object, Animation)`).
- Materials: `SetMaterialColor(name, material, color)`, `SetMaterialImage(name, material, image)`.
- Looks: `Tilt` (degrees, default 15), `Look`, `OutlineWidth`, `OutlineColor`, `Antialias`.
- Taps: event `Tapped3D` with `SceneHit(Object, Node, Material)`, `HitTest(x, y)`.
- Fluent on both controls: `.OnAnimationEnded((me, name) => ...)`, `.OnTapped3D((me, hit) => ...)`.

Shapes: `Mesh3D.Lathe(profile, segments)`, `Cylinder`, `Sphere`, `Torus`, `Cuboid`, `Extrude(SKPath,
depth)`, `TriangleCount`; `new Model3D().Part(name, mesh, color).At(x, y, z).Turned(x, y, z)
.Scaled(x, y, z).Inside(parent)` (each applies to the last part). `Texture3D.Decode(bytes)`,
`Texture3D.FromImage(SKImage)`.

Desktop heads: draw with `RenderingMode = Accelerated` (the 3D pass uses the canvas's GPU context; a CPU canvas
shows no 3D). WPF needs nothing more (its ANGLE build comes with DrawnUi.Wpf). OpenTK: the window's OpenGL context
must be 3.3 core or newer (Linux 3.3, Windows 4.6, macOS 4.1 forward-compatible, as the OpenTK samples ask for).

Zoom with the wheel: Ctrl / Cmd + wheel and touchpad pinch arrive as a zoom wheel
(`WheelEventArgs.IsZoom` in AppoMobi.Gestures); a `SkiaScroll` offers such a wheel to the control
under the pointer first, so a viewer with `PinchZoom` zooms while a plain wheel scrolls the page.

## DrawnUI for React

The .NET names, as component props; methods through a ref.

```tsx
import { SkiaModel3D } from "drawnui-react-add3d";

<SkiaModel3D
  Glb={avatarGlb}                     // the .glb file's bytes (keep the same array between renders)
  Animation="Idle"
  Yaw={25} Pitch={10}
  PinchZoom={true}
  ResetOnDoubleTap={true}
  HorizontalOptions="Fill"
  HeightRequest={320}
  Tapped3D={(me, hit) => me.PlayOnce("Wave")}
/>
```

- Sources: `Glb` (bytes), `Source` (an address, with `LoadState` / `LoadStateChanged`), `Model` (a `Model3D` made in
  code).
- `SkiaScene3D` for many objects in one pass, driven through its ref (`Add`, `SetPosition`, `Play`, ...).
- Classes (`Model3D`, `Mesh3D`, `Texture3D`, `Look`, `LoadState3D`) also come from `drawnui-react-add3d/core`.
- Lights, effects, shader slots and `SkiaWorld3D` in this skill are for .NET and Rust.

## Work inside Add3D

- Trace each target from Skia's active GPU backend through Add3D dispatch to actual draw calls. Check support per control and render pass. New controls do not inherit backend support automatically.
- Keep gameplay, assets and scene setup in apps. Extend shared Add3D materials, draw commands and render passes for reusable features. Route new controls through existing backend dispatch. If current abstractions cannot express requested feature, extend them before adding platform code. Never build parallel renderers for samples, even inside Add3D.
- Preserve host backend selection and reuse Skia's GPU context or device and queue. On Android, forcing OpenGL ES also switches Skia 2D for that window.
- Never silently force OpenGL or any other backend.
- **SkSL only. Any other shader language is prohibited in a cross-platform Add3D app.** An app that targets iOS, Android or desktop, and not only a browser page, writes every effect in SkSL: colors, light, noise, weather, water, glows, masks. No effect math in GLSL, HLSL, MSL or WGSL files, not for one platform, not "for now", not in samples. Write it once in shared SkSL and let Add3D generate GLSL, SPIR-V and MSL for every supported target.
- **Allowed outside SkSL: a thin stage wrapper only**, where a custom World3D stage needs one: inputs and outputs, uniforms, texture reads, derivatives (`fwidth`, `dFdx`), then one call into SkSL. Pass sampled values and derivatives as arguments. For snow, pass sampled grain, base red, coverage and blend. Thresholds, tint, clamping and blending are SkSL.
- **Check before every commit and release:** open each `.frag`, `.vert` and `.glsl` file of the app. A constant color, a `smoothstep`, a `mix` or noise in it is effect math: move it to `.sksl`. If SkSL cannot express something, say so and ask. Never write it in GLSL quietly.
- If translation or host bindings cannot express an effect, extend shared translator or expose shared material through Rust and matching C# bindings, or report gap. Never bypass it with backend-specific shading. Compile shared kernels as SkSL, validate translated stages, regenerate affected shader packs and check rendered frames on each claimed backend.
- Verify full scene on each claimed backend with runtime backend logs and rendered frames. Check resize, resource cleanup and frame timings at matched quality. Record untested or unsupported paths explicitly. Shader translation and pipeline creation alone cannot establish rendering support.
