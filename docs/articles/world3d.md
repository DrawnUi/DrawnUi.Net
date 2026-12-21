---
description: "World3D for DrawnUI (alpha): whole 3D worlds inside a DrawnUI screen, with weather, time of day, reflections and lamps, in Rust and .NET."
---

# World3D (alpha)

> [!NOTE]
> World3D is in alpha and not in a released package yet. Names can still change. For a single model or 3D characters on a 2D field, see [3D](add3d.md).

Open [3D cars](https://3dcars.drawnui.net/) and add `?weather=rain&time=night` to the address. You get a coast road at night in the rain. Street lamps glow, the wet asphalt reflects the headlights, and passing cars blur a little as they go by. That whole scene is one World3D inside an ordinary DrawnUI screen, so anything you put on top of it is plain DrawnUI.

That is what World3D is for. The 3D add-on shows one model or a few characters. World3D draws a place you move through: a road, an island, a harbour.

## One engine, two languages

World3D is written in Rust. Rust apps use it directly as `World3D` from `drawnui-add3d`. .NET apps get the same engine through the `SkiaWorld3D` control, which you put on a page like any other control. Settings carry the same names in both, so a sample in one language reads fine in the other.

Fog shows it well. Real fog has depth: it hangs low, thins out higher up, and drifts with the wind. One line turns it on:

# [.NET](#tab/net)

```csharp
world.SetVolumetricFog(new VolumetricFog3D(Density: .036f, Distance: 135));
```

# [Rust](#tab/rust)

```rust
world.volumetric_fog = Some(VolumetricFog3D { density: 0.036, distance: 135., ..Default::default() });
```

---

Rain, lamps, reflections and the rest work the same way. You switch them on and give a few numbers, and the engine does the drawing.

## Parts that move together

A boat is made of a hull, a deck, a mast. Hang the parts on one of them, and moving the hull moves the whole boat. Hiding it hides them all.

# [.NET](#tab/net)

```csharp
world.SetParent(deck, hull);
world.SetParent(deck, null); // detach again
```

# [Rust](#tab/rust)

```rust
world.set_parent(deck, Some(hull));
world.set_parent(deck, None); // detach again
```

---

Each part keeps its own position relative to its parent. The parent has to be added to the world before its parts.

## How far to draw

A big world needs a limit. Past some distance there is nothing worth drawing, and the phone still pays for it. Set that distance yourself and hide the edge with fog:

# [.NET](#tab/net)

```csharp
var view = new SkiaWorld3D { VisibilityDistance = 250f };
view.VisibilityDistance = null; // later: back to the camera's own range
```

# [Rust](#tab/rust)

```rust
world.visibility_distance = Some(250.0);
world.visibility_distance = None; // later: back to the camera's own range
```

---

The camera keeps its own far setting, and the shorter of the two wins.

## Steady on any screen

A detailed world can be too much for a phone at full resolution. World3D can lower the resolution of the 3D picture, only as much as needed, to keep the motion steady. Your DrawnUI controls on top stay sharp. It aims at half the screen's refresh rate: 30 frames per second on a 60 Hz screen, 60 on a 120 Hz one.

# [.NET](#tab/net)

```csharp
var view = new SkiaWorld3D { AdaptiveResolution = true };
```

# [Rust](#tab/rust)

```rust
world.set_quality(Quality3D::default());   // Quality3D::Full keeps full resolution
```

---

In .NET, `MinimumScale` and `MaximumScale` (0.55 and 1 by default) set how far it may go, and `CurrentScale` tells you where it is now. Apps that draw World3D themselves call `world.SampleResolution(refreshHz, frameMilliseconds, minimum, maximum)` once per frame and scale their render size by the result, once: `MathF.Round(dimension * scale, MidpointRounding.AwayFromZero)`, the same rounding the control and Rust use.

Big tablets and 4K monitors have many more pixels than a phone, and drawing all of them costs the same GPU time whether anyone notices or not. You can tell World3D how sharp the picture needs to be and how many pixels it may draw at most. It then starts at the right size for that screen, before the first frame:

# [.NET](#tab/net)

```csharp
view.AdaptiveResolution = true;
view.MinimumScale = .25f;
view.MaximumScale = 1f;
view.Density = new Density3D(1.65f, 1_300_000); // pixels per point, pixel budget
```

# [Rust](#tab/rust)

```rust
use drawnui_add3d::world::Density3D;
let r = &mut world.resolution;
r.minimum = 0.25;
r.maximum = 1.0;
r.density = Some(Density3D { pixels_per_point: 1.65, pixel_budget: 1_300_000 });
```

---

These numbers are an example, not a recommendation; pick yours for your scene. Setting it to `null` / `None` turns it off.

### A quality slider players understand

Our samples give players one range slider, Min and Max, and nothing else:

- Min at 100% means full resolution, adaptive off. Max follows it to 100%.
- Min below Max lets the picture adapt between the two.
- Min equal to Max below 100% holds a fixed resolution, for example 70%.
- Dragging one end past the other moves the other end along.
- Each quality preset remembers its own range.

The slider is your app's UI: the library doesn't keep these values in sync for you. When it means "full resolution", make sure the engine really draws at full size. In .NET set `AdaptiveResolution = false` and keep the global `RenderScale` at 1. In Rust clear the frame-time target and set the scale back to 1.

## Where it runs

In the browser it runs on WebGL2, with Rust, Blazor or DrawnUi.Web. On Windows it runs on OpenGL, in WPF, OpenTK, MAUI and Rust apps. Android uses Vulkan and Apple uses Metal. We have checked it in Chrome, on Windows PCs, on a real Android phone, on a Mac, and on a real iPhone.

On Android, World3D needs a Vulkan canvas (`UseVulkan = true`). Plan a 2D screen for phones that don't have one.

## Before it ships

World3D is still moving fast, and the full API lives in the `drawnui-3d` skill for now. If you want to build something with it, start from the 3D cars sample. Ask us when the package lands.
