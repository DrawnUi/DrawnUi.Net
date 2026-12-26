# Windows Add3D parity checks

### C# parity work, local development 2026-12-19

DrawnUi-add3d-day branch add3d-daylight. SkiaModel3D.FromGltf(bytes, resolve, variant) and SkiaScene3D.ModelFromGltf(name, bytes, resolve, variant) call synchronous Func<string, byte[]> once per distinct external URI. Omit variant for default. Resolve from explicit asset allowlist. Never pass arbitrary model paths directly into file or network APIs. Load before drawing. GL and WebGL2 support COLOR_0, sparse accessors, cubic TRS and up to 8 POSITION/NORMAL/TANGENT morph targets via shared DUI_MORPH shader. SkiaScene3D.PoseAt(objectName, clipName, seconds) clamps and holds main clip. Play or Hold resumes. See Atelier strap Fit and Flex. GL morph data uses vertex texture unit 17. Animated surfaces skip automatic batching and simplification. CPU picking uses posed positions.

For rigid single-primitive batches use scene.Camera and scene.AddInstances(name, model, [MeshInstance3D.World(matrix), ...]). Matrices follow System.Numerics row-vector convention. Positive determinant affine transforms only. batch.SetTransforms(span) replaces equal-size transform block. Keep world and field copies separate. No per-copy selection. Vertex colors, mixed UV streams, morphs and glass require ordinary objects.

EXT/KHR Meshopt is read by the native Add3D library itself (browser: with Add3DEnableWorld=true). KHR_texture_basisu textures come with the package DrawnUi.Add3d.Ktx2, same version as the Add3D package, no code to write: on Android and desktop it adds the small library drawnui_codecs, in the browser and on Apple devices it links the Add3D library with the decoder in it. Level 0 only, ETC1S or UASTC LDR subject to decoder limits, expanded to RGBA8. Desktop Atelier can include compressed fixture through CodecBridge build property. Browser uses ordinary strap.gltf and JPEG. Draco absent.

World3DGl is an experimental GL binding for Windows and web. Requires matching drawnui_add3d.dll from Rust web-seo with net-world feature. Create and dispose on render thread while original GL context is current. Add meshes once, retain matrix array, call Render once per frame. Returned GPU-backed SKImage is borrowed until next render or disposal. No native texture ownership transfer. SetLighting controls shadows and atmosphere. SetMap and SetWetness drive surface response. SetReceiver, SetPlane and SetProbe configure selected reflections. Pass screenReflections true for planar receivers. Stats exposes pass counts. Blazor bridge exercised in Isles. Metal and Vulkan remain unverified for this binding. Existing SkiaModel3D and SkiaScene3D use managed renderers. See dev/Add3d-parity.md in .NET checkout.

## Build and test

Start PowerShell in .NET checkout. Set $world to DrawnUi.Rust web-seo root and $assets to DrawnUi.Rust-bench add3d-vulkan root. Use each repo's matching Skia binaries. Local paths and Cargo dependencies must match checkout.

    $dotnet = (Get-Location).Path
    Push-Location "$world/drawnui-add3d"
    try {
        $oldPanic = $env:CARGO_PROFILE_RELEASE_PANIC
        $env:CARGO_PROFILE_RELEASE_PANIC = "unwind"
        cargo rustc --release --lib --features net-world --crate-type cdylib
        if ($LASTEXITCODE) { throw "World3D build failed" }
    } finally {
        $env:CARGO_PROFILE_RELEASE_PANIC = $oldPanic
        Pop-Location
    }
    cargo build --release --manifest-path "$assets/dev/net-codecs/Cargo.toml"
    $worldDll = "$world/target/release/drawnui_add3d.dll"
    $codecs = "$assets/dev/net-codecs/target/release/drawnui_codecs.dll"
    $env:WORLD3D_TIMINGS = "$dotnet/bridge-timing.txt"
    dotnet test src/OpenTk/Tests/DrawnUi.OpenTk.Add3d.Tests -c Release "-p:WorldBridge=$worldDll" "-p:CodecBridge=$codecs"
    dotnet run -c Release --project src/OpenTk/Samples/AtelierOpenTk "-p:CodecBridge=$codecs"

Bridge tests use hidden OpenTK context. Pass both properties to include 3 optional cases. Timing uses 60 warm-up frames and 300 measured frames with moving hand, 14 copies at 1280×720 without MSAA, final GPU drain. Managed allocation counter covers calling thread only. This excludes display presentation and full control tree.

## Binding boundary

    using var world = new World3DGl(gr);
    world.Add(Mesh3D.Cylinder(.94f,.08f),new Vector3(.03f,.04f,.06f), metallic:.4f,coat:.85f);
    var transforms = new[] { Matrix4x4.Identity };
    var camera = new Camera3D(new Vector3(0,1.8f,2.2f),Vector3.Zero,45,.05f,100);
    // On each paint, before world disposal
    var image = world.Render(1280,720,camera,transforms);
    canvas.DrawImage(image,0,0);

Keep world alive across frames. Dispose before context teardown. Batch indices come from Add return value. Texture slots belong to whole group. Changing selected probe invalidates its faces. Shader state and native resources remain in Rust. No per-object callback or framebuffer readback during normal rendering.

Implementation is local. Do not claim package availability, cross-platform bridge parity or performance equivalence to Three.js.

## World3D local lighting

C# World3DGl (Blazor WebGL2 verified locally) requires matching net-world build. SetPointLights(ReadOnlySpan<PointLight3D>) replaces up to 12 valid world-space lights in priority order. Use PointLight3D(position, linearRgb, intensity, radius) and SetPointLights([]) to clear. Point shading applies only to standard MetallicRoughness, including custom compositions. AddGlow(localPosition, new Glow3D(color), parent) returns independent glow handle. Omit parent for world space. SetGlowTints(first, tints) updates contiguous handles with Vector4(linearRgb, intensity). Zero intensity hides glow. Reuse arrays. See src/Shared/Samples/Isles/NavigationLights.cs. Rebuild bridge before use. Native OpenTK lighting runtime unverified.

**DrawnUI Add3D parity rule.** Optimize Rust first. Include matching public C# API and bindings in same feature change. Rebuild matching native or WASM bridge and exercise actual C# sample before calling feature complete. Update skills and docs and notify docs-drawnui immediately. Report blockers and untested hosts explicitly. Other platform rollout can follow separately.

## World3D post-processing and particles

Local GL / WebGL2 implementation. Rebuild matching net-world archive with BuildWorld.ps1 before publishing Blazor. Separate from SkiaModel3D / SkiaScene3D PostChain3D and Particles3D. No Metal or Vulkan post-processing support claimed.

- Rust World3D.post_processing = Some(PostProcessing3D { bloom: 0.23, saturation: 1.1, ..Default::default() }). C# World3DGl.SetPostProcessing(new PostProcessing3D(Bloom: .23f, Saturation: 1.1f)). None / null or neutral values bypass processing. Threshold uses peak display channel in 0..1. Quarter-width and quarter-height bright pass, full-size composite after motion and before HUD. Display-referred RGBA8, no recovery of clipped HDR highlights. Exposure in stops, contrast and saturation neutral at 1, RGB balance neutral at white.
- BlurPixels (Rust blur_pixels) enables depth of field up to 16 render pixels. FocusDistance and FocusRange are eye-space world units. Depth comes from opaque geometry, reused from SSR when enabled. Translucent layers do not supply separate depth. 12-tap depth-aware gather is approximate. Avoid enabling by default on constrained GPUs. No CPU frame readback.
- Rust World3D.add_particles(parent, origin, ParticleSystem3D { ..Default::default() }) returns Result<NodeId, _>. C# World3DGl.AddParticles(origin, settings, parent) returns separate emitter index, outside Transforms. Supply 1..16384 particles, deterministic seed, spawn half-extent, velocity and random half-spread, acceleration, lifetime in seconds, start/end diameter in world units, aspect (height/width), display RGBA and optional additive blending. Local-space GPU trajectories repeat. Each visible emitter uses 1 indexed draw. Depth tested, no depth writes, particle sorting, collision or history. Moving parent moves existing particles too.
- Use set_particle_state / SetParticleState(handle, position, seconds, opacity) with simulation time. Negative time follows world clock. Zero opacity hides emitter. Create once in Build. SetTint(index, rgba) updates linear instance tint (Rust node.tint). SetEnvironmentLight(intensity, haze, sunHaze) after SetLighting scales reflections and colors active atmosphere (Rust environment_intensity, atmosphere.color and sun_color).
- See C# src/Shared/Samples/Isles/Conditions.cs for weather, time, bow spray and rain. Exercise paused toggles, portrait resize, MSAA and SSR off/on. Test GPU cost at fixed resolution. No publication or native device validation implied.

## Camera-relative object motion blur

World3D GL / WebGL2. Rust set_object_motion(root, true) selects opaque rigid subtree. Nearest marked ancestor supplies motion, so animated wheel rotation stays in existing material. C# World3DGl.SetObjectMotion(index, true) selects mesh instance by transform index. Rust shutter and C# SetShutter(seconds) set exposure, capped at elapsed frame duration. Zero disables blur. Call reset_motion_history() / ResetMotionHistory() on camera cuts, scene swaps and teleports. Set SkiaWorld3D.SimulationTime for paused or fixed-step scenes. Keep steady motion across frames. Invalid dt (<= 0.1 ms or >= 100 ms), large jumps, new roots and target resize suppress history.

Previous view-projection times previous root times inverse current root reprojects visible points. Depth-equal redraw on selected standard-vertex surfaces uses bounded 7 taps with depth rejection, before transparent overlays. No extra blur on custom vertices, transparent, offset or billboard materials. Uses SSR source where present, otherwise resolves opaque color and depth when needed. Does not extend silhouettes beyond current coverage. Unmarked scenery and heat haze retain existing motion pass. Mark moving objects separately from scenery. Inspect draw cost on target hardware. Regenerate offline shader packs for changed standard shaders. No Vulkan or Metal object blur support claimed.

## Volumetric fog in World3D

GL/WebGL2, perspective camera. Rebuild matching net-world bridge. Defaults off. Rust example

```rust
world.volumetric_fog = Some(VolumetricFog3D {
    density: 0.036, base_height: 0.42, height_falloff: 0.39,
    start: 6., distance: 135., steps: 16, divisor: 2,
    offset: Vec3::new(0., 0., -distance_travelled),
    ..Default::default()
});
```

C# example

```csharp
world.SetVolumetricFog(new VolumetricFog3D(
    Density: .036f, BaseHeight: .42f, HeightFalloff: .39f,
    Start: 6, Distance: 135, Steps: 16, Divisor: 2,
    Offset: new Vector3(0, 0, -distanceTravelled)));
```

- Set None / null to disable. Independent of Atmosphere / SetLighting analytical haze. Reduce baseline density to avoid double extinction. No automatic fade for interiors. Animate strength from 1 to 0 or clip start and distance. Distance is absolute cap from eye. No tail beyond cap. Steps clamp to 4–32. Divisor 2 halves each dimension. Larger divisors cost less detail.
- Density falls exponentially above base height. Moving 3D noise samples world position + offset − wind × world time. Scale is cell size in world units. Variation 0 gives uniform horizontal density. Supply offset only for floating origins or scrolling scenery. Bind simulation time (C# SkiaWorld3D.SimulationTime) so pause stops drift.
- Color and SunColor use linear RGB. Set LightScatter to 0 to skip local lights. Up to 12 registered World3D points contribute approximate in-scattering over visible ray chords. Glow sprites alone do not illuminate air. No volumetric shadow map or multiple scattering.
- Reduced RGBA8 volume integrates to nearest opaque depth using SSR depth if available. Composite with depth-aware upsampling after motion and before final grade. Applies to custom materials and translucent layers using underlying opaque depth, leaves HUD untouched. Thin edges can lose detail. Disable for orthographic cameras. Vulkan and Metal volume path unavailable. Keep analytical fallback there.

## World3D rain

Rust World3D.add_rain(center, Rain3D::default()) returns Result<NodeId, _>. C# World3DGl.AddRain(center, new Rain3D()) returns a rain handle independent of Transforms. Update with set_rain_state / SetRainState(handle, center, seconds, intensity, scroll, speed). Create once. Intensity zero hides emitter. Use simulation time, accumulated scene displacement toward +Z and corresponding speed. Stationary scenes use zeros for scroll and speed.

1 indexed draw per visible field. Wind uses XZ world units/second. Shutter controls streak duration in seconds. HalfWidth and HalfDepth bound footprint. Count includes descending and landing phases, 1–16384. Set RippleRadius to 0 to disable splashes and rings. Shader uses horizontal impact plane at center.Y and ordinary depth testing, without collision detection on arbitrary surfaces. Scope verified in Blazor WebGL2 only. See Isles/Conditions.cs. Rebuild matching net-world archive before testing.

## World3D Windows host coverage (development, 2026-12-20)

Use SkiaWorld3D in an accelerated canvas. Set HorizontalOptions and VerticalOptions to LayoutOptions.Fill or give explicit dimensions. Assign Build, Frame and Camera. Call WarmUpAsync while mounted and painting. WPF and MAUI Windows use host ANGLE ES 3 via dui_world_create_angle_v1. OpenTK Windows uses desktop WGL via dui_world_create_v1. Never create another GL context. Both require matching net-world bridge. Pack with -p:Add3DWorldWinX64=<absolute path to drawnui_add3d.dll> for Windows x64. Ordinary builds do not bundle it automatically. Blazor and standalone Wasm need matching Emscripten archive linked in app. No .NET World3D binding for Android Vulkan, iOS, Catalyst or Mac desktop in this revision. Existing model and scene controls have separate backend support.

WPF .NET 10 accelerated control passed frame, warm-up, resize and GPU readback smoke on Windows x64. MAUI Windows compiled only. On MAUI Windows, Frame is World3D callback and hides VisualElement.Frame. Confirm native runtime loading before claiming package support.

Add3D Alpha branch only. C# World3DGl.PollShaderWarmup(width, height, camera, transforms, seconds, msaa, screenReflections) works on Android Vulkan, Windows GL and browser WebGL2. Supply 1 matrix per copy. Vulkan uses frame visibility. GL prepares scene programs without filtering by camera, pose or MSAA. Prefer SkiaWorld3D.WarmUpAsync before first paint. Apple integration pending.
