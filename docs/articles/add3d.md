---
ogTitle: "Embed real 3D in your 2D UI | DrawnUI"
ogDescription: "Render glTF models with gestures, effects and animations inside your app on the web, desktop, and mobile."
ogImage: "https://drawnui.net/images/add3d-og.jpg"
ogUrl: "https://drawnui.net/articles/add3d.html"
description: "Render glTF models with gestures, effects and animations inside your app on the web, desktop, and mobile."
---
# 3D in DrawnUI

Real 3D models, live, inside your DrawnUI screens: they scroll with the page, take taps, and share the GPU your UI already uses. No WebView, no native 3D view, no game engine.

The 3D add-on runs everywhere DrawnUI runs: .NET MAUI (Android, iOS, Mac, Windows), WPF, OpenTK (Windows, Linux), Blazor, pure WebAssembly, React, and Rust (Windows, macOS, Linux, iOS, Android, web). It draws glTF models with their skeleton animations, shapes made in code and images on 3D surfaces, through the GPU context Skia already uses, so a 3D control lays out, scrolls, caches and takes gestures like any other control.

<a href="https://add3d.drawnui.net"><img src="../images/add3d-hero.jpg" alt="Real 3D, right in your UI: a shop list with 3D thumbnails, a globe with a pin on London, a loyalty card and dice, drawn by DrawnUI" width="100%" /></a>

## Try in browser

One gallery, seven heads, same code shape. Open it in your browser:

<p>
<a class="btn btn-primary" href="https://add3dnet.drawnui.net">.NET · WebAssembly</a>
<a class="btn btn-primary" href="https://add3dblazor.drawnui.net">.NET · Blazor</a>
<a class="btn btn-primary" href="https://add3dreact.drawnui.net">React</a>
<a class="btn btn-primary" href="https://add3d.drawnui.net">Rust</a>
</p>

MAUI, WPF and OpenTK run the same gallery as apps: see [Samples](#samples).

## Hello 3D

A model with its animation, turning under the finger:

# [C#](#tab/csharp)

```csharp
using DrawnUi.Add3d;

new SkiaModel3D(dragonGlb)            // the .glb file's bytes
{
    Animation = "CharacterArmature|Flying_Idle",
    PinchZoom = true,
    HorizontalOptions = LayoutOptions.Fill,
    HeightRequest = 360,
}
```

# [React (TSX)](#tab/tsx)

```tsx
import { SkiaModel3D } from "drawnui-react-add3d";

<SkiaModel3D
  Glb={dragonGlb}                     // the .glb file's bytes
  Animation="CharacterArmature|Flying_Idle"
  PinchZoom={true}
  HorizontalOptions="Fill"
  HeightRequest={360}
/>
```

# [Rust](#tab/rust)

```rust
use drawnui_add3d::prelude::*;

SkiaModel3D::new(include_bytes!("assets/dragon.glb"))
    .animation("CharacterArmature|Flying_Idle")
    .pinch_zoom(true)
```

---

## Install

Add the package for your framework and head, then use the controls. There is no startup registration.

| Framework | Head | Package | Draws with |
|---|---|---|---|
| DrawnUI for .NET | .NET MAUI: Android, iOS, Mac Catalyst, Windows | `DrawnUi.Maui.Add3d` | Vulkan or OpenGL ES on Android, Metal on iOS and Mac, ANGLE on Windows |
| | WPF | `DrawnUi.Wpf.Add3d` | ANGLE |
| | OpenTK: Windows, Linux | `DrawnUi.OpenTk.Add3d` | OpenGL 3.3 or newer |
| | Blazor WebAssembly | `DrawnUi.Blazor.Add3d` | WebGL2 |
| | Pure WebAssembly | `DrawnUi.Web.Add3d` | WebGL2 |
| DrawnUI for Rust | Windows, Linux, macOS, iOS, Android, Web | crate `drawnui-add3d` | OpenGL, Metal, Vulkan, WebGL2 |
| DrawnUi.React | Web | npm `drawnui-react-add3d` | WebGL2 |

The controls, properties and methods have the same names in every framework, in each language's style:

| | C# | React (TSX) | Rust |
|---|---|---|---|
| Import | `using DrawnUi.Add3d;` | `import { SkiaModel3D, SkiaScene3D } from "drawnui-react-add3d";` | `use drawnui_add3d::prelude::*;` |
| Property | `PinchZoom = true` | `PinchZoom={true}` | `.pinch_zoom(true)` |
| Method | `PlayOnce("Wave")` | `PlayOnce("Wave")` | `play_once("Wave")` |
| Tap | `.OnTapped3D((me, hit) => ...)` | `Tapped3D={(me, hit) => ...}` | `.on_tapped_3d(\|me, app, cx, hit\| ...)` |

The text below uses the C# names; every example comes in all three languages.

Some parts of this page are marked **Preview**. In .NET they come in version 11.0.1-pre10 of the same packages, and names can still change. Install it by version, for example for WPF:

```bash
dotnet add package DrawnUi.Wpf.Add3d --version 11.0.1-pre10
```

For OpenTK, always name the version: `--prerelease` picks the older pre3 there.

In DrawnUI for Rust they are in development and come with a later release of `drawnui-add3d`.

On .NET desktop heads the canvas draws with `RenderingMode = RenderingModeType.Accelerated`: the 3D pass uses the canvas's GPU context.

## Samples

The 3D gallery is the same app in every framework:

<img src="../images/add3d-scenes.jpg" alt="The 3D gallery and a sign-up form with a 3D mascot, drawn inside a normal app screen" width="100%" />

| Framework | Runs on | Code | Try in browser |
|---|---|---|---|
| DrawnUI for .NET, pure WebAssembly (DrawnUi.Web) | browser | [Add3dGalleryWeb](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wasm/Samples/Add3dGalleryWeb) | [add3dnet.drawnui.net](https://add3dnet.drawnui.net) |
| DrawnUI for .NET, Blazor WebAssembly | browser | [Add3dGallery](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Blazor/Samples/Add3dGallery) | [add3dblazor.drawnui.net](https://add3dblazor.drawnui.net) |
| DrawnUI for .NET, MAUI | Android, iOS, Mac, Windows | [Add3dGalleryMaui](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Maui/Samples/Add3dGalleryMaui) | run the sample |
| DrawnUI for .NET, WPF | Windows | [Add3dGalleryWpf](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wpf/Samples/Add3dGalleryWpf) | run the sample |
| DrawnUI for .NET, OpenTK | Windows, Linux | [Add3dGalleryOpenTk](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/OpenTk/Samples/Add3dGalleryOpenTk) | run the sample |
| DrawnUI for Rust | Windows, macOS, Linux, iOS, Android, browser | [examples/gallery3d](https://github.com/DrawnUi/DrawnUi.Rust/tree/main/examples/gallery3d) | [add3d.drawnui.net](https://add3d.drawnui.net) |
| DrawnUi.React | browser | [samples/add3d](https://github.com/DrawnUi/DrawnUi.React/tree/master/samples/add3d) | [add3dreact.drawnui.net](https://add3dreact.drawnui.net) |

The five .NET versions share one gallery: [Add3dGallery.Shared](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Shared/Samples/Add3dGallery.Shared).

## Why it is different

- **Normal control.** It takes part in layout, scrolling, caching, gestures and accessibility like any other DrawnUI control.
- **Same API everywhere.** Same names in C#, TSX and Rust, so code moves between frameworks.
- **Skia's own GPU.** It draws through the GPU context Skia already uses: Vulkan, Metal, ANGLE, OpenGL or WebGL2.
- **Pages keep scrolling.** Inside a scroll, an up and down drag scrolls the page and a sideways drag turns the model.
- **Free at rest.** A model that is still asks for no frames, models off screen cost nothing, and models near the screen are rendered ahead so they appear at once.

## Why not just SKMesh?

`SKMesh` draws triangles with your own SkSL shaders. It is the right tool for shader effects and custom 2D or 2.5D geometry. For 3D objects, everything beyond the triangles is yours to build:

| You need | With SKMesh | With the 3D add-on |
|---|---|---|
| Shapes and models | Generate triangles by hand, write your own glTF loader | `Mesh3D` shapes in code, glTF files with materials and textures |
| What is in front | No depth buffer on the 2D canvas: drop back faces and sort by hand | Real depth buffer on the GPU |
| Turning and perspective | Rotate and project every point yourself | `Yaw`, `Pitch`, zoom and framing built in |
| Look | Your own texture sampling and lighting shader | Lit, Toon and Flat looks, filtered textures, smooth edges |
| Animation | Your own skeleton system | glTF animations by name: loop, play once, blend, layers |
| Interaction | Your own drag, fling, pinch and hit math | Turn, fling, zoom, double tap reset, `Tapped3D` with the part hit |
| Labels on the model | Project and hide-test points yourself | `ScreenPosition` tells where a point is and whether it is hidden |
| Cost at rest | Redraws unless you stop it | Still model asks for no frames |

A globe with city pins is `Mesh3D.Sphere`, an Earth image and a few lines with the add-on. With `SKMesh` it is a small 3D engine to write and maintain.

Use `SKMesh` for effects. Use the 3D add-on for objects.

## Where it fits

- Product viewers: furniture, shoes, gadgets you turn with a finger, with fabric swatches and prices.
- Model that answers a tap, avatar beside a form, reward chest, globe with pins, card that flips.
- Games: 3D characters and elements inside a 2D game.

For a full 3D world with a free camera, physics and shadows, use a game engine. Vector illustrations and designer animations stay Lottie or SVG.

## Two controls

- **`SkiaModel3D`**: one model framed by its own camera.
- **`SkiaScene3D`**: one 3D layer over 2D content. Objects are placed in the layer's points like sprites, each with its own animation, and the whole layer draws in one pass.

## Whole worlds: World3D (preview)

> [!NOTE]
> **Preview**: .NET packages 11.0.1-pre10. In development for Rust.

The two controls above put 3D into a 2D screen. World3D goes the other way: a whole place you move through, with DrawnUI controls on top. In the Isles sample you steer a small boat between tropical islands. Navigation lights glow on the rails, buoys blink, the hull leaves a wake, spray flies off the bow, and rain and fog roll in when the weather turns. The steering wheel and buttons over it are ordinary DrawnUI controls.

World3D ships inside the same packages as the 3D controls. MAUI, WPF and OpenTK apps have it with nothing to add. A .NET browser app switches it on with one property:

```xml
<PropertyGroup>
  <Add3DEnableWorld>true</Add3DEnableWorld>
</PropertyGroup>
```

Then put a `SkiaWorld3D` on a page and build the world in its `Build` callback. Rust apps will use `World3D` from the `drawnui-add3d` crate. The full story, with weather, lights, reflections and draw distance, is on the [World3D](world3d.md) page.

## Showing a model

# [C#](#tab/csharp)

```csharp
using DrawnUi.Add3d;

new SkiaModel3D(avatarGlb)            // the .glb file's bytes
{
    Animation = "CharacterArmature|Idle",
    Yaw = 25, Pitch = 10,
    PinchZoom = true,
    ResetOnDoubleTap = true,
    HorizontalOptions = LayoutOptions.Fill,
    HeightRequest = 320,
}
.Assign(out _avatar)
.OnTapped3D((me, hit) => me.PlayOnce("CharacterArmature|Wave"));
```

# [React (TSX)](#tab/tsx)

```tsx
import { SkiaModel3D } from "drawnui-react-add3d";

<SkiaModel3D
  Glb={avatarGlb}                     // the .glb file's bytes, kept stable (a constant or useMemo)
  Animation="CharacterArmature|Idle"
  Yaw={25} Pitch={10}
  PinchZoom={true}
  ResetOnDoubleTap={true}
  HorizontalOptions="Fill"
  HeightRequest={320}
  Tapped3D={(me, hit) => me.PlayOnce("CharacterArmature|Wave")}
/>
```

# [Rust](#tab/rust)

```rust
use drawnui::prelude::*;
use drawnui_add3d::prelude::*;

SkiaModel3D::new(include_bytes!("assets/avatar.glb"))
    .animation("CharacterArmature|Idle")
    .view_angles(25.0, 10.0)
    .pinch_zoom(true)
    .reset_on_double_tap(true)
    .assign(&mut app.avatar)
    .on_tapped_3d(|me, _app: &mut App, _cx, _hit| {
        me.play_once("CharacterArmature|Wave");
    })
```

---

Names come from the file: `Animations`, `NodeNames` and `MaterialNames` list them. Look them up there, never guess them.

### Loading

- Pass the bytes of a glTF 2.0 binary (`.glb`), or set `Source` to a URL or an app file to load it in the background.
- `LoadState` tells `Loading`, `Ready` or `Failed` (`LoadStateChanged`, `Error`). Show your own message on `Failed`: the control stays empty.
- Controls showing the same model share one copy. What you set before it arrives (`Animation`, `IsPlaying`, `Speed`) applies once it is there.

### Animations

- `Animation` plays in a loop. `PlayOnce` plays and returns to the loop, `Hold` plays and stays on the last frame, `PlayLayer` / `StopLayer` play on top of the loop.
- `Speed`, `CrossfadeMs`, `IsPlaying`, and the `AnimationEnded` event after `PlayOnce` or `Hold`.

### Parts and materials

- Nodes by name: `SetNodeVisible`, `SetNodeTranslation`, `SetNodeRotation`, `SetNodeScale`, `ResetNode`.
- Materials by name: `SetMaterialColor`, `SetMaterialRoughness` (0 shiny, 1 matte), `SetMaterialVisible`, and `SetMaterialImage` with a `Texture3D` to put any image on a surface. `null` puts back what the file had.

### Taps

- `Tapped3D` tells the node, the material and the 3D point hit. A tap on empty space around the model is not a 3D tap.
- `ScreenPosition(point)` tells where a 3D point is on screen and whether the model hides it: pin labels to a model from `ViewChanged`.

### Turning and zooming

<a href="https://add3d.drawnui.net"><img src="../images/add3d-gallery.jpg" alt="A product viewer in the 3D gallery: a sofa with fabric swatches and hotspots" width="640" /></a>

The control behaves the same on every platform:

- Inside a scroll, a drag decides its direction at the start: up and down scrolls the page, sideways turns the model. Without a scroll around it, a drag turns it freely.
- A plain mouse wheel scrolls the page. Ctrl or Cmd + wheel, a touchpad pinch or a two-finger pinch zooms (`PinchZoom`, `MinZoom`, `MaxZoom`).
- A double tap resets the view (`ResetOnDoubleTap`), and `ResetView()` does it from code.
- `Fling = true`: a drag that is let go keeps the model turning, slowing down like a scroll after a swipe; a finger put down stops it.
- `LockPitch` keeps the horizon level, `Orbit = false` turns dragging off, `AutoRotate` turns the model slowly at rest, and `TiltToPointer` makes it lean toward the mouse or finger.

### Framing

The control fits its model tightly and never cuts it: it fits the model's real outline as it turns around the vertical axis, at the current pitch, with a little air around it, and keeps every animation of the file in frame.

- `FrameAnimations`: the animations kept in frame besides the model at rest; `null` (default) = every animation of the file. When the file has bigger animations the app never plays (a jump, a fall), name only the ones it plays, and the model shows larger.
- `FrameMargin`: room kept around the resting model, in model units (default 0), for parts that move past it (dice that tumble and hop, swinging arms). The view backs off so they stay in sight.

## Shapes made in code

Simple objects need no file: build a `Model3D` from parts.

# [C#](#tab/csharp)

```csharp
new SkiaModel3D(new Model3D()
    .Part("earth", Mesh3D.Sphere(1), Colors.White))
    .MaterialImage("earth", Texture3D.Decode(earthJpg));
```

# [React (TSX)](#tab/tsx)

```tsx
import { SkiaModel3D, Model3D, Mesh3D, Texture3D } from "drawnui-react-add3d";

// make the model once: a new Model value rebuilds the scene
const earth = useMemo(() => new Model3D().Part("earth", Mesh3D.Sphere(1), "#FFFFFF"), []);

<SkiaModel3D
  Model={earth}
  ref={(m) => { m?.SetMaterialImage("earth", Texture3D.Decode(earthJpg)); }}
/>
```

# [Rust](#tab/rust)

```rust
SkiaModel3D::from_model(&Model3D::new().part("earth", Mesh3D::sphere(1.0), Color::WHITE))
    .material_image("earth", Texture3D::decode(include_bytes!("assets/earth.jpg")).unwrap())
```

---

Meshes:

- `Sphere`, `Cylinder`, `Torus`, `Cuboid`.
- `RoundedCuboid(width, height, depth, radius, atlas = false)`: a centered box with rounded edges and corners (a die, a soap bar, a phone, a cushion); `radius` is at most half the smallest side. An image covers each face whole, upright on the sides, as on `Cuboid`. With `atlas: true` each face takes its own cell of one image split 3 x 2: +X, -X, +Y on the top row, -Y, +Z, -Z on the bottom, for example a die's six faces in one image.
- `Lathe` (a turned profile) and `Extrude` (any `SKPath` made 3D).

Each part is placed with `At`, `Turned`, `Scaled` and `Inside(parent)`. `Texture3D.FromImage` takes any Skia image: a photo, or a pattern drawn in code.

## 3D layer: SkiaScene3D

# [C#](#tab/csharp)

```csharp
new SkiaScene3D
{
    Tilt = 30,                        // how much of the objects' tops is seen
    HorizontalOptions = LayoutOptions.Fill,
    VerticalOptions = LayoutOptions.Fill,
}
.Model("character", characterGlb)
.Assign(out _layer)
.OnTapped3D((me, hit) => me.PlayOnce(hit.Object, "CharacterArmature|HitRecieve"));

// place and drive objects from code
_layer.Add("player", "character", x, y, 48);   // object name, model, position in points, height
_layer.SetPosition("player", x, y);
_layer.SetFacing("player", 90);
_layer.Play("player", "CharacterArmature|Walk");
```

# [React (TSX)](#tab/tsx)

```tsx
import { SkiaScene3D, type SkiaScene3DCtrl } from "drawnui-react-add3d";

const layer = useRef<SkiaScene3DCtrl>(null);

<SkiaScene3D
  ref={layer}
  Tilt={30}                           // how much of the objects' tops is seen
  HorizontalOptions="Fill"
  VerticalOptions="Fill"
  Tapped3D={(me, hit) => me.PlayOnce(hit.Object, "CharacterArmature|HitRecieve")}
/>

useEffect(() => {
  const l = layer.current!;
  l.Model("character", characterGlb);
  l.Add("player", "character", x, y, 48);      // object name, model, position in points, height
  l.Play("player", "CharacterArmature|Walk");
}, []);

// from your game code (nothing re-renders)
layer.current!.SetPosition("player", x, y);
layer.current!.SetFacing("player", 90);
```

# [Rust](#tab/rust)

```rust
SkiaScene3D::new()
    .model("character", include_bytes!("assets/character.glb"))
    .tilt(30.0)                       // how much of the objects' tops is seen
    .fill()
    .assign(&mut app.layer)
    .on_tapped_3d(|me, _app: &mut App, _cx, hit| {
        me.play_once(&hit.object, "CharacterArmature|HitRecieve");
    })

// place and drive objects from code
if let Some(mut layer) = cx.get_mut(app.layer) {
    layer.add("player", "character", x, y, 48.0); // object name, model, position in points, height
    layer.set_position("player", x, y);
    layer.set_facing("player", 90.0);
    layer.play("player", "CharacterArmature|Walk");
}
```

---

- `Model(name, ...)` registers a model once; `Add` places an object that uses it, `Remove` and `ClearObjects` take objects away.
- `SetPosition`, `SetFacing`, `SetSize` and `SetVisible` move and change an object; moving it never re-measures the layout.
- `Play`, `PlayOnce`, `Hold`, `SetSpeed` and `AnimationEnded` work per object, `SetMaterialColor` and `SetMaterialImage` per object and material.
- `Tapped3D` tells which object, node and material was hit.

### Outline the selected part (preview)

Show what the user tapped: an outline around a whole object or around one of its parts. The names are the ones `Tapped3D` gives you.

# [.NET](#tab/net)

```csharp
scene.SetSelectionOutline("car", "door_left", width: 3, Colors.Orange);
scene.SetSelectionOutline(null, null, 0, Colors.Transparent); // back to the layer's own outline
```

# [Rust](#tab/rust)

```rust
scene.set_selection_outline(Some(("car", Some("door_left"))), 3.0, Color::ORANGE);
scene.set_selection_outline(None, 0.0, Color::BLACK); // back to the layer's own outline
```

---

Pass no part name to outline the whole object. Removing the object clears its outline.

### Objects in full 3D

> **Preview**: .NET packages 11.0.1-pre10.

Besides objects on the 2D field, `SkiaScene3D` places objects in world units (y up, as in glTF) with a camera the app sets:

```csharp
scene.Camera = new Camera3D(Position: new(0, 1.5f, 4), LookAt: Vector3.Zero, FovDeg: 35, Near: .1f, Far: 50);

scene.AddXyz("case", "case", Vector3.Zero);                              // object of model "case" at position
scene.AddXyz("crown", "crown", Vector3.Zero);
scene.Attach("crown", "case");                                           // crown follows case
scene.SetTransform("case", new(0, 0, 0), new(-9, 0, 0), Vector3.One);    // position, XYZ degrees, scale
scene.SetNodePose("case", "lid", translation: null, degrees: new(70, 0, 0)); // open lid over its animation
```

- `Camera`: `null` (default) = straight-on view of field in points; objects keep their transforms when it changes.
- `SetTransform(name, position, degrees, scale)`: relative to parent or world; from then on object is placed in world units. False for unknown object, batch, non-finite values or scale 0.
- `Attach(child, parent, node = null)`: child's transform becomes relative to parent's origin, or to parent's named node (that node's animation moves it too). Both need a transform. `Detach(child)` undoes it. False for unknown names, nodes or loop.
- `SetNodePose(name, node, translation, degrees)`: poses one node over its animation (lid opening, crown pulled out); attached objects follow. Both `null` = animation's own pose again.
- `WorldTransform(name)` and `NodeWorldTransform(name, node)`: final `Matrix4x4` with animation and parents included (camera focus, labels); position is `.Translation`.
- Objects keep tap picking, attached ones included.

## Looks

| `Look` | What it gives |
|---|---|
| `Look.Lit` (default) | shaded by a key light, a soft fill and the sky |
| `Look.Toon` | two tones, lit and shade, like a cartoon |
| `Look.Flat` | each color as it is: an illustration |

`OutlineWidth` and `OutlineColor` draw an ink line around every shape; Toon or Flat with an outline gives a drawn look. Looks switch live: models, positions and animations stay. Edges are smooth from the start, with 4 samples a pixel. Set `Antialias = false` to turn that off for one control, or choose the level for every model and scene with `Add3dSettings.Antialias = Antialias3D.X2` (`Off`, `X2` or `X4`).

## SkSL shaders on 3D surfaces

3D shaders in DrawnUI are written in **SkSL** and are **cross-platform**: one SkSL text is a 3D shader on OpenGL (Windows, Linux, Android), WebGL2 (browsers), Vulkan (Android) and Metal (iOS, macOS). No GLSL, MSL or SPIR-V to write. It is the same text a 2D `SkiaShaderEffect` takes (`half4 main(float2 fragCoord)`), so one shader can run on a 2D control and on a 3D surface.

### How it reaches the GPU

Hand the text to a slot on `SkiaModel3D` or `SkiaScene3D`; nothing else is registered or compiled by the app. DrawnUI 3D inserts the slot into its own 3D program and compiles it for the GPU the canvas runs on: as GLSL on OpenGL and WebGL2, translated to SPIR-V on Vulkan and to MSL on Metal.

| Slot | What its result does | .NET | Rust (build / set) |
|---|---|---|---|
| Glow | added on top, unlit (emissive) | `GlowShader` | `.glow_shader(sksl)` / `set_glow_shader(Some(..))` |
| Color | replaces material's color and texture, then lit | `ColorShader` | `.color_shader` / `set_color_shader` |
| Normal | rgb = tangent-space normal map, green up | `NormalShader` | `.normal_shader` / `set_normal_shader` |
| Movement | rgb added to vertex position, in model units | `MovementShader` | `.movement_shader` / `set_movement_shader` |
| Alpha | `.a` multiplies surface's alpha | `AlphaShader` | `.alpha_shader` / `set_alpha_shader` |

`null` / `None` turns slot off. Material can have its own: `SetMaterialGlowShader` (.NET), `set_material_glow_shader(material, ..)` (Rust; on `SkiaScene3D` `(object, material, ..)`), same for every slot; material's slot wins over control's.

### Glow example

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

### Rules for slot text

- One complete SkSL effect: its `uniform` lines, helper functions and `half4 main(float2 fragCoord)`.
- Declare every input it reads as `uniform`.
- Read images only through `uniform shader name;` with `name.eval(point)`.
- Index uniform arrays only with loop counter; no Skia-only helpers beyond `child.eval(p)`.
- Keep names free of prefixes `u_`, `v_`, `a_`, `o_`, `dui_` (used by DrawnUI 3D itself).

### Inputs

- As in 2D: `fragCoord` = surface's uv times shader size (y down), `iResolution` = that size (512 x 512 by default; `ShaderWidth` / `ShaderHeight`, Rust `.shader_size(w, h)`), `iOffset` = 0, `iTime`, `iMouse` (press or drag on surface; per object in scene). Write `(fragCoord - iOffset) / iResolution` and same text works in 2D and 3D.
- 3D only: `uniform float3 iPosition;` (surface point), `iNormal` (facing viewer), `iViewDirection` (toward viewer), `uniform int iMaterialIndex;` (-1 = none), `uniform shader iMaterialImage;` with `iMaterialImageResolution` (material's own texture, so color slot can tint it instead of replacing it).
- Your own uniforms: `SetShaderUniform(name, ...)` (Rust `.shader_uniform(name, &[..])`); image child: `SetShaderImage(name, texture)` (Rust `.shader_image(name, texture)`).

### Good to know

- Slot that reads `iTime` redraws every frame while control is on screen; one without it costs nothing per frame.
- Surfaces with movement slot are tapped where they are drawn (hit test runs on GPU).
- Return premultiplied colors as in 2D; DrawnUI 3D linearizes them before lighting.
- **Compile errors**: surface draws without slot, reason is in `ShaderError` (.NET) / `error()`, `shader_error()` (Rust), one line per failing program, named by object and material.
- **Prepare while loading**: `canvas.PrepareShaders(...)` (.NET), `prepare_shaders(cx, &[ShaderSet::new().glow(t).lit(true)])` (Rust) builds programs before 3D shows; otherwise first frame that draws new slot text compiles it.
- **Lights**: `Lights.Sksl` (.NET) / `LIGHTS_SKSL` (Rust), prepended to slot or 2D effect, gives `lightSurface(...)`, `lightToon(...)`, `toLinear` / `fromLinear` and app's lights, so 2D layer and 3D model light same way.

### Post passes and depth of field

> **Preview**: .NET packages 11.0.1-pre10, on Windows, Linux, Mac, iPhone and in browser. In development for Android and for Rust: on Android the scene draws without these effects.

`PostChain` on `SkiaModel3D` and `SkiaScene3D` runs 1 to 16 SkSL passes over finished 3D image, in order:

```csharp
scene.PostChain = new PostChain3D(
    new PostPass3D("edges", edgesSksl),
    new PostPass3D("horizontal", blurXSksl, Divisor: 2),
    new PostPass3D("vertical", blurYSksl, Divisor: 2),
    new PostPass3D("finish", scanSksl, Input: "edges"));

scene.DepthOfField = new DepthOfField(FocusDistance: 2.4f, FocusRange: .4f);
```

- Each pass is SkSL `half4 post(float2 uv, half4 color)`. First pass reads scene; later passes read previous one through `dui_previous`, and `Input` names an earlier pass to read through `dui_input`. Passes can also read scene depth and world position.
- `Divisor` 1, 2 or 4 runs pass at lower resolution; last pass runs at full size.
- Final color includes built-in effects, before bloom and tone mapping. `null` turns chain off.
- `DepthOfField(FocusDistance, FocusRange = .36, Aperture = .087, MaxBlur = .035)`: focus distance and sharp range in scene units, aperture and maximum blur as fractions of image height. `null` turns it off. Sharp foreground over blurred background keeps hard edge.
- We have run it on desktop, in browser and in iOS simulator so far.

Watch sample [Atelier](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Shared/Samples/Atelier), with a [desktop](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/OpenTk/Samples/AtelierOpenTk) and a [browser](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Wasm/Samples/AtelierWeb) app, uses full 3D placement, attached animated parts, exploded inspection, depth of field and custom scan passes. Lacquer and brushed finishes are approximated; no physical refraction.

## More materials, loading and animation (preview)

> [!NOTE]
> **Preview**: .NET packages 11.0.1-pre10. In development for Rust. Rust names first, .NET names where the .NET side has them.

### Materials

- **Glossy top coat**: `set_material_clearcoat(name, Some((strength, roughness)))` (Rust), `SetMaterialClearcoat` (.NET). Values 0..1, strength 0 = off, `None` restores the glTF values. Reads `KHR_materials_clearcoat` factors, no clearcoat maps.
- **Brushed metal**: anisotropy strength and rotation (radians), `SetMaterialAnisotropy` in .NET. No maps.
- **Glass**: `set_material_transmission(material, Some((amount, ior, thickness)))`, `SetMaterialTransmission` in .NET; reads `KHR_materials_transmission`, `KHR_materials_ior` and volume thickness. It refracts what is behind on screen, rough glass blurs it; glass seen through glass is not modeled. OpenGL, WebGL2, Vulkan and Metal.
- **Vertex colors**: glTF `COLOR_0` multiplies the base color. Custom SkSL color slots ignore it. OpenGL and WebGL2; in .NET also Vulkan on Android and Metal on iPhone.
- **Product finishes**: glTF `KHR_materials_variants`: Rust `GltfAsset3D::variant_names` and `resolve_variant`; .NET `SkiaModel3D.VariantNames`, a constructor taking the variant name, and `SkiaScene3D.Model` overloads with a variant.
- **Texture placement**: `KHR_texture_transform` per PBR map, Rust and .NET. Maps on different UV sets: OpenGL and WebGL2; in .NET also Vulkan on Android and Metal on iPhone.
- **Studio lights in reflections**: `EnvironmentImage::from_hdr_with_panels(bytes, max_width, &[StudioPanel { center, size, roll, feather, radiance }])` paints softboxes into the HDR before filtering, so they light the scene and show in reflections.

### Shapes

- `Mesh3D::lathe_smooth(..)` / `Mesh3D.LatheSmooth`: turned shapes with smooth bands (lenses, crystals), brushed reflections run all the way around; `lathe(..)` keeps sharp corners.

### Loading

- **Files next to the model**: `GltfAsset3D::resolve(document_bytes, |uri| -> Option<&[u8]>)` hands over external buffers and images by exact URI from data you bundled or preloaded; no file or network access of its own. A missing or short file is an error naming the URI. Reuse one decoded asset with `SkiaModel3D::from_asset(&asset)` and `SkiaScene3D::new().model_asset("part", &asset)`.
- **Sparse accessors** are read.

### Smaller downloads

Models exported with compression load as they are, so a scene comes down faster.

Compressed shapes and animations (meshopt) come with Add3D, about 10 KB of extra download. Rust apps and .NET phone and desktop apps have them with nothing to add; a .NET browser app adds one line to its project file, shown below. The KTX2 package turns that line on for you.

Compressed textures (KTX2 / Basis) are optional, so only apps that use them carry them. They add about 0.5 MB to the download on Windows, Android and the browser.

# [.NET](#tab/net)

```xml
<!-- browser apps: compressed shapes and animations -->
<Add3DEnableWorld>true</Add3DEnableWorld>

<!-- optional: compressed textures -->
<PackageReference Include="DrawnUi.Add3d.Ktx2" Version="11.0.1-pre10" />
```

# [Rust](#tab/rust)

```toml
drawnui-add3d = { version = "...", features = ["ktx2"] }
```

---

There is no code to write, and the step is the same on every head. Use the same version as Add3D: browser and Apple builds check it and stop with a message that names both versions. Without the package, a model that needs KTX2 stops with "This model's pictures are KTX2. Add the NuGet package DrawnUi.Add3d.Ktx2.", and a model that also carries JPEG or PNG textures loads with those.

KTX2 reads 2D ETC1S and UASTC LDR textures with sides in multiples of 4, up to 8192. Textures are expanded to RGBA8 when they load, so KTX2 makes the download smaller, while GPU memory stays the same. Draco-compressed models are not supported: export with meshopt instead.

### Animation

- **Curved keyframes**: glTF `CUBICSPLINE` for translation, rotation and scale.
- **Shape blends (morph targets)**: resting weights are applied on load; animated weights play on the GPU, up to 8 targets per mesh, before skinning. In .NET they also play on Vulkan on Android and Metal on iPhone.
- **Freeze a moment**: `pose_at(clip, seconds)` on a model, `pose_at(object, clip, seconds)` on a scene: the main clip holds that time while other layers keep playing. `SkiaScene3D.PoseAt` in .NET.

### Fewer draws

- `Model3D::batch_static(|name| bool)` merges chosen opaque parts that share a material, parent and channels into one mesh. The first part's name and pivot stay; absorbed names are gone, so leave out parts that need picking, overrides by name or motion. Parts whose blended shape offsets are all zero batch too.

## Performance

- A model that is still (no animation, no drag, no auto-rotate) asks for no frames. A layer off screen stops its animations.
- A model near the screen is rendered ahead while the frame has time left, so it shows at once when it scrolls in.
- Cache the cards around a resting model as usual. Do not cache a control that changes every frame, such as an animated model.
- Size the control to the design: the cost grows with its pixels.
- In web apps, embed only the models of the first screen and load the rest from URLs.
- The 3D GPU memory of a window is freed when the window closes.

## Tips

- Tell people how to use a viewer, under it: "Drag to turn · pinch or Ctrl+scroll to zoom · double-tap to reset".
- Use production-quality glTF models (realistic or well-made stylized), keep each file small (textures at the size they show, unused animations removed), and keep a license file next to them.
