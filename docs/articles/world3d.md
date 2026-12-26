---
description: "World3D for DrawnUI (preview): whole 3D worlds inside a DrawnUI screen, with weather, time of day, reflections and lamps, in Rust and .NET."
---

# World3D (preview)

> [!NOTE]
> World3D is a preview: .NET apps get it in version 11.0.1-pre10 of the 3D packages, for Rust it is in development. Names can still change. For a single model or 3D characters on a 2D field, see [3D](add3d.md).

Open [3D cars](https://3dcars.drawnui.net/) and add `?weather=rain&time=night` to the address. You get a coast road at night in the rain. Street lamps glow, the wet asphalt reflects the headlights, and passing cars blur a little as they go by. That whole scene is one World3D inside an ordinary DrawnUI screen, so anything you put on top of it is plain DrawnUI.

That is what World3D is for. The 3D add-on shows one model or a few characters. World3D draws a place you move through: a road, an island, a harbour.

## One engine, two languages

World3D is written in Rust. Rust apps will use it directly as `World3D` from `drawnui-add3d`. .NET apps get the same engine through the `SkiaWorld3D` control, which you put on a page like any other control. Settings carry the same names in both, so a sample in one language reads fine in the other.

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

## Light up a material

Navigation lights, screens and neon signs shine by themselves. Give their material a color and a strength, and it glows even in the dark. Every copy that shares the material lights up together.

# [.NET](#tab/net)

```csharp
world.SetEmissive(lamp, new Vector3(1f, .6f, .2f), strength: 5f);
world.SetEmissive(lamp, Vector3.One, strength: 0f); // off
```

# [Rust](#tab/rust)

```rust
let lamp = world.material_mut(material_id);
lamp.set_emissive(Vec3::new(1., 0.6, 0.2), 5.)?;
lamp.set_emissive(Vec3::ONE, 0.)?; // off
```

---

An emissive map picks which parts of the surface glow. A glowing material does not light what is around it: add bloom for a halo and a lamp for light.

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

### Min and Max resolution controls

Use one range slider for scene resolution. Keep HUD at native resolution. Apply edits immediately and preserve other preset settings. Your app synchronizes controls and renderer settings. World3D does not move sliders for you.

| Player action | What your app does |
| --- | --- |
| Set Min to 100% or switch Adaptive off | Remember last adaptive range for this preset. Set both bounds to 100% and render at native resolution. |
| Lower Min from 100% | Leave Max at 100%. Resume adaptation as soon as Min falls below Max. |
| Drag either bound past its partner | Last edit wins. Move opposite bound to match and clamp current scale immediately. |
| Set both bounds to 70% | Show **Fixed 70%**. Equal bounds below 100% pin scene scale. Only 100/100 means native **Off**. |
| Reopen range | Resume previous Auto or manual FPS target. |

An Adaptive toggle is optional. If provided, switching it on restores last non-pinned range for current preset, falling back to preset adaptive defaults. Ultra starts at 100/100. Lower Min to unlock it. Keep current bounds, last non-pinned range and FPS choice separately for each preset.

Use `Density3D` only when Min is below Max.

# [.NET](#tab/net)

For native **Off**, set `AdaptiveResolution = false` and global `RenderScale = 1`. Set both sliders to 100% yourself. Disabling adaptive resolution bypasses `MinimumScale` and `MaximumScale`. For **Fixed 70%**, keep `AdaptiveResolution = true`, set both bounds to `0.70f` and clear `Density`. Restore preset density when range opens again.

# [Rust](#tab/rust)

For native **Off**, set `world.resolution.target_ms = None` and `world.resolution.scale = 1.0`. Clearing target alone freezes current scale, which may still be below native resolution.

---

## More for your world

Smaller pieces, each useful by itself. Pick what your scene needs.

### Groups without a model

Sometimes you want a handle and nothing to draw: a turret that turns, a flock that flies together. A group is an empty point in the world. Hang objects on it, then move, turn or hide the group.

# [.NET](#tab/net)

```csharp
var flock = world.AddGroup();
world.SetParent(bird, flock);
world.SetVisible(flock, false); // hides every bird
```

# [Rust](#tab/rust)

```rust
let flock = world.group(None, Mat4::IDENTITY);
world.set_parent(bird, Some(flock));
```

---

### Trails and tire marks

A ribbon is a strip that follows a path: skid marks behind a car, a wake behind a boat, a trail behind a spell. Each frame you hand it the points from tail to head, and it draws a smooth strip that gets wider toward the head.

# [.NET](#tab/net)

```csharp
var marks = world.AddRibbon(capacity: 64, linearRgb: new Vector3(.05f, .05f, .05f));
world.UpdateRibbon(marks, points, normal: Vector3.UnitY, tailWidth: .1f, headWidth: .3f);
```

# [Rust](#tab/rust)

```rust
let mut strip = world.ribbon(64);
world.add(None, strip.mesh(), material, Mat4::IDENTITY);
// each frame
strip.update(&mut world, &points, Vec3::Y, [0.1, 0.3]);
```

---

For marks on the ground, pass the ground's normal. For a line that always faces the camera, pass the direction from the target to the eye.

### Local light and reflections

Inside a garage or under a bridge the light is different from the open sky. A local zone gives a box of the world its own ground and sky light, fading at the edges, and can add a bright strip that shows in reflections, like a row of ceiling lamps on a car's paint.

It draws on Windows, on Linux and in browser. Support for Android, iPhone and Mac Catalyst is in development: there the scene draws without the zone, with its usual sky light.

# [.NET](#tab/net)

```csharp
world.SetLocalEnvironment(new LocalEnvironment3D(center, halfSize, fade, ground, sky,
    Strip0: new ReflectedStrip3D(stripCenter, halfU, halfV, radiance), Strip1: null));
world.SetLocalEnvironment(null); // back to the open sky
```

# [Rust](#tab/rust)

```rust
let mut zone = LocalEnvironment::new(center, half_size, fade, ground, sky)?;
zone.set_strip(0, Some(ReflectedStrip::new(strip_center, half_u, half_v, radiance)?))?;
world.set_local_environment(Some(zone));
world.set_local_environment(None); // back to the open sky
```

---

### Outline the selected part

Show what the player picked: an outline around a whole object or around one of its parts.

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

### Stickers and custom surfaces

Numbers on a race car, a logo on a crate, wear on old paint. A material hook is a short piece of shader code that runs on one material: a decal function places an image on the model's surface, a surface function changes its color or normal. Feed it your own values as uniforms.

# [.NET](#tab/net)

```csharp
world.SetMap(paint, World3DGl.Map.Decal, numberTexture);
world.SetMaterialHooks(paint, """
    #define MATERIAL_DECAL
    vec4 materialDecal(vec2 uv, vec4 filtered) { return filtered * uFade; }
    """);
world.SetUniform(paint, "uFade", .8f);
```

---

Pass `null` to bring the standard shader back.

### Leaves and grass

Foliage is mostly flat cards with a leaf picture on them. Give the picture a mask, and the empty parts of the card disappear. Leaves stay full when seen from far away.

# [.NET](#tab/net)

```csharp
var leaves = Texture3D.DecodeWithAlpha(colorBytes, maskBytes); // mask red = opacity
world.SetSurface(leafMaterial, alphaCutoff: .39f);
```

# [Rust](#tab/rust)

```rust
let leaves = Texture::decode_with_alpha(color_jpg, mask_jpg, false)
    .ok_or("bad images")?
    .with_alpha_coverage(0.39);
```

---

### Scatter rocks and trees

Place trees, rocks or grass so they look natural: never too close together, never in a grid. Tell it where things may go, and the same seed gives the same layout every time, in .NET and in Rust alike.

# [.NET](#tab/net)

```csharp
var points = new Scatter2D(seed: 7, min, max, minSpacing: 2f)
    .Generate(attempts: 500, p => !IsOnRoad(p));
```

# [Rust](#tab/rust)

```rust
let points = Scatter2D::new(7, [-100., -50.], [100., 50.], 2.0)?
    .generate(500, |p| !is_on_road(p));
```

---

Each point carries its position and a few random values of its own, handy for size and rotation.

### Change weather while you drive

Clear sky turns to rain, day turns to night. The new look needs shaders the scene has not used yet, and building them takes time. Ask for the new look ahead: World3D gets it ready in the background while the current one keeps drawing, and you switch when it is there.

Put your change in one method and use it twice, first to prepare, then for real.

# [.NET](#tab/net)

```csharp
bool rainWanted;
PreparedState3D? rain;

void OnFrame(SkiaWorld3D view, float seconds)
{
    if (rainWanted && rain == null)
        rain = view.PrepareState(ApplyRain);

    if (rain == null || !view.IsStateReady(rain))
        return;

    ApplyRain(view.World!);
    rain.Dispose();
    rain = null;
    rainWanted = false;
}

void ApplyRain(World3DGl world)
{
    world.SetVolumetricFog(new VolumetricFog3D(Density: .018f, Distance: 60));
    world.SetEmissive(lamps, new Vector3(1f, .72f, .38f), strength: 2.2f);
}
```

`OnFrame` is the `Frame` callback of your `SkiaWorld3D`. Set `rainWanted` whenever you like.

# [Rust](#tab/rust)

```rust
// when the player asks for rain
self.rain = Some(world.prepare_state(apply_rain));

// in each frame
if self.rain.as_ref().is_some_and(|state| world.is_state_ready(state)) {
    apply_rain(world);
    self.rain = None;
}
```

---

The first call changes only a copy, so the picture on screen stays as it is. It works the same for time of day or another quality level. The method can change lights, fog, effects, materials and what is visible. Add new objects, pictures and particles before it.

In .NET, some settings live on the control itself, such as `DisabledFeatures` or `Smaa`. Inside the method set them on `world`, and when the look is ready set them on the control.

Same code works on every platform. Vulkan, Metal and most OpenGL drivers and browsers build shaders in the background. An OpenGL driver that cannot do this builds them one per frame, and a big one can hold a frame. If your app has a loading screen, prepare the looks you know you will need there.

There is one more switch, off by default: `SpecializedShaders = true` on the control, `world.specialized_shaders = true` in Rust. World3D then makes a smaller shader for each material while the scene draws. The picture stays the same, and each frame costs the GPU a little less.

## Mistakes and weak devices

In .NET, a mistake in your own code stops right away with a message that names it: a camera with a field of view or near and far planes that cannot work, a camera looking straight up or down, a transform that is not a number, an error inside your Build or Frame callback, an empty scene. You find these while you build the app.

A device that cannot draw the scene, because of its driver, its GPU memory or a shader it cannot build, is handled for you. World3D writes one line to `Super.Log`, leaves its own area empty, and the rest of the screen keeps working. It tries again when the canvas gets a new GPU context. `WarmUpAsync` reports such a failure through its task, so you can choose what to show.

A new GPU context always means a new world, on every platform: your `Build` callback runs again and makes the scene from the start. Keep game state, such as score and positions, outside of `Build`.

If the page needs something in that place, put a picture under the 3D control: it shows wherever the scene does not.

## Where it runs

In the browser it runs on WebGL2, with Rust, Blazor or DrawnUi.Web. On Windows it runs on OpenGL, in WPF, OpenTK, MAUI and Rust apps. Android uses Vulkan, or OpenGL ES where Vulkan is not available, and Apple uses Metal. We have checked it in Chrome, on Windows PCs, on a real Android phone with Vulkan and with OpenGL ES, on a Mac, and on a real iPhone.

On Android the choice between Vulkan and OpenGL ES is made for you, also when it has to change while your app runs.

## Getting it

In .NET, World3D is part of the 3D package for your app, listed on the [3D](add3d.md#install) page. Install preview version 11.0.1-pre10, for example for MAUI:

```bash
dotnet add package DrawnUi.Maui.Add3d --version 11.0.1-pre10
```

A browser app also needs `<Add3DEnableWorld>true</Add3DEnableWorld>` in its project file.

For a whole scene to read, open [Isles](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Shared/Samples/Isles), a boat ride between tropical islands, with its [Blazor app](https://github.com/DrawnUi/DrawnUi.Net/tree/main/src/Blazor/Samples/IslesBlazor).

For Rust, World3D comes with a later release of `drawnui-add3d`. [3D cars](https://3dcars.drawnui.net/) shows it in your browser today.
