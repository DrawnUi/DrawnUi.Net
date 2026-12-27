# Add3D feature register

Reviewed 2026-12-23 · Lead3D · Public package and branch audit

Christmas 2026 NuGets are public previews. Add3D Alpha has not shipped. React supports embedded models and scenes. React World3D is outside release scope by design. Use Rust for full World3D on web.

Preview baseline · [NuGet 11.0.1-pre1](https://www.nuget.org/packages/DrawnUi.Maui.Add3d/11.0.1-pre1) across 5 heads plus [OpenTK 11.0.1-pre3](https://www.nuget.org/packages/DrawnUi.OpenTk.Add3d/11.0.1-pre3). Compared 454 public signatures across 18 World3D assemblies, excluding platform constructors. Matched required World3D imports against packaged libraries by host. Static checks do not establish runtime behavior. Older performance and smoke results below belong to earlier builds unless specified.

Source beyond packages: DrawnUi.Net add3d-one-native c5ba282a1, DrawnUi.Rust macos-gl 6981e9a and release-prep-alpha1 8334fab. Rust branches diverge. See [Alpha audit](Add3d-alpha.md), [native bridge](World3D-native.md) and [model and scene checks](Add3d-parity.md) for historical evidence.

## Reading the register

- **Core** means established functionality in source. **Alpha** means development implementation. **Local** includes work outside current pushed Alpha snapshot. **Sample** means app code demonstrates a result. **Open** means requested scope remains unverified or incomplete.
- Rust and C# columns give implementation names or bounds. A dash means no matching entry confirmed in that renderer. Check “Evidence and limits” before marking a case ready. Host checks do not certify every effect.
- World3D draws custom worlds. Model and Scene target assets and embedded objects. Their passes and depth buffers are separate. React embedding does not imply World3D support.
- Update rows in same change as implementation or verification. Record API, renderer, status, host and limit. Run build-add3d-register.py and check-add3d-api.ps1. Notify docs-drawnui and drawnui-demo of changed rows. Reconcile case labels before estimating missing work.

## World3D

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Scene construction | Alpha | World3D, Mesh3D | SkiaWorld3D, World3DGl.Add | Coast and Isles. Upload geometry once and update poses. |
| Node hierarchy | Alpha | World3D.add, group, set_parent | World3DGl.SetParent, AddGroup | Register parent first. Isles hull carries child meshes. Checked on WPF, Blazor, BV8800 Vulkan, M1, Catalyst, iOS Simulator and iPhone 16 Pro. C# transform-only groups (dui_world_group_v1): OpenTK GL test on add3d-one-native; other hosts not run yet. |
| Camera | Alpha | Camera3D | SkiaWorld3D.Camera | Perspective on both. Do not assume all Rust projection options are exposed. |
| Horizontal mirror visibility | Alpha | WorldFeatures3D::SEA_MIRROR, active_mirror | WorldFeatures3D.SeaMirror, MirrorY, SetReflected, MirrorBatches | Retains target while hidden. Independent of selective planar. Historical mask 262143 preserves mirror. OpenTK Christmas 36 → 0 → 36 mirror batches. Android ARM64 and WebAssembly exports verified, runtime checks pending. Metal untested. |
| SMAA | Alpha | World3D.smaa | SkiaWorld3D.Smaa, World3DGl.Smaa | In 11.0.1 previews. GL/WebGL2 only there. On world3d-gaps also Vulkan and Metal, and on by default when no real MSAA samples are drawn; Smaa = false draws without smoothing. |
| Shadow filtering | Alpha | set_shadow_samples, World3D.shadow_samples | Add3dSettings.ShadowSamples and per-view ShadowSamples | Source only in audited set. Auto or 1, 4, 9, 16 taps. World3D defaults to 4. Sample count adjusts filtering quality independently of map size and MSAA. Requires matched bridge. Include GL grid compile fix 6981e9a and Metal pipeline key fix 529bd41 before packaging. |
| MSAA ceiling | Alpha | World3D.msaa_samples | SkiaWorld3D.MsaaSamples, World3DGl.MsaaSamples | 2 or 4, off overrides. In 11.0.1 previews. Earlier WPF and Blazor tests passed, Chrome confirmed 2× color and depth. Hardware without 2× falls back to 1×. |
| Material emission | Alpha | Material3D::set_emissive | World3DGl.SetEmissive | Linear RGB × strength × optional map. Found matching export across all 6 audited 11.0.1 packages. Earlier 1.11.0.10-pre3 limits no longer apply. |
| Adaptive timing | Alpha | Resolution::set_adaptive_timing | SkiaWorld3D.AdaptiveTiming, World3DGl.AdaptiveTiming | 250 ms down, 6000 ms up. Elapsed time only. Requires dui_world_adaptive_timing_v1. Runtime dogfooding pending. |
| Effect switches | Alpha | World3D.set_disabled_features | SkiaWorld3D.DisabledFeatures, World3DGl.DisabledFeatures | [19 flags](World3D-native.md#world3d-effect-switches), including opt-in GL/WebGL2 SMAA. OpenTK Windows tests and Christmas live off/reset. Requires matching bridge. |
| Smooth scene changes | Alpha | World3D prepare_state | SkiaWorld3D.PrepareState, World3DGl.PrepareState, IsStateReady | Gets a coming weather, time of day or quality ready while the scene keeps drawing. In the background on Android Vulkan only; other platforms report ready at once. BV8800, .NET, small street dry to rain: longest frame 259 ms at once, 31.6 ms prepared. Branch world3d-gaps, Rust 76da95d. |
| Specialized shaders | Alpha | World3D specialized_shaders | SkiaWorld3D.SpecializedShaders, World3DGl.SpecializedShaders | Opt-in. BV8800, .NET, same street: about 1.5 ms less per frame, pictures differ by 1 step of 255 at most. Metal only on Rust branch metal-ahead. |
| Visibility distance | Alpha | visibility_distance, render_camera | SkiaWorld3D.VisibilityDistance, World3DGl.VisibilityDistance | Main depth and bounded sea mirror culling. None or null resets. No automatic fog, LOD, shadow or probe distance change. WPF, Blazor, MAUI Vulkan, M1 desktop, Catalyst, iOS Simulator, iPhone 16 Pro and Coast 134 checked. |
| Distance LOD | Alpha | Node.set_distant_lod | SetDistantLod, ClearDistantLod | Coast vehicles and bridge. Android MAUI Vulkan fixture 396 → 24 → 396 triangles. App chooses meshes and transition distances. |
| Mesh visibility and copies | Alpha | Node.visible, instanced batches | SetVisible, Add, Transforms | Hidden LOD templates supported. Device budgets depend on content. |
| Adaptive resolution | Alpha | Quality3D, Resolution::auto_target_fps, Density3D | SkiaWorld3D.AdaptiveResolution, Density, World3DGl.SampleResolution / SampleDensityResolution | Auto targets half refresh. Optional density and pixel budget need dui_world_density_v1. Legacy Auto uses dui_world_adaptive_v1. Density verified on Mac Metal (Rust and C#), iPhone Metal (Rust startup), WPF bridge and Blazor. Fixed resolution remains available. |
| Shader preparation | Alpha | warm_up_shaders, shader_warmup | WarmUpAsync, PollShaderWarmup | Coast WebGL2 uses parallel completion where available. Other contexts can block. No guarantee for future variants. |
| Frame diagnostics | Alpha | Stats | World3DGl.Stats | Visible meshes, batches, triangles and passes. Use separate GPU timers for elapsed cost. |
| Physical surfaces | Alpha | Material3D | SetSurface, SetMap, SetTint | Metal and roughness maps, normals and material tint. |
| Layered clear coat | Alpha | set_clearcoat | Add parameters coat, coatRoughness | Coast paint and WPF smoke. Scalar layer. |
| Environment maps | Alpha | environment_hdr | SetEnvironmentHdr, SetEnvironmentLight | HDR environment separate from moving local reflections. |
| Local zones and reflected strips | Alpha | set_local_environment, ReflectedStrip | World3DGl.SetLocalEnvironment, LocalEnvironment3D, ReflectedStrip3D | GL and WebGL2 only in both engines; Vulkan and Metal ignore it. C# OpenTK GL test on add3d-one-native. Tunnel geometry belongs to Coast. |
| Reflection probes | Alpha | set_reflection_probe | SetProbe | Budgeted cube faces. Probe approximation does not guarantee correct per-object reflection. |
| Planar reflection | Alpha | set_planar_reflection | SetPlane | Selected geometry on horizontal plane. Separate Rust sea mirror uses mirror_y. |
| Screen-space reflections | Alpha | screen_reflections | ScreenReflections, SetReceiver | Wet road in Coast. Depends on visible depth and screen coverage. No hidden-object guarantee. |
| Wet materials | Alpha | set_wetness | SetWetness | Wear alpha drives roughness, darkening and normal response. Coast supplies puddle mask. |
| Sun and shadows | Alpha | shadow, sun_direction | SetLighting | Directional shadow map. Independent shadow frustum. |
| Point lights and glow | Alpha | set_point_lights, add_glow | SetPointLights, AddGlow, SetGlowTints | Up to 12 points on standard metallic-roughness materials. Glow has separate distance controls. No clustered city scale. |
| Height haze and shafts | Alpha | Atmosphere | SetLighting, SetEnvironmentLight | Analytical haze and sampled sun shafts. Check shadow availability. |
| Volumetric fog | Alpha | VolumetricFog3D | SetVolumetricFog | Coast and Isles. Sampled volume, configurable distance and steps. Distinct from screen glow. |
| Bloom, grading and depth of field | Alpha | PostProcessing3D | SetPostProcessing | Use FocusDistance, FocusRange and BlurPixels for focus. Fixed effects differ from Model/Scene custom pass chain. |
| Camera and object blur | Alpha | shutter, set_object_motion | SetShutter, SetObjectMotion, ResetMotionHistory | Reset on cuts. Coast passing car verified on WebGL2. Custom wing path excluded in that test. |
| Rain | Alpha | Rain3D, add_rain | AddRain, SetRainState | Rain field. Road ripples and paint deposits are separate sample effects. |
| Particle emitters | Alpha | ParticleSystem3D | AddParticles, SetParticleState | Coast spray, sparks and smoke. Isles spray. GPU particles do not imply fluid simulation. |
| Ribbons and trails | Alpha | World3D.ribbon | World3DGl.AddRibbon, UpdateRibbon | Tapered strips, double-sided. C# OpenTK GL test on add3d-one-native; Vulkan, Metal and browser not run for C#. Separate from Model/Scene lines. |
| Terrain scatter | Alpha | Scatter2D | Scatter2D, ScatterPoint | Same points as Rust for the same seed (85b9c211c). Repeatable placement and exclusion filters. App owns terrain and species. |
| Cutout foliage | Alpha | decode_with_alpha, with_alpha_coverage | Texture3D.DecodeWithAlpha, SetSurface alphaCutoff | Coast woodland masks and coverage mipmaps. C# far-coverage test on add3d-one-native (761bb3e5b). Check backend shadow quality and wind separately. |
| Material hooks and UV decals | Alpha | MATERIAL_DECAL, MATERIAL_SURFACE | World3DGl.SetMaterialHooks, SetUniform, Map.Decal | Coast graphics and deposits. C# tests on add3d-one-native (1569cc0df). Arbitrary projected decals are separate scope. |

## Model and Scene

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Embedded glTF models and scenes | Core | SkiaModel3D, SkiaScene3D | SkiaModel3D, SkiaScene3D | Also exported by React. Includes procedural shapes, model animation and basic picking. |
| Material images and touch | Core | set_material_image | SetMaterialImage, HitTest | Product screen texture swaps and part interaction. Live UI input forwarding remains separate. |
| Cross-model attachment | Alpha | attach | SkiaScene3D.Attach | Attach child to named object or node. Product assemblies and keychain links. |
| World-space instances | Alpha | Scene instances | AddInstances, MeshInstance3D.World | Rigid single-primitive batches. Per-copy selection and glass require different handling. |
| Clear coat | Alpha | set_material_clearcoat | SetMaterialClearcoat | Product lacquer. Scalar strength and roughness. |
| Brushed finish | Alpha | set_material_anisotropy | SetMaterialAnisotropy | Scalar strength and rotation. No general direction texture claim. |
| Thin glass | Alpha | set_material_transmission | SetMaterialTransmission | Screen copy and refraction. No nested glass or water simulation guarantee. |
| Selection outline | Alpha | set_selection_outline | SkiaScene3D.SetSelectionOutline | Object or part targeting in both engines. C# OpenTK GL test; Vulkan and Metal code in 4e637c896, compiled at integration, not run on device. |
| Depth of field and custom passes | Alpha | set_depth_of_field, set_post_chain | DepthOfField, PostChain3D | Atelier desktop and web. C# reads both on OpenGL, WebGL2 and Metal. Android Vulkan skips both in 11.0.1-pre10, port on branch add3d-vulkan-post not yet drawn on a device. Rust Vulkan and Metal skip both, port pending. |
| Material shaders | Alpha | set_material_color_shader | SetMaterialColorShader | Shared shader hooks. Verify translation and runtime separately. |
| Animated shape keys and clip posing | Alpha | glTF morph animation | PoseAt | GL and WebGL2 evidence. Up to 8 morph targets on documented path. |
| External glTF resources and variants | Alpha | glTF loading | FromGltf, ModelFromGltf, VariantNames | Resolve URIs against explicit asset allowlist. |
| Meshopt and Basis textures | Alpha | Meshopt built in, feature ktx2 | Meshopt in the Add3D packages, KTX2 through DrawnUi.Add3d.Ktx2 | Compressed strap shown on iPhone 16 Pro, Windows and Linux (WSL, software GL) on world3d-gaps with Rust 76da95d. Android, browser and macOS libraries built, not run with it. Draco remains open. |

## Sample effects and open work

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Reflective water | Sample | Coast sea | Isles water | Surface reflection and animated detail. General ocean system remains open. |
| Wake, foam and spray | Sample | Coast spray | Isles RecordWake, SetParticleState | Authored trail and particle effects. Separate from hydrodynamic interaction. |
| Weather and night driving | Sample | Coast | Isles conditions | Separate rigs. Snow tracks, beams and car deposits belong to Coast. |
| Dense vegetation | Sample | Coast woodland | Isles palms | Actual assets, density and performance vary. No mobile guarantee for every scene. |
| Spectrum ocean and underwater transition | Open | — | — | Shoreline depth foam, physical buoyancy, sloshing, caustics and underwater continuity need separate work. |
| Continuous world streaming | Open | — | — | Culling and distance LOD do not load or release world chunks. |
| Clustered lights and dynamic GI | Open | — | — | Bounded local lights and probes cover different use cases. |
| Gaussian splat viewer and portals | Open | — | — | No verified reusable end-to-end viewer, sorting, portal traversal or streaming. |
| Live UI on interactive mesh | Open | — | — | Texture replacement and hit testing are building blocks. Verify event mapping and gesture ownership. |
| Draco import | Open | — | — | Keep separate from Meshopt and Basis. |

## Host evidence

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Published World3D API | Alpha | Native exports | 454 matching public signatures | 18 platform assemblies across 6 NuGet packages. Includes AddGroup, AddRibbon, SetLocalEnvironment, SetMaterialHooks, SetEmissive, MsaaSamples, Smaa, AdaptiveTiming and visibility controls. Platform-neutral MAUI targets excluded. |
| Browser WebGL2 | Alpha | Coast | Blazor and standalone Wasm | Both browser hosts exercised. Visibility measured in Blazor Isles at 260 with configured far 500. |
| Windows x64 | Alpha | OpenGL | WPF, MAUI Windows, OpenTK, WinUI 3 (local, branch winui-add3d) | WPF visibility and reset passed. WinUI 3: whole 3D gallery and a World3D scene with warm-up and resize drawn from source and package. WinUI 3 ARM64: library built from c11765d (as x64), in local 1.11.0.10-winui2, files checked, not run on an ARM PC. Open on x64 and ARM64: drawnui_add3d.dll imports VCRUNTIME140 / MSVCP140 (Skia built with the dynamic C runtime), so a PC without the Visual C++ redistributable is expected not to load it (from the import table, not run on a clean PC). MUST FIX before any 3D release: pack msvcp140.dll, vcruntime140.dll (x64 also vcruntime140_1.dll) from the newest Visual Studio redist into runtimes/win-x64/native and runtimes/win-arm64/native of every Windows Add3d package, then start it on a Windows without the runtime (sandbox or clean PC). No new Skia needed. Before the alpha: merge winui-add3d, pack DrawnUi.WinUI.Add3d under the Add3D number (11.0.1-preN). |
| Android Vulkan | Alpha | WorldCheck | MAUI .NET 10 and 11 | Public 11.0.1-pre1 ships World3D for arm64-v8a. c5ba282a1 adds packaging inputs for 3 additional ABIs. Verify actual archives and device runs before claiming support. |
| Apple Metal | Alpha | M1 Coast reported | AppKit, Catalyst, iOS Simulator, iPhone 16 Pro | Visibility draws 2 → 1 → 2 on all 4. iPhone Debug and Release passed parenting, LOD, 10/10 warm-up and combined effects with 0 Metal validation errors. Fixed-size AppKit window on M1. Intel Mac pending. |
| Desktop OpenGL | Alpha | macos-gl | OpenTK | Use 11.0.1-pre1 for macOS ARM64/x64. Use 11.0.1-pre3 for Linux x64. Both include Windows x64/ARM64. OpenTK pre3 omits macOS. Packaging verified, runtime not rechecked. |
| React embedding | Core | — | — | SkiaModel3D and SkiaScene3D only. React World3D is intentionally outside Alpha scope. Use Rust for full web worlds. |

## Evidence map

- World3D API · Rust drawnui-add3d/src/world.rs and src/world modules. C# [World3DGl.cs](../src/SharedAdd3d/World3DGl.cs) and [SkiaWorld3D.cs](../src/SharedAdd3d/SkiaWorld3D.cs).
- Model and Scene · Rust src/layer.rs and src/render. C# [Finishes3D](../src/SharedAdd3d/Finishes3D.cs), [PostChain3D](../src/SharedAdd3d/PostChain3D.cs) and [scene composition](../src/SharedAdd3d/SkiaScene3D.Spatial.cs).
- Examples · Rust drawnui-add3d/examples/coast. C# [Isles](../src/Shared/Samples/Isles). Review actual sample code before promoting effects to library features.
- Checks · 158 Rust tests passed. 394 public World3D signatures matched in 14 managed builds with Apple feature enabled. These counts cover API shape and selected tests, not full runtime parity.
