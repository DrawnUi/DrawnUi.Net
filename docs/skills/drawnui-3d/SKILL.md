---
name: drawnui-3d
description: Load before changing Add3D rendering, SkiaWorld3D, shared GPU backends or platform support. Real 3D inside a DrawnUI screen with the 3D add-on — SkiaModel3D (one glTF / GLB model with its skeleton animations, a model viewer that turns, zooms and resets) and SkiaScene3D (many 3D characters, "mobs", on a 2D game field, drawn in one pass), shapes made in code, images and colors on materials, the Lit / Toon / Flat looks with an outline, loading from the app or a URL, how a model behaves inside a scroll (drag lock, wheel and pinch zoom, double tap), rendering ahead and performance numbers, and what assets to use. Load before adding 3D, a model viewer, glTF / add3d models or 3D mobs to any DrawnUI app.
version: 1.0.0
tags: [drawnui, 3d, gltf, dotnet, react, rust]
---
<!-- Copy of skills/drawnui-3d in https://github.com/DrawnUi/DrawnUi.Skills: edit it there, this file is overwritten. -->


# DrawnUI 3D

## World3D effect switches (local Alpha)

Use `world.set_disabled_features(WorldFeatures3D::PROBES | WorldFeatures3D::BLOOM)` or `view.DisabledFeatures = WorldFeatures3D.Probes | WorldFeatures3D.Bloom;` on SkiaWorld3D or direct World3DGl (render thread). Set before warm-up. ALL/All disables listed additions only. NONE/None restores authored settings. Match bridge export `dui_world_disabled_features_v1`. SSR owns selective planar composition. Exclude `SEA_MIRROR` / `SeaMirror` during occlusion. Keeps configured mirror target resident, skips capture and sampling. Set `mirror_y` / `MirrorY`, mark opaque subjects via `reflected` / `SetReflected`, check `reflection_batches` / `MirrorBatches`. Historical 262143 preserves mirror. All 524287 includes it. Shadows, camera blur, MSAA, resolution, app simulation and custom shaders stay independent. SMAA bit is preview-only. See WORLD3D.md or dev/World3D-native.md for full list.

Works with: DrawnUI for Rust 1.8.4 with `drawnui-add3d` 1.0.1, DrawnUI for .NET 1.11.0.8 (`DrawnUi.*.Add3d`), DrawnUi.React 1.4.2 with `drawnui-react-add3d` 1.0.2. SkSL shader slots: .NET 11.0.1-pre10, then the next 3D releases for Rust and React.

The 3D add-on draws real 3D (depth buffer, textures, a light, skeletal animation) through the GPU
context Skia already uses, into a texture the control then shows like an image. Everything around it
(layout, caching of the cards around it, gestures, text, buttons) works as for any DrawnUI control.

Load `drawnui` for engine semantics and the skill of your engine (`drawnui-rust`, `drawnui-react`, ...) for its build.

### Visibility distance (Add3D Alpha, development only)

Use `world.visibility_distance = Some(300.0)` in Rust or `view.VisibilityDistance = 300f` on C# `SkiaWorld3D` (direct renderer `World3DGl.VisibilityDistance`). Restore with `None` or `null`. Match .NET and native or WASM bridge versions (`dui_world_visibility_v1`). Control overrides direct renderer while set. Unchanged visibility adds no interop. Apps choose distances per mode and device. Example values are not library defaults.

Units measure camera depth along view direction. Use finite positive values above near. Effective far is smaller of cap and camera far. Rust `world.render_camera()` exposes projection settings without mutating configured camera. Main projection, depth reconstruction and sea mirror culling follow this limit. Oblique mirror rejects cullable objects wholly beyond range, so crossing meshes and uncullable backdrops may still draw. Shadows and local probes retain independent ranges. Tune distant fades and sky in app. Check both main and reflected scenery on camera cuts.

## Before changing 3D rendering

- Trace each target from Skia's active GPU backend through Add3D dispatch to actual draw calls. Check support per control and render pass. Platform table below covers SkiaModel3D and SkiaScene3D. New controls do not inherit backend support automatically.
- Keep gameplay, assets and scene setup in apps. Extend shared Add3D materials, draw commands and render passes for reusable features. Route new controls through existing backend dispatch. If current abstractions cannot express requested feature, extend them before adding platform code. Never build parallel renderers for samples, even inside Add3D.
- Preserve host backend selection and reuse Skia's GPU context or device and queue. On Android, forcing OpenGL ES also switches Skia 2D for that window.
- Never silently force OpenGL or any other backend.
- **SkSL only for shader logic.** Write material and effect math once in shared SkSL, including sample effects. Never handwrite GLSL effects or fork shader logic by backend or host language. Let Add3D generate GLSL, SPIR-V and MSL for supported targets.
- Keep handwritten GLSL adapters limited to required stage declarations, resource bindings, sampling, derivatives and hook calls. For snow, pass sampled grain, base red, coverage and blend into SkSL. Keep thresholds, tint, clamping and blending in SkSL.
- If translation or host bindings cannot express an effect, extend shared translator or expose shared material through Rust and matching C# bindings, or report gap. Never bypass it with backend-specific shading. Compile shared kernels as SkSL, validate translated stages, regenerate affected shader packs and check rendered frames on each claimed backend.
- Verify full scene on each claimed backend with runtime backend logs and rendered frames. Check resize, resource cleanup and frame timings at matched quality. Record untested or unsupported paths explicitly. Shader translation and pipeline creation alone cannot establish rendering support.

## Rust SkiaScene3D assembly and directional finishes (development only)

Use `SkiaScene3D::new().camera(camera)` for perspective with Y up. Register each part with `model` or `model_from`. After mounting use `add_xyz("strap","links",[0.;3])` and `set_transform(name, position, xyz_degrees, scale)`. These preserve model origins. Use `attach("strap","watch",Some("lug"))` to interpret local transform relative to animated lug, or None for parent origin. Both objects must be spatial. Cycles and unknown nodes return false. Children inherit visibility. Detaching, removing parent or replacing parent preserves child world pose. `set_node_pose(object,node,position,degrees)` overrides animation channels. None restores authored values. Use ordinary add and set_position for 2D field objects. See Atelier example.

Rust Lit materials support scalar `set_material_anisotropy` with strength 0..1 and rotation in radians. Pass object name before material name in scene view. Use None to restore imported value. Clear coat uses same scene argument order. No direction texture support. Metal and .NET parity pending. Inspect reflections under HDR lighting. Translation tests alone do not establish device support.

## Rust thin glass and smooth lathes (local add3d-vulkan development)
- Windows OpenGL first. SkiaModel3D uses set_material_transmission(material, Some((amount, ior, thickness))). SkiaScene3D adds object name before material. None restores asset defaults. Use amount 0..1, IOR >= 1, thickness in world units >= 0. Example Atelier crystal uses (1., 1.77, 0.042).
- Scalar glTF KHR_materials_transmission, KHR_materials_ior and KHR_materials_volume thickness. Samples resolved scene color with refraction offset and roughness mip levels. Screen-space approximation, no offscreen geometry or multilayer volume simulation. Draws on OpenGL, WebGL2, Vulkan (Android) and Metal (iOS, macOS), the same look. Costs a frame copy and mip generation only while a glass surface is on screen; scenes without glass pay nothing.
- Mesh3D::lathe_smooth(profile, segments) blends normals across profile bands for continuous surfaces like optical domes. Use lathe for machined corners. Both provide UV tangents for brushed reflections.

## Rust external glTF resources and cubic clips (local add3d-vulkan development)
- GltfAsset3D::resolve(document_bytes, |uri| ...) accepts exact URI matches returning Option<&[u8]> from bundled or preloaded resources. It is synchronous. No implicit filesystem or network access. Use explicit allowlists, including on web. Missing external files or short buffers return Err. Embedded data bypasses resolver.
- Reuse decoded asset via SkiaModel3D::from_asset(&asset) or SkiaScene3D::new().model_asset("part", &asset). Different resource maps for same JSON stay independent. See examples/atelier/watch.rs and strap.gltf.
- Translation, scale and quaternion rotation honor CUBICSPLINE key tangents scaled by interval. Quaternions normalize after interpolation. Sparse data for supported accessors goes through glTF reader. No morph support implied. Atelier uses sparse scale keys on Fit clip.

## Rust glTF vertex colors (local add3d-vulkan development)
- Windows GL and WebGL2 path uses COLOR_0, multiplying linear RGBA into base color. glTF RGB supplies alpha 1. Missing colors stay white. Atelier uses normalized RGBA bytes for darkened leather edges over CC0 grain texture.
- Colored primitives use individual draws. Location 7 is shared with instancing attributes. Do not assume instanced color support or Vulkan, Metal or C# parity.
- Sparse positions and sparse Fit animation output have regression coverage. External image decode errors from GltfAsset3D::resolve name failing URI.

## Rust EXT_meshopt_compression and KHR_meshopt_compression (local add3d-vulkan development)
- Add3D reuses meshopt-pure for buffer view decoding. Atelier ships packed.gltf + packed.bin (ATTRIBUTES and TRIANGLES) with separate leather.jpg resolved by GltfAsset3D. Native proof verified on Windows. Keep original strap.gltf/strap.bin for comparison. Regenerate from examples/atelier with python strap.py then cargo run --manifest-path packer/Cargo.toml -- .
- Fully compressed fallback buffers can be omitted. INDICES has separate decoder path. KHR v1 reference tests use meshoptimizer JS/WASM 1.3.0 for OCTAHEDRAL, QUATERNION, EXPONENTIAL and KHR-only COLOR (stride 4 or 8). Atelier khr.mjs regenerates test strap khr.gltf and khr.bin. Use same GltfAsset3D resolver. Declare only 1 compression extension per view. Decoder budget is 256 MiB for placeholder buffers plus decoded views. Draco remains unsupported. No C# parity implied.
- COLOR_0 is ignored by custom SkSL color slots. Colored surfaces can briefly show white multiplier while non-instanced shader compiles.

## Rust scene inspection (development branch, Atelier)

- Call `Scene3DSet::set_selection_outline(Some(("object", Some("node"))), width, color)` for depth-tested silhouette on opaque mesh. Inner None selects whole object. Outer None clears selection and restores global outline settings. Use stable names returned by picking. Inspect transparent crystal by focus alone.
- `SkiaScene3D::node_world_transform(object, node)` returns animated world matrix including attachments. Translation lives at offsets 12..14. Read after applying poses.
- On GL/WebGL2 use `drawnui_add3d::DepthOfField` via `.depth_of_field(..)` or `set_depth_of_field(Some(settings))` on scene or model. Defaults are focus_distance 5, focus_range 0 (full sharp width in scene units), aperture 0.02, max_blur 0.025 (fractions of control height). For perspective focus use distance from eye to subject minus near distance near screen center. Ease focus_distance each frame for rack focus. Disable with None. Half-resolution gather can leave hard foreground edges. Vulkan/Metal remain sharp. Windows proof in Atelier Inspect, no general custom-pass API implied.

## Rust custom post shaders (development branch, Atelier Scan)

- GL and WebGL2 only. SkiaModel3D and SkiaScene3D accept `.post_shader(sksl)` or `set_post_shader(Some(sksl))`. Clear via `set_post_shader(None)`. Example in drawnui-add3d/examples/atelier/scan.sksl. Use shared SkSL source, never inject platform-specific code.
- Entry point `half4 post(float2 uv, half4 color)`. UV origin bottom left. Input is premultiplied linear HDR after motion blur, lens blur and ambient occlusion, before bloom compositing and tone mapping. Return premultiplied color. `dui_scene(uv)` samples scene texture, not other post operations. `dui_depth(uv)` returns distance along ray from near plane, 1e30 for background. Check that before reading `dui_world(uv)`. Depth describes opaque surfaces. Transparent crystal has no separate depth.
- Declare `uniform float2 iResolution;` for pixel size, `uniform float iTime;` for clock. Animate via `set_shader_uniform` on frame callback to ensure redraw. No image children. First use compiles on render thread. Keep source fixed, change uniforms. Per-context GL cache holds 16 recent sources including failures. Compilation errors log and use plain post pipeline. No raw texture handles or arbitrary pass graph.
- GL surface slots share 7 units below environment maps. 6 images fit (5 when reading iMaterialImage). With transmission reserve 1 more unit, leaving 5 or 4 respectively. Missing and overflow images read empty. Avoid relying on unused capacity.

## Rust procedural static batching (development branch)

- Call `Model3D::batch_static(|name| name.starts_with("seam"))` after building all parts, before model_from. Combines selected opaque leaf meshes with matching surface, parent and vertex layout. Positive uniform scales only. First part keeps pivot and name. Absorbed names disappear. Picking, material overrides, transforms and culling apply to whole group. Keep separately animated, selectable, textured or recolored parts out of selection.
- See Atelier dial indices, leather stitching, crown flutes and movement fasteners. Check before/after with ATELIER_UNBATCHED in Windows capture or timing mode. Fewer submitted meshes alone do not establish frame-time gains.

## Large model pictures in .NET iOS apps (.NET preview 11.0.1-pre10)

- Add3D keeps a model's unpacked pictures in native memory on every platform, and views that ask for the same file at the same time share one read. Nothing to set in the app.
- Do the same with big buffers of your own on iOS 27 with .NET 11 or NativeAOT (photos, textures, sound: several hundred MB together): keep them in native memory (`NativeMemory.Alloc`, `SKBitmap`, `SKData`) and copy only what you need into arrays. The garbage collector has little address space there, whatever memory the phone has free (dotnet/runtime#136569). Catch `OutOfMemoryException` on a large array as a sign of it.

## glTF KTX2 / Basis textures: optional (.NET preview 11.0.1-pre10; Rust development branch)

- Enable optional Cargo feature `ktx2` on drawnui-add3d for `KHR_texture_basisu` or direct `Texture3D::decode`. Disabled by default. Without feature, optional glTF textures use core source, required Basis returns error. With feature, supply KTX2 URI via `GltfAsset3D::resolve` or embed as buffer view. Only selected image URI is requested unless another material also uses fallback. Malformed selected images return errors.
- Supports 2D ETC1S and UASTC LDR (plain or Zstd), straight alpha, top-left orientation, default swizzle. Width and height multiples of 4, up to 8192 each. Bound decoded glTF Basis pixels to 256 MiB per scene. Decode mip 0 during load to RGBA8. No compressed GPU upload, source mip reuse, HDR, cube, array or video support. Reuse GltfAsset3D to avoid repeat work.
- What it adds to an app (library built for .NET, release, measured 2026-12-24; the browser figure is an upper bound): Windows +1.36 MB, +0.51 MB compressed; Android arm64 +1.36 MB, +0.54 MB compressed; browser +1.72 MB, +0.50 MB compressed. Turn it on only when the app opens KTX2 textures. Meshopt geometry and animation are part of the native Add3D library, about 10 KB compressed. In Rust they need nothing extra. A .NET browser app links that library with `<Add3DEnableWorld>true</Add3DEnableWorld>` in its project file.
- Rust app: `drawnui-add3d = { version = "...", features = ["ktx2"] }`.
- .NET app: add the NuGet package `DrawnUi.Add3d.Ktx2` in the same version as Add3D: the browser and iPhone builds check it and stop with a message when versions differ. No code to write, one package for every head. An app without it that opens a model needing KTX2 gets an error naming the package. A model that also carries ordinary JPEG or PNG textures loads with those.
- Atelier uses identical packed.gltf with optional leather.ktx2 and leather.jpg fallback. Compare `cargo run --release -p drawnui-add3d --example atelier` with `--features ktx2` appended. Select Leather. Texture savings can be smaller than decoder overhead. Benchmark whole app.
## Rust HDR studio lighting (development checkout)
Use EnvironmentImage::from_hdr_with_panels(bytes, max_width, &[StudioPanel { center, size, roll, feather, radiance }]) to add softboxes during HDR decode before diffuse and specular filtering. Center is longitude/elevation in degrees, size is full angular extent, roll and feather in degrees. Radiance is additive linear RGB. Animate Environment.rotation instead of rebuilding image. These reflect studio lights only, with no scene interreflection. See Atelier. Verify release before recommending to package users.

## Rust glTF morphs and posing (development checkout)
Initial POSITION, NORMAL and TANGENT morphs bake before bounds, picking and LOD. Node weights override mesh defaults. On GL and WebGL2, STEP, LINEAR and CUBICSPLINE weights animate up to 8 targets per primitive via immutable GPU texture before skinning. Surfaces with nonzero offsets draw individually. At exact rest, skip morph fetches and allow normal batching rules. For Windows Atelier callback traces use examples/atelier/benchmark.ps1. Warm-up includes interval crossing 3 s. Compare settled and looping clips separately. Vulkan and Metal runtime support pending. Morph velocity absent from motion blur. Use Scene3DSet::pose_at(object, clip, seconds) or Model3DSet::pose_at(clip, seconds) for deterministic scrubbing. This freezes main track, ends cross-fade and leaves existing layers applied. Use play or hold to resume playback. Atelier Press samples Flex clip. No C# parity or release claim.

## Rust SkiaModel3D clear coat (development only)

Check for `Model3DSet::set_material_clearcoat` before use. In Lit mode, call `model.set_material_clearcoat("face", Some((1.0, 0.12)))` on mounted model to add lacquer over existing material. Strength and roughness range from 0 to 1. Strength 0 disables coat. Pass `None` to restore imported values. Unknown material returns false. Use HDR studio lighting to judge reflection at grazing angles.

Reader accepts scalar `KHR_materials_clearcoat` factors only. Coat maps, brushed-metal anisotropy and glass refraction are separate features. See Atelier watch example. No .NET or device parity claim.

## Rust World3D detail levels and trails (unreleased)

Check source availability before using these APIs. They belong to Rust World3D on Windows GL, browser WebGL2 and Android GL/Vulkan. They are separate from SkiaModel3D and SkiaScene3D. No World3D Metal or .NET support is implied.

- For repeated trees, share meshes and materials. Call `world.node(tree).set_distant_lod(35., 45., card_mesh, leaf_material)`. At 45 world units from camera, mesh and material switch together. Below 35 they switch back. Use matching local origins. Main, shadow and reflection passes share selection. Call `clear_distant_lod()` to restore original.
- For trails or thick lines, allocate `let mut strip = world.ribbon(64);` once. Attach `strip.mesh()` with `world.add`. Each frame call `strip.update(&mut world, &points, normal, [0., 0.2]);`. Supply mesh-local points from tail to head and full widths in local units. Choose ground normal for tire marks or eye minus target in mesh space for camera-facing lines. Excess oldest points drop. Fewer than 2 distinct points hide strip. Use double-sided material for reversals.

## Rust positional sound (unreleased)

Use `drawnui-audio` with feature `spatial` when available. Feed moving mono sources through
`Audio::spatial_generator`. Each frame subtract listener position from emitter position and
pass projections onto listener's right, up and forward axes to `SpatialGenerator::set_position`.
Use camera orientation or player orientation consistently. Keep samples mono before spatialization.
For many cars, prioritize nearby engines and reserve binaural processing for sounds needing height
or front/back cues. See Rust sound skill section and Coast harbor example. Verify stereo mirroring,
distance and elevation with `Audio::null` and headphones. Scope is Rust only.

## Install

| Engine | Install | Import |
|---|---|---|
| DrawnUI for .NET | NuGet `DrawnUi.Maui.Add3d`, `DrawnUi.Wpf.Add3d`, `DrawnUi.OpenTk.Add3d`, `DrawnUi.Blazor.Add3d` or `DrawnUi.Web.Add3d`, version 1.11.0.8 (the one matching your head) | `using DrawnUi.Add3d;` |
| DrawnUI for React | `npm i drawnui-react drawnui-react-add3d` (`drawnui-react-add3d` ^1.0.1) | `import { SkiaModel3D } from "drawnui-react-add3d";` |
| DrawnUI for Rust | `drawnui-add3d = "1.0"` in `[dependencies]` | `use drawnui_add3d::prelude::*;` |

Live galleries: [.NET WebAssembly](https://add3dnet.drawnui.net), [Blazor](https://add3dblazor.drawnui.net),
[React](https://add3dreact.drawnui.net), [Rust](https://add3d.drawnui.net).

## Engines

| | DrawnUI for Rust | DrawnUI for .NET | DrawnUI for React |
|---|---|---|---|
| Package | crate `drawnui-add3d` (`use drawnui_add3d::prelude::*`) | `DrawnUi.Maui.Add3d`, `DrawnUi.Wpf.Add3d`, `DrawnUi.OpenTk.Add3d`, `DrawnUi.Blazor.Add3d`, `DrawnUi.Web.Add3d`; namespace `DrawnUi.Add3d` | npm `drawnui-react-add3d` (components; `drawnui-react-add3d/core` for the classes) |
| Draws on | the browser (WebGL2), Windows and Linux (desktop OpenGL), macOS and iOS (Metal), Android (Vulkan, or GL ES) | Android (Vulkan), iOS and Mac (Metal), Windows MAUI and WPF (GL ES through ANGLE), OpenTK on Windows and Linux (desktop OpenGL 3.3+), Blazor and pure Wasm (WebGL2) | the browser (WebGL2, on CanvasKit's own context) |
| Setup | add the crate, use the controls | add the package, use the controls (no startup registration) | add the package, use the components |

The API is the same in all three; names follow each language (`play_once` / `PlayOnce`,
`on_tapped_3d` / `Tapped3D`; React uses the .NET names as props). The examples below are Rust; the .NET and React
names are at the end.

## Where it fits

- Product viewers (furniture, shoes, gadgets), a model that answers a tap, an avatar, a reward chest,
  a globe with pins, a card that tilts toward the hand.
- Games: many animated characters on a 2D field, moved like sprites.
- Not for: a full 3D game world with a free camera, physics, shadows or post effects. Use a game
  engine for that. Vector illustrations and designer animations stay Lottie / SVG: the Flat look is
  a style for 3D models, not a replacement for those.

## The two controls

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

Available in: .NET preview 11.0.1-pre10; DrawnUI for Rust and React (`GlowShader`... props, as .NET) with their next 3D
releases (in the repositories now).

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
- Build programs while loading, before the 3D shows: `prepare_shaders(cx, &[ShaderSet::new().glow(t).lit(true)])` (Rust),
  `canvas.PrepareShaders(...)` (.NET); else the first frame that draws a new slot text compiles it.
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
  scene runs up to 1.7x faster on a mid-range phone. Other platforms draw every pixel with 16
  taps. Set the share app-wide with `Add3dSettings.RenderScale` (.NET) or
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
- Next `drawnui-react-add3d` release (alpha, in the repository now): the light, shadow and effect properties of .NET on
  both controls, same names and shaders: `Environment` (`EnvironmentImage.FromHdr`), `Lights` (`Light.Directional`,
  `Point`, `Spot`, `Sky`), `Shadows` / `GroundShadow` / `ShadowSoftness` / `ShadowReach`, `ShadowQuality` and
  `SetBlobShadow`, `AmbientOcclusion`, `Bloom`, `DepthOfField`, `MotionBlur`, `LightShafts`, `Fog`, `MirrorFloor`,
  `PostChain`, SkSL material slots, `Particles` (`Particles3D.Snow`, `Rain`, `Confetti`, `Fire`, `Smoke`), glTF vertex
  colors, `NodePosition`, levels of detail (set `Codecs3D.Simplifier = MeshoptSimplifier` from npm `meshoptimizer`).
  Not in React: `SkiaWorld3D` (use three.js for full 3D worlds), `UseAppLights`.


## Gate 4 · Rust post-processing chains (local development)

GL/WebGL2 on SkiaModel3D and SkiaScene3D. Use shared SkSL. PostChain3D::new validates 1–16 ordered PostPass3D entries with unique nonempty names. Bind with .post_chain(chain) or set_post_chain(Some(chain)). Clear with set_post_chain(None). Single post_shader and post_chain replace each other. Construct once per configuration and animate uniforms instead of rebuilding shaders every frame.

- Each stage implements `half4 post(float2 uv, half4 color)`. Bottom-left UV, linear premultiplied RGBA. Intermediate color comes from previous stage (scene for first). Final color includes built-in effects such as depth of field, before bloom and tone mapping. Read previous output with dui_previous(uv), original scene with dui_scene(uv), and 1 earlier named output with .input("name") and dui_input(uv). Without named input dui_input samples original scene.
- Use dui_depth(uv) and dui_world(uv) for opaque geometry. Check background before reconstructing positions. Intermediate .divisor(2) or .divisor(4) reduces both dimensions. Final pass always runs at full resolution. iResolution follows current target.
- Renderer owns half-float GPU targets and reuses slots after last reader. target_count() reports intermediate slot count. No cross-frame history, external texture handles or general compute. Invalid routing returns Err. Shader compile failures log and skip custom chain. Vulkan, Metal and C# execution remain separate work.
- Atelier Scan uses edges.sksl, horizontal.sksl, vertical.sksl and scan.sksl. Keep full-resolution edge mask while spreading glow in 2 half-resolution passes. See inspection_passes() in examples/atelier.rs.

## C# post-processing · local add3d-daylight

SharedAdd3d implements PostChain3D for SkiaModel3D and SkiaScene3D through PostChain property. Set null to disable. Example with 2 passes uses new PostChain3D(new PostPass3D("mask", maskSksl, 2), new PostPass3D("finish", finishSksl, Input: "mask")). Use SetShaderUniform(name, values) and iResolution. DepthOfField property takes new DepthOfField(focusDistance, focusRange, aperture, maxBlur). Windows OpenTK GPU tests exercise actual depth, focus, named inputs, resampling and intermediate reuse. In .NET preview 11.0.1-pre10. PostChain and DepthOfField draw on OpenGL, WebGL2 and Metal. On Android with Vulkan, the default there, the scene draws without them: design a look that also holds without them. Regenerate post templates with dev/sync-add3d-post.ps1 -Rust <matching Rust checkout>. Both templates come from Rust working tree. Shared C# tests in src/OpenTk/Tests/DrawnUi.OpenTk.Add3d.Tests/PostChainTests.cs.

## Rust World3D clear coat (development only)

Check for `Material3D::set_clearcoat` in Rust checkout. Use `world.material_mut(paint).set_clearcoat(Some((0.85, 0.12)))` with `Shading::MetallicRoughness`. Pair is strength then perceptual roughness, clamped to 0..1. Use `None` or zero strength to disable. Struct literals can use `..Default::default()` for new `clearcoat` field.

Coat uses smooth geometric normal over bumped base, dielectric Fresnel, direct GGX highlights and separate environment lookup. Set reflectivity and environment cube for reflected surroundings. Local reflection hook can run twice on coated surfaces. Avoid stacking legacy lacquer tint. Custom fragments receive `vec2 clearcoatParams`. GL/WebGL2 and Android Vulkan share shader source. Android execution remains unverified. No World3D Metal or C# parity implied.

## World3D local reflections (Rust development branch)

Use `World3D::set_local_environment` for built-in MetallicRoughness materials with positive reflectivity. One axis-aligned box fades from outdoor cube (black if absent) into local ground/sky gradient. Up to 2 oriented reflected strips work on base and clear coat. Example inside function returning `Result<(), &'static str>`:

```rust
use drawnui_add3d::world::{LocalEnvironment, ReflectedStrip, Vec3};
let mut studio = LocalEnvironment::new(Vec3::ZERO, Vec3::splat(5.0), 1.0,
    Vec3::splat(0.04), Vec3::splat(0.25))?;
let softbox = ReflectedStrip::new(Vec3::new(0.0, 3.0, 0.0),
    Vec3::X * 1.5, Vec3::Z * 0.12, Vec3::splat(3.0))?;
studio.set_strip(0, Some(softbox))?;
world.set_local_environment(Some(studio));
```

Pass positive half sizes, inward fade no larger than smallest half size, linear RGB and perpendicular half-axis vectors. Use `studio.set_strip(0, None)?` and reapply updated studio to remove strip. Use `world.set_local_environment(None)` to restore original program. These analytic reflections do not light diffuse surfaces, trace occlusion or capture moving objects. Custom fragments supply their own lighting. Coast uses shared SkSL profiles with curved track coordinates. Also in .NET (`World3DGl.SetLocalEnvironment`). Seen running on OpenGL and WebGL2; Vulkan and Metal take the setting per code, not checked on a device yet.

## Dynamic reflection probes (Rust World3D, development branch)

Use one local cubemap to reflect moving opaque objects, including objects outside main camera view. Available on World3D GL and WebGL2. Vulkan retains existing environment lighting. No CPU readback. In Coast use B to toggle probes and J to toggle screen reflections independently.

```rust
use drawnui_add3d::world::{MaterialId, NodeId, ReflectionProbe, Vec3, World3D};

fn enable(world: &mut World3D, center: Vec3, paint: MaterialId,
          receiver: NodeId, subjects: &[NodeId]) -> Result<(), &'static str> {
    let mut probe = ReflectionProbe::new(center, 12.0, 64, 2)?;
    for &root in subjects {
        probe.include(root);
    }
    probe.exclude(receiver);
    world.material_mut(paint).set_probe_strength(0.85);
    world.set_reflection_probe(Some(probe));
    Ok(())
}
```

Give receiver its own metallic-roughness material with positive reflectivity. Included subtrees supply depth-tested opaque geometry. Exclusions override included ancestors. Include occluders explicitly. Uncovered rays keep existing environment lighting. Standard fragment shader handles both paint and clear coat. GL texture unit 9 is reserved for dynamic cube during receiver pass.

Move capture with `world.reflection_probe_mut().unwrap().center = center;` while enabled. Replacing probe invalidates all faces. Use `probe.invalidate()` after discontinuous scene changes and `world.set_reflection_probe(None)` to release capture resources on next render.

Choose power-of-2 face size from 16 through 512 pixels and budget of 1–6 faces per frame. At 2 faces/frame, full refresh takes 3 frames. Lower budgets can show outdated reflections during fast movement. Empty selections skip GPU capture. Inspect `Stats::probe_faces` and `Stats::probe_batches` alongside frame time at fixed resolution.

One shared viewpoint uses approximate spherical parallax correction. This cannot provide exact reflections for multiple receivers or mirror-accurate glass. Transparent geometry is omitted.

## Rust World3D procedural decals (development branch)

For crisp markings at close range, bind `decalMap` on `Material3D`. Compose custom fragment shader by placing `#define MATERIAL_DECAL` and `vec4 materialDecal(vec2 uv, vec4 filtered)` before `standard.frag`. Return straight linear RGB and coverage in alpha. Standard lighting mixes ink into diffuse color before shading. Without bound decal map, hook never runs. Omitting define keeps ordinary texture sampling.

Coast uses `shared/vinyl.sksl` for edge coverage and `shared/vinyl.glsl` for fragment derivatives. Measure `fwidth` before folding UVs, fade to filtered mipmaps when markings shrink, and return `filtered` unchanged for other materials sharing program. Check Coast with `?paintTest=8` for door detail and `?paintTest=5` for chase view. Verified on WebGL2. Rebuild offline shader packs after changing shader source.

## Height fog and sun shafts (Rust World3D, development branch)

`World3D::atmosphere` defaults to `None`, preserving existing `fog`. Enable height-dependent aerial perspective in linear RGB with no additional render pass.

```rust
use drawnui_add3d::world::{Atmosphere, Vec3};
world.atmosphere = Some(Atmosphere {
    density: 0.002,
    base_height: 0.0,
    height_falloff: 0.018,
    start: 8.0,
    color: Vec3::new(0.34, 0.46, 0.62),
    sun_color: Vec3::new(0.6, 0.4, 0.22),
    sun_power: 12.0,
    shaft_strength: 0.4,
    shaft_samples: 4,
    shaft_distance: 60.0,
    ..Default::default()
});
```

Density is extinction per world unit at base height. Falloff controls how fast density drops with elevation. Zero falloff gives homogeneous air. Start skips near geometry. Higher sun power narrows directional haze. Fade `strength` from 1 to 0 for interiors. At 0, air clears and legacy fog stays suppressed. Set `world.atmosphere = None` to restore previous fog.

Shafts approximate single scattering along view rays, using existing directional shadow map. Budget is 0–12 comparisons per eligible fragment up to shaft distance from eye. Shafts skip when strength, shaft strength or sample count is zero, shadow map is absent, or during dynamic cubemap capture. Haze still works without shadows. Surfaces can opt out of receiving shadows and still show illuminated air. Check shadow coverage, frame times and resolution on target devices before raising budget.

Custom fragment stages can place `//!include world/atmosphere.glsl` on its own line before main. If stage already declares shadowMap, shadowSettings and lightVP, define `WORLD_AIR_SHADOW_INPUTS` before marker. Apply once in linear RGB before output encoding. Use normalized sun direction toward light and finite world position, including for sky.

```glsl
if (airControl.x > 0.0) rgb = worldAtmosphere(rgb, eye, P, sun);
// Otherwise retain existing custom fog here.
```

Built-in standard.frag already applies helper. Keep atmospheric calculations in world/atmosphere.sksl. WebGL2 tested. Offline shader translation alone does not establish device support.

## Many small transparent things in few draws (Rust World3D)

Rain drops, splashes, ripples and sparks drawn as separate nodes are instanced when they share mesh and material and stand next to each other in draw order. Blended nodes are sorted by `Material3D.order` first, then by distance, so two blended materials spread through the same space alternate and each change starts a new draw. Give every such material its own `order` (ripples on ground -2, drops 1, streaks 2) and each group draws together. Additive materials look the same in any order among themselves. Check `Stats.batches` before and after.

## Seeded scatter and cutout mipmaps

Rust World3D (development branch). Place scenery once during scene setup. Coordinates and spacing use world units on XZ plane. Example excludes central road strip.

```rust
let field = Scatter2D::new(42, [-100., -50.], [100., 50.], 2.5)?;
let points = field.generate(2000, |p| p.x.abs() > 6.);
for p in points {
    let yaw = p.random(0) * std::f32::consts::TAU;
    let scale = 0.85 + 0.3 * p.random(1);
    // Apply yaw and scale to instance at (p.x, terrain_height, p.z).
}
```

Attempt count bounds work. Accepted count depends on spacing and terrain filter. Zero spacing disables separation. Candidate index and random channels stay deterministic for fixed seed. Transform channels return values in [0, 1). Each generate call checks spacing within its own batch.

```rust
let leaves = Texture::decode_with_alpha(color_jpg, mask_jpg, false)
    .ok_or("Invalid images or mismatched dimensions")?
    .with_alpha_coverage(0.39);
```

Mask red channel supplies straight alpha. Match coverage cutoff to shader discard threshold (greater than 0 and at most 1). Use only for alpha-tested surfaces. For existing RGBA textures call with_alpha_coverage directly. GL/WebGL2 and Android Vulkan build lower levels on CPU during upload and regeneration, weighting RGB by alpha and targeting base coverage rounded to whole texels. Smallest levels can lose sparse detail. Prefer static textures. Default textures retain normal mip generation.

## Masked wet surfaces

Rust World3D development. Use MetallicRoughness, bind wearMap with existing RGB wear and straight alpha (0 dry, 1 wet). Set wearRepeat via Uniform::Vec2. Supply raw RGBA or Texture::decode_with_alpha. Keep dry RGB intact even at alpha zero. No extra map in main pass.

```rust
road.set_wetness(Some((1.0, 0.12, 0.32, 0.85)));
road.screen_reflection = 0.72;
```

Values control strength, wet roughness, fractional darkening and detail normal flattening. Each clamps to 0..1. Wet areas reflect configured environment with stronger Fresnel response. Optional ScreenReflections on GL/WebGL2 uses same mask to scale hit strength and blur, skipping rays on dry texels. Receiver redraw samples wearMap on unit 2. None, nonfinite input or zero strength restores legacy shading and unmasked SSR. Set screen_reflection to zero to turn off SSR too. No gameplay or weather simulation included.

## glTF product finishes and independent UVs

Local Rust add3d-vulkan and C# add3d-daylight development, Windows GL and WebGL2. Resolve KHR_materials_variants by exact name before GPU upload. Use ordinary load for authored default. Unmapped primitives retain own material. Unknown names and conflicting assignments fail. Cache each selected asset outside render loop. Separate imports can duplicate geometry and textures.

```rust
let names = GltfAsset3D::variant_names(bytes)?;
let blue = GltfAsset3D::resolve_variant(bytes, "Cobalt", |_| None)?;
let viewer = SkiaModel3D::from_asset(&blue);
// For external buffers or images supply same allowlisted resolver as GltfAsset3D::resolve.
// On SkiaScene3D builder use .model_asset("blue", &blue).
```

```csharp
var names = SkiaModel3D.VariantNames(bytes);
var viewer = new SkiaModel3D(bytes, "Cobalt");
var scene = new SkiaScene3D().Model("blue", bytes, "Cobalt");
// After placing object named watch with material named dial
scene.SetMaterialClearcoat("watch", "dial", (1f, .12f));
scene.SetMaterialAnisotropy("watch", "dial", (.8f, 0f));
scene.SetMaterialTransmission("watch", "crystal", (1f, 1.77f, .036f));
```

C# uses embedded glTF or GLB. KHR_texture_transform applies scale, rotation in radians and offset, honoring texCoord override. Base color UVs also drive picking. Independent normal, metallic-roughness, emissive and occlusion UVs use 2 extra vec4 streams only where needed. Those surfaces draw individually on GL/WebGL2. Avoid explicit instance batches for mixed UVs. Vulkan and Metal lack separate streams.

C# finish overrides also work on SkiaModel3D without object argument. Null restores imported scalar values. Clear coat uses strength and roughness, anisotropy uses strength and rotation in radians, transmission uses amount, IOR and thickness in world units. GL and WebGL2 use shared Rust Lit surface shaders. Per-pixel extension maps are unsupported. Thin glass reads 1 resolved opaque color copy plus mip chain per active view and reserves 1 sampler. It cannot reveal off-screen geometry or refract other glass. Use Mesh3D.LatheSmooth for curved domes, Lathe for crisp bevels. See Atelier. C# draws clear coat, brushing and thin glass on Android Vulkan and Apple Metal too (from .NET preview 11.0.1-pre10). `Add3dSettings.LogEnabled = true` writes the 3D details to the log; real failures are logged without it. Glass there is copied only in frames that have it.

### Normal-driven SSR and soft shadow boundaries

Rust World3D development, GL/WebGL2 reflections. Use screen_normal_strength (default 1, clamped to 2, zero disables normal distortion) on opaque receiver with normalMap. SSR reuses detailParams.xy tiling when detailMap is present. Wet mask and flattening reduce distortion in pools. Unit 3 in receiver redraw samples normals. Dry masked pixels skip tracing. Depth hits near silhouettes fade when residual exceeds refined ray interval. Hidden geometry cannot be recovered from screen color.

Standard materials and volumetric shafts use world/shadow_edge.sksl across outer 8% of each shadow volume axis. No extra PCF taps or shadow cascades. Fade restores unshadowed direct light or analytic haze at boundaries. Use baked shade for permanent cover.

C# Lathe and LatheSmooth now supply continuous azimuth tangents for directional reflections. Flat bevel normals stay sharp. Explicit tangent streams avoid per-triangle brush directions on circular rims.

### Surface material hook

Rust World3D development. Define `MATERIAL_SURFACE` and supply this adapter before `standard.frag`. Keep reusable shading math in shared SkSL.

```glsl
void materialSurface(vec3 pos, vec2 uv, vec4 attrib, vec4 instance,
                     inout vec3 albedo, inout vec3 normal, inout vec3 coat);
```

Runs after decals, alpha test and normal mapping, before lighting. Inputs are world position, surface UV, vertex attribute A and instance data D. Modify linear RGB and return normalized world-space base and clear-coat normals. Preserve coat when only underlying surface changes. Alpha, depth, shadow-only and SSR receiver passes are unchanged. Omitting define removes call at compile time.

### Selective planar reflections (Rust World3D, web-seo development)

GL/WebGL2 only. Enable perspective SSR, set receiver material screen_reflection above 0 and planar_receiver = true. Create PlanarReflection::new(world_y, divisor) with finite height and divisor 1..=4, call include(root) for each opaque subtree and world.set_planar_reflection(Some(plane)). Change selection via world.planar_reflection_mut(), clear() and include(). Disable with None. Independent of mirror_y and material.reflected. Keep camera above horizontal plane.

Divisor 2 uses quarter pixel count for capture. Stats.planar_batches includes mirrored geometry and depth-tested exclusion redraw into copied alpha. Selected opaque meshes need depth writes and tests, no billboards, no receiver feedback. Exclusion uses standard vertex positions, so custom deformation and cutouts may leave edge errors. Unselected objects do not occlude capture. Unit 4 in SSR pass supplies mirror. Wetness, Fresnel, normal distortion and roughness affect composition. Screen rays skip mirror hits, reject selected silhouettes elsewhere and retain original shading on misses. Vulkan keeps existing fallback.

### C# parity work, local development 2026-12-19

DrawnUi-add3d-day branch add3d-daylight. SkiaModel3D.FromGltf(bytes, resolve, variant) and SkiaScene3D.ModelFromGltf(name, bytes, resolve, variant) call synchronous Func<string, byte[]> once per distinct external URI. Omit variant for default. Resolve from explicit asset allowlist. Never pass arbitrary model paths directly into file or network APIs. Load before drawing. GL and WebGL2 support COLOR_0, sparse accessors, cubic TRS and up to 8 POSITION/NORMAL/TANGENT morph targets via shared DUI_MORPH shader. SkiaScene3D.PoseAt(objectName, clipName, seconds) clamps and holds main clip. Play or Hold resumes. See Atelier strap Fit and Flex. GL morph data uses vertex texture unit 17. Animated surfaces skip automatic batching and simplification. CPU picking uses posed positions.

For rigid single-primitive batches use scene.Camera and scene.AddInstances(name, model, [MeshInstance3D.World(matrix), ...]). Matrices follow System.Numerics row-vector convention. Positive determinant affine transforms only. batch.SetTransforms(span) replaces equal-size transform block. Keep world and field copies separate. No per-copy selection. Vertex colors, mixed UV streams, morphs and glass require ordinary objects.

Compressed models in .NET: Meshopt (EXT and KHR) is part of the native Add3D library; KTX2 / Basis textures come with the optional NuGet package `DrawnUi.Add3d.Ktx2` (from .NET preview 11.0.1-pre10), nothing to call. On Android and desktop the package brings a small `drawnui_codecs` library that Add3D loads when it is there; in the browser and on iPhone it swaps in the Add3D library with KTX2, and the build stops when the two package versions differ. Without the package a model that needs KTX2 reports "This model's pictures are KTX2. Add the NuGet package DrawnUi.Add3d.Ktx2." Textures: level 0 only, ETC1S or UASTC LDR, expanded to RGBA8. Draco absent.

World3DGl is an experimental GL binding for Windows and web. Windows requires matching drawnui_add3d.dll from Rust web-seo with net-world feature. Create and dispose on render thread while original GL context is current. Add meshes once, retain matrix array, call Render once per frame. Returned GPU-backed SKImage is borrowed until next render or disposal. No native texture ownership transfer. SetLighting controls shadows and atmosphere. SetMap and SetWetness drive surface response. SetReceiver, SetPlane and SetProbe configure selected reflections. Pass screenReflections true for planar receivers. Stats exposes pass counts. See Windows host coverage below for updated binding status. Existing SkiaModel3D and SkiaScene3D use managed renderers. See dev/Add3d-parity.md in .NET checkout.

### Blazor World3D preview · local add3d-daylight / web-seo

Read src/Blazor/Samples/IslesBlazor/README.md and BuildWorld.ps1. Link prepared drawnui_add3d.a (Rust net-world) as NativeFileReference in consuming app only. Use accelerated Canvas + DrawnUi.Add3d.SkiaWorld3D. Build registers groups with World3DGl.Add and optional maps, lighting and planar receivers. Mesh3D.FromIndexed copies validated triangle streams. Frame updates Camera and preallocated Transforms in registration order, request Update for animation. Control wraps borrowed GL texture and draws on same canvas. Dispose with original context current. Browser preview tested locally in Chrome. No other platform claim or NuGet release. Keep gameplay in C# and shaders in shared Rust library.

### MAUI island slalom · Blazor World3D preview

MAUI is game title. Project remains IslesBlazor on add3d-daylight. See README for local native build. World3DGl.SetEnvironmentHdr decodes Radiance 2:1 sky, creates reflection cube and returns display texture. Use SetSurface for group reflectivity, filmic exposure, double-sided cutouts, unlit sky, alpha blend without depth writes, shadow casting and receiving. Texture3D.DecodeWithAlpha combines same-size RGB and red-channel opacity maps. Positive alphaCutoff selects coverage-preserving base map mips on native bridge. Verify against matching Rust net-world build. Check browser and platform separately.

After changing P/Invoke signatures, .NET 10.0.15 interpreter can abort at aot-runtime-wasm.c:188 despite correct pinvoke-table.h. Compare wasm_m2n_invoke.g.h and runtime.o timestamps. See RefreshWorldDispatch target in IslesBlazor.csproj for incremental build fix. runtime.c includes generated signature table and must recompile on changes.

### World3D point lights and lamp glow · Rust development

For local lighting read drawnui-add3d/WORLD3D.md section “Local lighting and visible glow”. World3D::set_point_lights(&[PointLight3D { position, color, intensity, radius }]) replaces up to 12 valid entries in priority order, world-space Y up, linear RGB. Submit [] to clear. Applies to metallic-roughness path of standard.frag including custom compositions. Smooth finite radius, no point shadows. Distinct from 2D/Scene field lights.

Create once with World3D::add_glow(parent, local_position, Glow3D { color, intensity, size, min_pixels, fade_start, max_distance, direction, power, ..Default::default() }). Animate returned node.tint=color.extend(intensity) and visibility. Reserve node.data. Depth-tested additive quad, no depth writes, independent range, full diameter floor in internal pixels. Zero direction disables angular falloff. No fullscreen bloom. Keep transforms, selection, colors and timing in sample. Regenerate offline packs after shader changes. Check disabled state, occlusion, range, aspect, adaptive scale and mobile cost. C# World3DGl (Blazor WebGL2 verified locally) requires matching net-world build. SetPointLights(ReadOnlySpan<PointLight3D>) replaces up to 12 valid world-space lights in priority order. Use PointLight3D(position, linearRgb, intensity, radius) and SetPointLights([]) to clear. Point shading applies only to standard MetallicRoughness, including custom compositions. AddGlow(localPosition, new Glow3D(color), parent) returns independent glow handle. Omit parent for world space. SetGlowTints(first, tints) updates contiguous handles with Vector4(linearRgb, intensity). Zero intensity hides glow. Reuse arrays. See src/Shared/Samples/Isles/NavigationLights.cs. Rebuild bridge before use. Native OpenTK lighting runtime unverified.


## World3D finish and GPU emitters
For Rust and C# see drawnui-add3d/WORLD3D.md section "World3D post-processing and particles" and drawnui-3d-game/references/csharp.md. GL/WebGL2 World3D.post_processing / World3DGl.SetPostProcessing(PostProcessing3D?) controls display bloom, depth focus and grading before HUD. World3D.add_particles / AddParticles creates local GPU emitters. Drive set_particle_state / SetParticleState with simulation time. SetEnvironmentLight follows SetLighting. C# sample Isles/Conditions.cs demonstrates all. Rebuild matching bridge. Keep model/scene PostChain3D and Particles3D separate.

World3D moving objects · GL/WebGL2 only. Rust set_object_motion(root,true) + shutter. C# World3DGl.SetObjectMotion(index) + SetShutter(seconds). Reset history on cuts and teleports with reset_motion_history() / ResetMotionHistory(). See WORLD3D.md camera-relative object motion blur, Isles M key, and SkiaWorld3D.SimulationTime.

Volumetric fog (GL/WebGL2 perspective) · World3D.volumetric_fog = Some(VolumetricFog3D { ..Default::default() }) and C# World3DGl.SetVolumetricFog(new VolumetricFog3D()). See drawnui-add3d/WORLD3D.md and drawnui-3d-game/references/csharp.md. Distinct from analytical Atmosphere, reduce baseline density. Noise samples position + offset − wind × time. Start/Distance clip ray from camera, Strength fades for tunnels. Up to 12 point lights, 4–32 steps, divisor 1–4. Rebuild matching bridge. Isles Fog uses volumetric fog only. No Vulkan/Metal path.

World3D rain · Rust add_rain / set_rain_state. C# World3DGl.AddRain / SetRainState with Rain3D. See drawnui-add3d/WORLD3D.md and Isles/Conditions.cs for wind, +Z scrolling and horizontal impact plane. Use zero RippleRadius for no water impacts. WebGL2 preview, matching bridge required.

## Preparing World3D shaders behind a splash screen (unreleased)

Use on GL/WebGL2. Configure nodes, custom materials, LODs, lights, shadows, probes and optional effects before requesting preparation. Keep scene mounted, sized and drawing underneath splash. For Rust, call `world.warm_up_shaders()` before mounting SkiaWorld3D. During preparation, animation receives zero delta. Read `world.shader_warmup()` for `Option<Result<ShaderWarmup, String>>` with ready, total, complete and parallel flags. Handle failures explicitly. `cancel_shader_warmup()` abandons remaining work on next paint. Manual requests on already mounted fixed scenes require scheduling redraws.

In C#, request `Task<WorldShaderWarmup> task = view.WarmUpAsync(progress, token);` on UI thread before first paint. Keep UI thread free while awaiting it. Concurrent callers share first request. Read Ready, Total, Parallel and Complete. For custom GL hosts call World3DGl.PollShaderWarmup(screenReflections) once per paint until Complete, then Render. CancelShaderWarmup releases pending links on owning context. Rebuild matching native or Wasm archive for new ABI. Existing model and scene PrepareShaders API has separate caches.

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

Check first actual composed frame before dismissing splash. Shader progress covers World3D programs only. Textures, buffers, driver work on first draw, Skia compositing and later material or effect changes can still cost time. Parallel extension permits deferred status checks, with up to 4 successful finalizations per paint. Without it each paint can block on 1 link. Keep completed programs in same renderer and context. For Vulkan see Android section below. See ChristmasBlazor for C# integration.

### Changing weather, time of day or quality during play (.NET preview 11.0.1-pre10, Rust in development)

A new look of a running World3D scene (rain, night, another quality level) needs programs the scene has not drawn with yet. Prepare it first, then switch:

- .NET: `var state = view.PrepareState(world => ApplyRain(world));` on the drawing thread, for example in the `Frame` callback. The change runs on a copy, the picture on screen stays. In later frames, when `view.IsStateReady(state)` is true, call `ApplyRain(view.World!)` and `state.Dispose()`. `World3DGl` has the same two methods. Before the world exists `PrepareState` returns null and `IsStateReady(null)` is true.
- Rust: `let state = world.prepare_state(apply_rain);`, then `world.is_state_ready(&state)`, apply the same change, drop the state.
- Keep the change in one method and use it for both calls, so the prepared look and the real one match.
- The change may set visibility, lights, fog, effects, material values and uniforms, SMAA, MSAA. Add objects, maps and particles before the call: in .NET they throw inside it.
- Settings of the `SkiaWorld3D` control (`DisabledFeatures`, `Smaa` and others): set them on `world` inside the change, and on the control when the state is ready.
- For a fade prepare its middle and its end, one state per frame.
- Vulkan, Metal, and OpenGL / WebGL2 with parallel shader compile (most drivers and browsers) prepare in the background. OpenGL without it makes one program per frame on the render thread, and a large one can hold a frame: prepare known looks behind a loading screen. Same code on every platform.

`SpecializedShaders` (.NET, `SkiaWorld3D` and `World3DGl`) / `specialized_shaders` (Rust), off by default: World3D makes a smaller shader per material during play, in the background on the same platforms as above; same picture, a little less GPU time per frame.

## World3D Windows host coverage (development, 2026-12-20)

Use SkiaWorld3D in an accelerated canvas. Set HorizontalOptions and VerticalOptions to LayoutOptions.Fill or give explicit dimensions. Assign Build, Frame and Camera. Call WarmUpAsync while mounted and painting. WPF and MAUI Windows use host ANGLE ES 3 via dui_world_create_angle_v1. OpenTK Windows uses desktop WGL via dui_world_create_v1. Never create another GL context. Both require matching net-world bridge. Pack with -p:Add3DWorldWinX64=<absolute path to drawnui_add3d.dll> for Windows x64. Ordinary builds do not bundle it automatically. Blazor and standalone Wasm need matching Emscripten archive linked in app. Android MAUI Vulkan requires separate arm64 bridge below. Apple hosts are being integrated separately. Existing model and scene controls have separate backend support.

WPF .NET 10 accelerated control passed frame, warm-up, resize and GPU readback smoke on Windows x64. MAUI Windows compiled only. On MAUI Windows, Frame is World3D callback and hides VisualElement.Frame. Confirm native runtime loading before claiming package support.

### Android Vulkan distance fades · local add3d-alpha

World3D prepares constant-alpha pipelines for opaque nodes with finite distance fades, including distant LOD materials, during first main pass. Set fade ranges and register LOD geometry before first draw. Transparent and additive materials use tint alpha instead. First submission saves Vulkan pipeline cache for later launches when app cache is writable. Startup can take longer. Changes to materials, samples or render passes can still compile during motion. Without explicit warm-up creation remains synchronous.

### Android Vulkan warm-up and MAUI · local add3d-alpha

Use same Rust warm_up_shaders() or C# WarmUpAsync() before first draw. Vulkan walks current visible batches and selected passes, deduplicates pipeline states and creates them on 1 worker. Parallel means concurrent with render thread. It does not mean parallel Vulkan pipeline creation across multiple workers. Initial device setup, resource uploads and pass enumeration run on render thread. Keep drawing under splash and keep camera and effects stable. Cancellation and disposal can wait for current pipeline call. Future state, MSAA, LOD or pass changes may require additional work.

Build from Rust root with Android NDK, cargo-ndk, aarch64-linux-android and matching Skia archive. Run ./dev/net-world-android.ps1 and pass printed -p:Add3DWorldAndroidArm64=... to dotnet build of MAUI app. Script supplies standalone entry stub needed by android-activity. Never set drawnui_maui_bridge for Rust apps. This is arm64 only and requires Android API 26+. No bundled binary.

Enable UseVulkan and accelerated Canvas. SkiaWorld3D borrows device, queue and family from SkiaVulkanTextureView. World3DGl wraps resolved RGBA8 directly as SKImage. Raw hosts should poll PollShaderWarmup(width,height,camera,transforms,seconds,msaa,screenReflections) with actual frame parameters on owning thread. Dispose before owner teardown. Resize can wait for queue idle. Existing GL and Vulkan effects coverage differs.

**Vulkan capability limits on add3d-alpha.** A compiled World3DGl method does not guarantee Vulkan pass execution. Android now schedules shadow, mirror, main, camera motion, heat haze, object blur, dynamic probes, SSR and selective planar passes. GL and WebGL2 use separate pass scheduling. Verify each effect with fixed camera and output comparisons.

Android Vulkan development update. World3D.post_processing and volumetric_fog use same finish and volume shader sources and uniforms as GL. C# World3DGl.SetPostProcessing and SetVolumetricFog use existing bindings. Verified grading, bloom, focus blur, fog, combination with MSAA on/off and reset in MAUI .NET 10 on BV8800. Bloom uses quarter-size target. Fog and focus blur replay visible depth writers into single-sampled D16. Replay covers standard alpha cutoff but custom fragment discard and polygon offsets can differ. Avoid enabling extra passes without measuring frame time.

On Android Vulkan development builds set ScreenReflections on SkiaWorld3D and reflection on World3DGl.Add. Use SetReceiver(index,true) plus SetPlane for selective planar reflections. For local cubemap call SetSurface(index,reflection:1), SetReceiver(index,false,probe:1), and SetProbe with explicit subject indices. Use SetObjectMotion and SetShutter for opaque standard-vertex objects. ResetMotionHistory on cuts. Camera-depth replay and scratch targets cost bandwidth. D16 precision and custom fragment discard can differ from GL. Probe copies and mipmaps only scheduled faces. Replacing or moving probe abruptly invalidates others. Verified BV8800 MAUI .NET 10, development bridge only.

World3DGl.SetDistantLod(index, template, near, far) exposes Rust Node::set_distant_lod on add3d-alpha. Register both with Add, hide dedicated template using SetVisible(template,false) and keep its transform slot. Supply same local origin. Target uses template base mesh and material at camera distance >= far, keeps that choice until distance < near, and keeps its own transform. ClearDistantLod(index) restores base geometry. Use matching net-world bridge with dui_world_lod_v1 and dui_world_visible_v1. Rebuild native or Wasm bridge before calling. Apple integration separate.

World3D Wasm package opt-in on add3d-alpha. Build matching Rust bridge with IslesBlazor/BuildWorld.ps1. Pack DrawnUi.Blazor.Add3d or DrawnUi.Web.Add3d with -p:Add3DWorldWasm=<absolute path to prepared drawnui_add3d.a>. In net10.0 browser executable referencing that package, set `<Add3DEnableWorld>true</Add3DEnableWorld>` and install wasm-tools. Package imports native archive and WebGL2 flags through buildTransitive. Do not also supply NativeFileReference for same archive. Model/Scene users do not need to opt in. Source projects and packages built without archive still require manual linking. Local Alpha only.

Windows packaging on add3d-alpha. Supply -p:Add3DWorldWinX64 and -p:Add3DWorldWinArm64 with absolute paths to matching net-world DLLs for corresponding NuGet runtime folders. ARM64 cross-build and 30 World3D exports verified. WPF and OpenTK package contents checked for both architectures. Runtime verified on Windows x64 only. Blazor and standalone Wasm package-only Isles ran in Chrome with Add3DEnableWorld. Standalone game host should call StartLoop after first draw.

Add3D Alpha branch only. C# World3DGl.PollShaderWarmup(width, height, camera, transforms, seconds, msaa, screenReflections) works on Android Vulkan, Windows GL and browser WebGL2. Supply 1 matrix per copy. Vulkan uses frame visibility. GL prepares scene programs without filtering by camera, pose or MSAA. Prefer SkiaWorld3D.WarmUpAsync before first paint. Add3D Alpha Metal integration. MAUI iOS and Catalyst need WorldBridge pointing to matching native bridge at build time. Without bridge Apple packages omit World3D. Use frame overload of PollShaderWarmup to match MSAA. Mac agent verified MAUI combined draws and LOD on Catalyst and iOS simulator. Physical iPhone and Vulkan image equivalence unverified.

MAUI Apple NuGet on add3d-alpha includes GLSL translator for Model/Scene. World3D requires packing with Add3DWorldApple pointing to matching static XCFramework. Consumers retain buildTransitive assets. WorldBridge is for project references. Check dev/World3D-native.md and dev/Add3d-alpha.md for runtime limits. No plain macOS NuGet through Catalyst.

Errors in SkiaWorld3D (.NET preview 11.0.1-pre10). Mistakes in app code throw and say what is wrong: Build or Frame callback, empty scene, camera (finite, FovDeg above 0 and below 180, Near above 0, Far above Near, never straight up or down), a transform that is not a finite number. When the user's device cannot draw it (driver, GPU memory, a shader that does not build), one line goes to Super.Log, the 3D area stays empty, `World` is null and the rest of the canvas keeps drawing; the world is built again when the canvas gets a new GPU context. Put a 2D picture under the control if the page needs one there. WarmUpAsync reports the failure through its task. World3DGl used directly throws in both cases. A failing frame in a world with SetMaterialHooks throws too: check the hook source first.

A new GPU context means a new world, on every platform: `Build` runs again, so keep game state outside of `Build`. States from `PrepareState` belong to the old world, `IsStateReady` answers true for them and the app makes its change as usual.

Android without Vulkan (.NET preview 11.0.1-pre10). SkiaWorld3D draws on the OpenGL ES canvas a device without working Vulkan gets, also with `UseVulkan = false`, and when Vulkan fails while the app runs. The choice is automatic. It needs an accelerated canvas; on a software one it logs once and `WarmUpAsync` ends with PlatformNotSupportedException. Tested on one phone.

DrawnUi.Net.World3D.Metal on add3d-alpha supports direct offscreen World3D on net10.0/osx-arm64. Host owns Metal device, queue and presentation. Pack with Add3DWorldOsxArm64 pointing to matching dylib. Keep separate from OpenTK add-on due to duplicate shared types. No SkiaWorld3D control or Model/Scene renderer in this package. See dev/World3D-native.md. Mac agent verified isolated M1 package consumer rendered with MSAA on and off and loaded packaged native binary. No public release.

Add3D Alpha frame preparation. GL and WebGL2 prepare frame-sized resources before shadow and scene draws. This keeps framebuffer validation from draining earlier passes in same frame during adaptive resize. Single-sample framebuffers are checked after depth attachment. MSAA still checks both resolve and multisample framebuffers. Profile resize callbacks separately from steady-state GPU time. No change to render scale, shader taps, sample count or effect quality.

## World3D mesh hierarchy (Alpha)

Register parent first. In Rust use `world.set_parent(child, Some(root))` or pass parent to `add`. Detach with `world.set_parent(child, None)`. Invalid edges return false. In C# call `world.SetParent(child, root)` during Build or on render thread and `world.SetParent(child, null)` to detach. Invalid indices, self-parenting and later parents throw ArgumentOutOfRangeException. Supply one transform per copy. Child retains its local matrix on attachment and detachment, so world pose may change. Parent visibility propagates to descendants. Hierarchy changes reset object motion history. Isles uses first hull panel as parent. Empty groups remain Rust-only. Rebuild matching bridge with `dui_world_parent_v1`.


### Static GLB and picking in World3D (in development, not in 11.0.1-pre10)

Checked so far on .NET 11 with a camera model and a textured vase: WPF, WinUI 3, OpenTK and MAUI on Windows x64, OpenTK on macOS (Apple silicon), Blazor WebAssembly in Chrome (WebGL2, mouse and emulated touch). Phones are not checked yet. Other platforms need a native library that carries the new calls. Released packages do not have this API: there, World3D takes mesh data, and `FromGltf` / `HitTest` belong to SkiaModel3D and SkiaScene3D.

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
- Import takes a self-contained GLB with opaque triangles and one UV set. A mesh without normals gets flat faces and a warning. Textures: PNG and JPEG on every platform; in .NET browser apps WebP is not read by this import, so convert WebP textures for the web. Skins, animations, morphs, blended or cutout materials and other required extensions are refused with a message. Models with animations go to SkiaModel3D or SkiaScene3D. Imported data lives as long as the world: hide a model with `SetVisible(model.Root, false)`.

Rust: `let model = world.import_glb(&bytes)?;` gives `root`, `parts` (`node`, `name`, `material`, `local`) and `warnings`; the start pose is already set on the nodes. `world.import_glb_copies(&bytes, 2)?` returns a `Vec` with one model per copy. `world.pick(x, y, aspect)` returns `Option<WorldHit3D>` with `node`, `triangle`, `point`, `uv`, `distance`.

### Adaptive target

World3D adaptive resolution (add3d-alpha, matching bridge export `dui_world_adaptive_v1`). Auto targets 0.5 × host refresh across adaptive presets. 60/90/120 Hz give 30/45/60 FPS. Target guides internal 3D scaling without capping presentation. Keep app scale limits and fixed modes separate. Browser uses measured animation callbacks, so reported rate may differ from panel maximum. Unknown refresh defaults to 60 Hz. Rust `Resolution::auto_target_fps(hz)` gives target. Use `world.set_quality(Quality3D::default())` once for automatic quality, `Quality3D::Full` for fixed. Native iOS including iPad defaults to mobile, Mac Catalyst to desktop. C# hosted controls opt in with `view.AdaptiveResolution = true`, optional `view.DisplayRefreshHz` override (null restores host detection, WPF reads primary display at startup), `MinimumScale` / `MaximumScale` default 0.55 / 1. Read `CurrentScale` for diagnostics. Direct C# rendering calls `world.SampleResolution(refreshHz, frameMilliseconds, minimum, maximum)` once per rendered frame and multiplies both render dimensions by returned scale once. Pass 0 ms to reset to maximum. Bounds satisfy 0.25 ≤ minimum ≤ maximum ≤ 1. Avoid double scaling or sampling during shader preparation.

### World3D sample count

Edge smoothing defaults of SkiaWorld3D: `Msaa` on, `Smaa` off (`bool?`, null means off). Both can be on together.

Local Alpha source after pre3. Use matching native bridge. Earlier bridges treat 2 as legacy on and may allocate 4×. Keep resolution controls independent.

```csharp
scene.Msaa = true;
scene.MsaaSamples = 2; // SkiaWorld3D, set before warm-up
// Direct rendering instead of hosted control
world.MsaaSamples = 2; // World3DGl, render thread, pass msaa: true
```

```rust
world.msaa = true;
world.msaa_samples = 2;
```

Default ceiling is 4. C# accepts 2 or 4. Turning MSAA off forces single sampling and preserves configured ceiling. If exact 2× is unavailable, use 1×. Never round 2× up to 4×. Requested count does not report actual hardware sample count. Applies only to main pass. BV8800 Vulkan reports color and depth mask 13 (1×, 4×, 8×), so 2× falls back to 1×.

### World3D material emission

**Local test packages 1.11.0.10-pre3.msaa.2** bundle both MSAA and emission bridges for Windows x64/ARM64, Android ARM64, iOS device and simulator ARM64, Mac Catalyst ARM64, and .NET 10/11 browser targets. Use matching Add3d package on every head. Keep base packages at pre3. No manual native copy. WPF x64 and Blazor .NET 10 passed runtime checks. Other targets verified at package level only.

**Local NuGet 1.11.0.10-pre3** exposes this method wherever `World3DGl` exists. Only Android ARM64 and Windows x64 include matching native symbol `dui_world_emissive_v1`. Skip setter on Windows ARM64, iOS, Mac Catalyst, Blazor and Web until matching bridges ship. Guard calls at compile time for older packages. An emissive map alone leaves default emission at zero.

Use linear RGB and nonnegative strength. Standard shader adds RGB × strength × emissive texture RGB before exposure and tone mapping. Without texture, full surface emits. Strength above 1 is valid. Zero turns emission off without removing texture. Values replace previous emission. All copies sharing material change together. Use separate materials for independently controlled lights. Emission alone does not create bloom or light nearby objects.

```csharp
// World3DGl on render thread, including SkiaWorld3D.Build callback.
// Optional texture, with white multiplier for original colors
world.SetMap(index, World3DGl.Map.Emissive, texture, repeat: false);
world.SetEmissive(index, Vector3.One, strength: 1.5f);
// Replace multiplier with warm tint
world.SetEmissive(index, new Vector3(1f, .6f, .2f), strength: 5f);
world.SetEmissive(index, Vector3.One, strength: 0f); // off
```

```rust
world.material_mut(material_id).set_emissive(Vec3::new(1., 0.6, 0.2), 5.)?;
```

C# strength defaults to 1. For textured emission, bind `World3DGl.Map.Emissive` with `SetMap` and use `Vector3.One` for untinted texture. Default emission is zero. Negative or nonfinite inputs and overflowing products are rejected without changing material.

### Adaptive timing

Local Alpha requires matching bridge with `dui_world_adaptive_timing_v1`. Downshift after 250 ms of sustained overload. Increase by 5 percentage points after 6,000 ms of consecutive recovery windows. Each increase starts fresh. No frame-count thresholds or separate retry timer. Slow, neutral or interrupted timing breaks recovery. Ignore pauses over 250 ms and reset accumulated timing. Auto FPS target and scale limits are unchanged.

```csharp
// Hosted SkiaWorld3D. Use same property on direct World3DGl on render thread.
view.AdaptiveTiming = new AdaptiveTiming3D(DownshiftMs: 250f, UpshiftMs: 6000f);
view.AdaptiveTiming = new AdaptiveTiming3D(); // restore defaults
```

```rust
use drawnui_add3d::world::AdaptiveTiming3D;
world.resolution.set_adaptive_timing(AdaptiveTiming3D {
    downshift_ms: 250., upshift_ms: 6000.,
})?;
```

Both values must be finite positive milliseconds. Changing delays clears timing history and preserves current scale. Same delays apply with density-aware sizing. Keep feeding actual elapsed intervals to controller. Fixed rendering skips adaptation.


### Density-aware resolution (Add3D Alpha)

Opt in per adaptive preset. Example values below illustrate policy and do not set universal quality defaults.

```rust
use drawnui_add3d::world::Density3D;
let r = &mut world.resolution;
r.minimum = 0.25;
r.maximum = 1.0;
r.density = Some(Density3D { pixels_per_point: 1.65, pixel_budget: 1_300_000 });
```

```csharp
view.AdaptiveResolution = true;
view.MinimumScale = .25f;
view.MaximumScale = 1f;
view.Density = new Density3D(1.65f, 1_300_000);
```

Use physical 3D viewport dimensions before adaptation. Initial scale is min(1, target pixels per point / rendering scale, sqrt(pixel budget / viewport area)), within manual limits. Auto can recover above starting density up to pixel budget and Max. Min wins if it exceeds budget. Equal bounds pin scale. Changes in area, density or limits reseed sizing. No HUD scaling. Rust density replaces legacy reference and minimum pixel settings while active. Set after set_quality. Fixed modes ignore policy. Clear with None or null.

Hosted controls read rendering scale. Direct Rust callers use r.update_viewport(width, height, rendering_scale) before r.sample(ms). Direct C# uses world.SampleDensityResolution(hz, ms, width, height, renderingScale, policy, minimum, maximum) with matching dui_world_density_v1 bridge. Use 0 ms to restart and multiply dimensions by returned scale once. With global RenderScale below 1, pass already scaled dimensions and matching pixels per point. Automatic GPU budget calibration remains separate.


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

## Night scenes with World3D (Rust, Add3D Alpha)

- **Count spot lights in the 12.** The surface shader takes 12 lights in total, spot lights first, then point lights in the order given; the rest are left out and the console says so once ("World3D: 1 spot + 12 point lights asked, 12 drawn"). Read that line after every light you add. Let two lights that never matter together share a place (a rim light steps aside while a flash is on), and fade a shared place through zero when it moves from one subject to another.
- **Fill light for a dark subject on a wet road:** put a small point light just above the ground, close to the subject's front. It lights the front from below and its reflection on the road reads as the subject's own lamp mirrored in the water. A light at chest height leaves a loose bright patch on the road instead.
- **Volumetric fog over close cards** (drops on a lens, a window frame): these sit nearer than the fog's `Start`, so they stay clear. Check them again after changing it.
