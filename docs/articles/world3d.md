---
description: "World3D in DrawnUI (alpha): whole 3D worlds with sky, sun, shadows, fog, rain, reflections, lamps, particles and motion blur inside a DrawnUI screen, in Rust and .NET (SkiaWorld3D, World3DGl)."
---

# World3D (alpha)

> [!NOTE]
> World3D is in **alpha**: APIs may still change, and it is not in a released package yet. Single models and 3D layers ([3D](add3d.md)) are separate and stay as documented there.

World3D draws a whole 3D world (land, sea, sky, weather, cars, boats) inside a DrawnUI screen. Same engine in Rust and .NET:

- **Rust**: `World3D` in `drawnui-add3d`.
- **.NET**: `SkiaWorld3D` control (`DrawnUi.Add3d`), or `World3DGl` for apps that host the renderer themselves. Both drive the Rust engine through a native (or WebAssembly) bridge that must match the managed package.

## Where it runs

| Host | GPU | Status |
|------|-----|--------|
| Browser: Rust web, Blazor, DrawnUi.Web | WebGL2 | tested in Chrome |
| Windows: Rust, WPF, OpenTK, MAUI Windows | OpenGL (ANGLE ES3) | WPF and OpenTK tested on x64; MAUI Windows builds; ARM64 packaged |
| Android: Rust, MAUI | Vulkan | tested on a real phone |
| Apple: Rust, MAUI iOS / Mac Catalyst, standalone Mac | Metal | tested on Mac and iPhone simulator |

On Android, World3D needs a Vulkan canvas (`UseVulkan = true`). If the canvas runs on OpenGL instead, the control draws nothing, logs it once, and `WarmUpAsync` throws `PlatformNotSupportedException`: give such devices a 2D screen.

## Packages

- **Browser** (.NET 10): in the app project set `<Add3DEnableWorld>true</Add3DEnableWorld>` and install the `wasm-tools` workload. The package brings the native archive and WebGL2 flags. Apps using only models and 3D layers need nothing.
- **Windows, Android, Apple**: the WPF, OpenTK and MAUI packages carry the matching native bridge when packed with it.
- **Standalone Mac** (`DrawnUi.Net.World3D.Metal`, net10.0 / osx-arm64, preview): draws offscreen with Metal, your host presents the image. It has no `SkiaWorld3D` control; do not combine it with the OpenTK 3D add-on in one app.

## Light, sky and air

- **Sky**: `SetEnvironmentHdr` (.NET) loads a 2:1 HDR sky with matching reflections.
- **Atmosphere**: `world.atmosphere = Some(Atmosphere { .. })` (Rust): haze thickening near the ground, colored by the sun, light shafts through gaps. `None` keeps classic fog; strength 0 turns fog off indoors. Custom shaders get the same air with `//!include world/atmosphere.glsl` and `worldAtmosphere(rgb, eye, P, sun)`.
- **Volumetric fog**: real depth fog that drifts with wind and glows around lamps. Off by default.

# [.NET](#tab/net)

```csharp
world.SetVolumetricFog(new VolumetricFog3D(
    Density: .036f, BaseHeight: .42f, HeightFalloff: .39f,
    Start: 6, Distance: 135, Steps: 16, Divisor: 2,
    Offset: new Vector3(0, 0, -distanceTravelled)));
```

# [Rust](#tab/rust)

```rust
world.volumetric_fog = Some(VolumetricFog3D {
    density: 0.036, base_height: 0.42, height_falloff: 0.39,
    start: 6., distance: 135., steps: 16, divisor: 2,
    offset: Vec3::new(0., 0., -distance_travelled),
    ..Default::default()
});
```

---

Volumetric fog adds to atmosphere: lower the atmosphere's density when using both. Bind simulation time (`SkiaWorld3D.SimulationTime`) so pause stops the drift. Perspective camera only.

## Lamps and glow

Up to 12 point lights on standard materials, plus glowing halos that face a direction and stay visible far away.

# [.NET](#tab/net)

```csharp
world.SetPointLights([new PointLight3D(position, linearRgb, intensity, radius)]);
var glow = world.AddGlow(localPosition, new Glow3D(color), parent);
world.SetGlowTints(first, tints); // Vector4(linearRgb, intensity), 0 hides
```

# [Rust](#tab/rust)

```rust
world.set_point_lights(&[PointLight3D { position, color, intensity, radius }]);
let glow = world.add_glow(parent, local_position, Glow3D { color, intensity, size, ..Default::default() });
```

---

`[]` clears the lights. Glows light no surfaces; they are what the eye sees.

## Weather

- **Rain**: `add_rain(center, Rain3D::default())` / `AddRain(center, new Rain3D())`, create once, then `set_rain_state` / `SetRainState(handle, center, seconds, intensity, scroll, speed)` every frame. Intensity 0 hides it. Wind, streak length, area, up to 16384 drops, splashes and ripples (`RippleRadius` 0 turns them off). Drops land on one flat level at `center.Y`.
- **Wet surfaces**: `Material3D::set_wetness` darkens and polishes a material.

## Reflections

- **Screen reflections** with `screen_normal_strength` for bumpy surfaces.
- **Mirror floors**: `PlanarReflection::new(y, divisor)` with `include(root)` for the opaque objects shown in it; `planar_receiver` on the materials that show it. Wetness, bumps and blur apply. The sea keeps its own mirror.
- **Reflection probes** for local reflections; a live probe fills in over a few frames, then rests.

- **Local reflection zone**: `World3D::set_local_environment(Some(LocalEnvironment::new(center, half_size, fade, ground, sky)))` with up to 2 glowing strips (`set_strip(0 | 1, Some(ReflectedStrip::new(center, half_u, half_v, radiance)))`) for a garage, tunnel or room. Built-in materials reflect it by their reflectivity. Strips are not blocked by objects.
- **Probe details**: `ReflectionProbe::new(center, radius, resolution, faces_per_frame)` (resolution 16 to 512, 1 to 6 faces per frame), include or exclude subtrees, `invalidate()`; `Material3D::set_probe_strength`. Captures included opaque objects from one point, so parallax is approximate.

## Custom surface code

Standard materials take two optional hooks, written in GLSL for the World3D standard shader:

- `MATERIAL_DECAL`: bind `decalMap` and return `vec4 materialDecal(vec2 uv, vec4 filtered)` (straight linear RGB, coverage in alpha) for numbers, stripes and logos that stay sharp up close.
- `MATERIAL_SURFACE`: `materialSurface(P, UV, A, D, diffuse.rgb, n, coatNormal)` runs after normal mapping, before lighting, and can change base color and normals.

## Finishing the picture

# [.NET](#tab/net)

```csharp
world.SetPostProcessing(new PostProcessing3D(Bloom: .23f, Saturation: 1.1f));
```

# [Rust](#tab/rust)

```rust
world.post_processing = Some(PostProcessing3D { bloom: 0.23, saturation: 1.1, ..Default::default() });
```

---

- Glow around bright spots, exposure in stops, contrast, saturation, color balance. `null` / `None` or neutral values skip it.
- **Depth of field**: `BlurPixels` up to 16, `FocusDistance`, `FocusRange` in world units. Best left off by default on weak GPUs.
- **Motion blur on moving objects**: `SetObjectMotion(index, true)` / `set_object_motion(root, true)` and a shutter time (`SetShutter(seconds)`); 0 turns it off. Call `ResetMotionHistory()` / `reset_motion_history()` on camera cuts, scene swaps and teleports. Standard surfaces only: see-through, sprite and custom-vertex parts keep the scene's motion pass.

These are separate from the post passes of single models and 3D layers.

## Particles

`AddParticles(origin, settings, parent)` / `add_particles(parent, origin, ParticleSystem3D { .. })`: up to 16384 per emitter, seeded, with speed, spread, gravity, lifetime, size and color, drawn in one go on the GPU. Drive them with `SetParticleState` / `set_particle_state(handle, position, seconds, opacity)`. They move with their parent; no sorting, collisions or trails.

## Many objects, far away

- **Scatter**: `Scatter2D::new(seed, min, max, min_spacing)?.generate(attempts, filter)` spreads trees, rocks and grass, same seed = same layout; `ScatterPoint::random(channel)` gives each point a stable random value.
- **Cutout textures**: `Texture::decode_with_alpha(color, mask, repeat)` / `Texture3D.DecodeWithAlpha` takes transparency from a mask image; `with_alpha_coverage(cutoff)` keeps leaves and grass whole from far away.
- **Simpler models far away**: `SetDistantLod(index, template, near, far)` / `set_distant_lod`. Add both nodes, hide the template (`SetVisible(template, false)`), same local origin. From `far` on the object draws the template, until it comes back under `near`. `ClearDistantLod(index)` restores it.
- **Draw distance**: stop drawing beyond a distance.

# [.NET](#tab/net)

```csharp
// Hosted control
var view = new SkiaWorld3D { VisibilityDistance = 250f };
view.VisibilityDistance = null; // Later, restore camera range

// Direct renderer (existing World3DGl world, render thread)
world.VisibilityDistance = 250f;
world.VisibilityDistance = null; // Later, restore camera range
```

# [Rust](#tab/rust)

```rust
world.visibility_distance = Some(250.0);
world.visibility_distance = None; // Later, restore camera range
```

---

Both .NET properties are `float?`, default `null`; use the control's property when hosted. Camera `Far` itself stays as set and the lower value wins: `Far` 500 with a 250 limit draws to 250, reset draws to 500 again; `Far` 150 stays 150. Rust `render_camera()` returns the camera in effect. Mirrors and depth effects follow the limit; shadows and probes keep their own ranges. Hide the edge your way: fog, atmosphere, simpler far models. 250 is an example value.

## Start without hitches

Prepare the scene's shaders while a splash shows, before the first frame:

# [.NET](#tab/net)

```csharp
await view.WarmUpAsync(progress, cancellationToken); // IProgress<WorldShaderWarmup>
```

# [Rust](#tab/rust)

```rust
world.warm_up_shaders();       // before mounting
let status = world.shader_warmup();
```

---

- Keep the 3D view on screen and drawing under the splash, then wait for one finished frame before showing it.
- Browsers that support parallel shader compile build in the background; others build one at a time.
- It covers the scene's shaders and enabled effects, not textures or 2D drawing. Model and 3D-layer shaders are prepared separately.
- Check after start that the first tap builds no new shaders.
- Apps hosting the renderer themselves use `World3DGl.PollShaderWarmup(...)`.

## Samples

- **3D cars** (Rust, web): [3dcars.drawnui.net](https://3dcars.drawnui.net/), with `?weather=dry|wet|rain|snow` and `?time=midday|sundown|night|midnight|sunrise|local`.
