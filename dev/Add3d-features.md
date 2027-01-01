# Add3D feature register

Reviewed 2026-12-21 · Lead3D · Development checkouts

Use this register to answer what exists, where it works and what is missing. For setup and measurements see [Alpha audit](Add3d-alpha.md), [native bridge](World3D-native.md), [model and scene checks](Add3d-parity.md) and Rust drawnui-add3d/WORLD3D.md. Rust and .NET refer to add3d-alpha working trees including local changes. Coast refers to web-seo and local builds. React refers to DrawnUi.React/add3d/src/index.ts. No row certifies package availability. Check exact release tag before writing installation claims.

## After the alpha, in this order

1. No frame waits for the driver: an app prepares exactly the programs its page draws with, also with shadows and for models with a skeleton (`ShaderSet` cannot name those two yet), and a loading screen keeps moving meanwhile. First start today, every program new to the driver: 3D watch on Intel with OpenGL 14 to 19 s, Slots page on iPhone 16 Pro single frames up to 675 ms in .NET and 133 ms in Rust. One proposal for .NET and Rust.
2. A shader the GPU refuses takes only its own objects away, the rest of the world keeps drawing.
3. WebP in World3D and in Rust's Texture3D: needs a decoder, measure the library size first.
4. World3D on Linux ARM64: the OpenTK package has the World3D library for x64 only. Needs a Skia archive and a build for ARM64.
5. macOS with OpenTK writes once per start "unit 0 ... is unloadable and bound to sampler type (Float)": one draw binds no usable picture on unit 0. Pictures are right on both check pages. Find which sampler and give it a 1 x 1 picture.

## Reading the register

- **Core** means established functionality in source. **Alpha** means development implementation. **Local** includes work outside current pushed Alpha snapshot. **Sample** means app code demonstrates a result. **Open** means requested scope remains unverified or incomplete.
- Rust and C# columns give implementation names or bounds. A dash means no matching entry confirmed in that renderer. Check “Evidence and limits” before marking a case ready. Host checks do not certify every effect.
- World3D draws custom worlds. Model and Scene target assets and embedded objects. Their passes and depth buffers are separate. React exports Model and Scene. No React World3D export was found. Do not infer React effects from Rust or C#.
- Update rows in same change as implementation or verification. Record API, renderer, status, host and limit. Run build-add3d-register.py and check-add3d-api.ps1. Notify docs-drawnui and drawnui-demo of changed rows. Reconcile case labels before estimating missing work.

## World3D

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Scene construction | Alpha | World3D, Mesh3D | SkiaWorld3D, World3DGl.Add | Coast and Isles. Upload geometry once and update poses. |
| Device failure | Local | logged once, nothing drawn | SkiaWorld3D: logged once, area empty, tried again on a new GPU context | App mistakes (camera, transforms, callbacks, empty scene) throw with their cause. World3DGl used directly throws for both. Unit tests with a forced failure; no real device failure seen yet. |
| Node hierarchy | Alpha | World3D.add, group, set_parent | World3DGl.SetParent, AddGroup | Register parent first. Isles hull carries child meshes. Checked on WPF, Blazor, BV8800 Vulkan, M1, Catalyst, iOS Simulator and iPhone 16 Pro. C# transform-only groups (dui_world_group_v1): OpenTK GL test on add3d-one-native; other hosts not run yet. |
| Camera | Alpha | Camera3D, ortho_height | SkiaWorld3D.Camera, SkiaWorld3D.OrthoHeight | Perspective on both. Without perspective: ortho_height in Rust, OrthoHeight in C# (world units over the view's height, null = perspective). C# run 2026-12-24 with native ae0e62b on OpenTK GL, BV8800 Vulkan, iPhone 16 Pro Metal and WebGL2 (.NET 10, headless Chrome): boxes at three depths draw the same size. Needs a native library with dui_world_ortho_height_v1. |
| Horizontal mirror: visibility and size | Local | WorldFeatures3D::SEA_MIRROR, active_mirror, World3D.mirror_divisor | WorldFeatures3D.SeaMirror, MirrorY, MirrorDivisor, SetReflected, MirrorBatches | Size (branch add3d-next): the picture divided by 1 to 255, 3 by default; Rust pictures on Windows OpenGL and, at 10, BV8800 Vulkan. Metal compiles, not run. Retains target while hidden. Independent of selective planar. Historical mask 262143 preserves mirror. OpenTK Christmas 36 → 0 → 36 mirror batches. Android ARM64 and WebAssembly exports verified, runtime checks pending. Metal untested. |
| MSAA ceiling | Local | World3D.msaa_samples | SkiaWorld3D.MsaaSamples, World3DGl.MsaaSamples | 2 or 4, off overrides. Requires matching bridge after pre3. Local pre3.msaa.2 WPF and .NET 10 Blazor runtime passed. Chrome confirmed 2x color and depth. Metal and Android runtime pending. |
| Edge smoothing (SMAA) | Local | World3D smaa | SkiaWorld3D.Smaa, World3DGl.Smaa | C# has the first version, not yet on Vulkan and Metal. Rust is changing it so texture detail stays sharp: C# takes the native library with it on every platform (Rust alpha-base 19ebcbe, Vulkan and Metal included; with MSAA on it stays the first version), then one scene is compared side by side with Rust. Default on with MSAA off comes with it. |
| Sharpening of the finished picture | Local | World3D.sharpen | SkiaWorld3D.Sharpen, World3DGl.Sharpen | Branch add3d-next. 0 to 1, off by default. For a world drawn below the screen's resolution. Last pass, after SMAA. Seen on Windows OpenGL (Rust and C#), Android Vulkan and WebGL2 in Chrome on Android (Rust). Metal picture test on an M1 Mac (Rust). |
| Small shaders during play | Local | World3D specialized_shaders | Property comes with the next native library | Off by default. Android with Vulkan only: smaller versions of the material shader are made in the background while the app runs, 4 to 7 ms a frame saved in 3D Cars on one phone. Rust alpha-base a2030a4. On Branch add3d-next also OpenGL, Metal and browsers; phone browsers without parallel shader compile make them in the warm-up, never while drawing (BV8800 Chrome in 3D Cars: about 2 fps more, loading 6.0 s against 4.1 s). |
| Smooth change of the world (weather, night) | Local | World3D prepare_state, is_state_ready | Comes with the next native library | Android with Vulkan only: what the coming state needs is made while the old one keeps drawing, then the app switches. In 3D Cars on one phone: ready 0.8 to 2.5 s after it is asked, nothing built while drawing, slowest frame up to 1.4x the usual one. OpenGL, browser and Metal answer ready at once and prepare nothing. Rust alpha-base 3a2f728. |
| Material emission | Local | Material3D::set_emissive | World3DGl.SetEmissive | Shared linear RGB × strength, optional emissive map. Local 1.11.0.10-pre3 includes dui_world_emissive_v1 only on Android ARM64 and Windows x64. Local pre3.msaa.2 includes all packaged bridges. WPF x64 runtime passed. |
| Adaptive timing | Local | Resolution::set_adaptive_timing | SkiaWorld3D.AdaptiveTiming, World3DGl.AdaptiveTiming | 250 ms down, 6000 ms up. Elapsed time only. Requires dui_world_adaptive_timing_v1. Runtime dogfooding pending. |
| Effect switches | Local | World3D.set_disabled_features | SkiaWorld3D.DisabledFeatures, World3DGl.DisabledFeatures | [19 flags](World3D-native.md#world3d-effect-switches), including preview-only SMAA. OpenTK Windows tests and Christmas live off/reset. Requires matching bridge. |
| Visibility distance | Alpha | visibility_distance, render_camera | SkiaWorld3D.VisibilityDistance, World3DGl.VisibilityDistance | Main depth and bounded sea mirror culling. None or null resets. No automatic fog, LOD, shadow or probe distance change. WPF, Blazor, MAUI Vulkan, M1 desktop, Catalyst, iOS Simulator, iPhone 16 Pro and Coast 134 checked. |
| Distance LOD | Alpha | Node.set_distant_lod | SetDistantLod, ClearDistantLod | Coast vehicles and bridge. Android MAUI Vulkan fixture 396 → 24 → 396 triangles. App chooses meshes and transition distances. |
| Big surfaces in stretches | Local | World3D.add_stretches, Stretches3D, Node.set_distant_range | World3DGl.AddStretches, Stretches3D, SetDistantRange | Branch add3d-next. Terrain, roads and walls cut into stretches of ground: out of sight skipped, far ones simple with an optional far material, no gaps. Runs in 3D Cars on Windows OpenGL, phone Chrome and Android Vulkan (Rust), on Windows OpenGL (C#). Metal picture test on an M1 Mac (Rust). |
| Lighter mesh in mirrors | Local | Node.set_planar_mesh | World3DGl.SetPlanarMesh | Branch add3d-next. A node shows a simpler mesh in planar reflections. Runs in 3D Cars on Windows OpenGL, Chrome and BV8800 Vulkan. C#: picture test on Windows OpenGL, needs dui_world_planar_mesh_v1. Metal picture test on an M1 Mac (Rust). |
| Split vertex streams | Local | built in | built in | Branch add3d-next. Positions and shading data go to the GPU apart, with 16-bit indices where they fit, so phones read less memory. Windows OpenGL (Rust and C#), Chrome, BV8800 Vulkan, Metal picture tests on an M1 Mac, also with 90,601 points. |
| Mesh visibility and copies | Alpha | Node.visible, instanced batches | SetVisible, Add, Transforms | Hidden LOD templates supported. Device budgets depend on content. |
| Adaptive resolution | Alpha | Quality3D, Resolution::auto_target_fps, Density3D | SkiaWorld3D.AdaptiveResolution, Density, World3DGl.SampleResolution / SampleDensityResolution | Auto targets half refresh. Optional density and pixel budget need dui_world_density_v1. Legacy Auto uses dui_world_adaptive_v1. Density verified on Mac Metal (Rust and C#), iPhone Metal (Rust startup), WPF bridge and Blazor. Fixed resolution remains available. |
| Target frame rate | Local | Resolution::auto_target_fps | SkiaWorld3D.TargetFps | Branch add3d-next. Frames per second that automatic resolution aims at; null = half the refresh rate. Windows checked, phone run pending. |
| Screen reflection settings | Local | World3D.screen_reflections, ScreenReflections | SkiaWorld3D.ScreenReflectionSettings, World3DGl.ScreenReflectionSettings, ScreenReflections3D | Branch add3d-next. Steps 4 to 64, distance, thickness. Requires dui_world_screen_reflections_v1. Windows checked, Metal compiled, phone run pending. |
| Shader preparation | Alpha | warm_up_shaders, shader_warmup | WarmUpAsync, PollShaderWarmup | Coast WebGL2 uses parallel completion where available. Other contexts can block. No guarantee for future variants. |
| Frame diagnostics | Alpha | Stats | World3DGl.Stats | Visible meshes, batches, triangles and passes. Use separate GPU timers for elapsed cost. |
| Physical surfaces | Alpha | Material3D | SetSurface, SetMap, SetTint | Metal and roughness maps, normals and material tint. |
| Layered clear coat | Alpha | set_clearcoat | Add parameters coat, coatRoughness | Coast paint and WPF smoke. Scalar layer. |
| Environment maps | Alpha | environment_hdr | SetEnvironmentHdr, SetEnvironmentLight | HDR environment separate from moving local reflections. |
| Local zones and reflected strips | Alpha | set_local_environment, ReflectedStrip | World3DGl.SetLocalEnvironment, LocalEnvironment3D, ReflectedStrip3D | Every platform in both engines per the code; seen running on GL only so far. C# OpenTK GL test on add3d-one-native. Tunnel geometry belongs to Coast. |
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
| Picture particles | Local | ParticleSystem3D.sheet, ParticleSheet3D | ParticleSystem3D.Sheet, ParticleSheet3D, AddPicture | Branch add3d-next. Sprite sheets with blended frames, random start, rotation and spin, tint, additive fire. Seen on Windows OpenGL (C#) and in Chromium (Rust). Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| Particles that stay in the world, lit particles | Local | ParticleSystem3D.world_space, lit, exposure | ParticleSystem3D.WorldSpace, Lit, Exposure | Branch add3d-next. Smoke stays behind a moving emitter, no line at a respawn. Takes sky, sun, point and spot lights per vertex. Shadows are not read. Seen on Windows OpenGL (C#) and in Chromium (Rust). Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| Projected marks | Local | World3D.marks, Marks, Mark3D | AddMarks, PlaceMark, SetMarkOpacity, RemoveMark, ClearMarks, Mark3D | Branch add3d-next. Dirt, cracks, paint and grime cut from the receivers' own triangles, on named objects only, one draw a group. Follow a road that gets wet: Rust Marks.material, C# SetWetness on their index. Seen on Windows OpenGL (C#) and in Chromium (Rust). Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| World3D ambient occlusion | Local | World3D.ambient_occlusion, AmbientOcclusion3D | World3DGl.SetAmbientOcclusion, AmbientOcclusion3D | Branch add3d-next. Soft shade in corners and under objects, on the fill light only, half size. Off by default everywhere, the app decides. Seen on Windows OpenGL (C#) and in Chromium (Rust). Same picture on Vulkan (BV8800) and Metal (M1), 2027-01-01, Rust dac24d68. |
| World3D HDR frame | Local | World3D.hdr | World3DGl.SetHdr | Branch add3d-next. Light above white kept for bloom, lens blur, exposure and screen reflections. Off by default everywhere, the app decides. Same picture while no effect is on. Seen on Windows OpenGL (C#) and in Chromium (Rust). Same picture on Vulkan (BV8800) and Metal (M1), 2027-01-01, Rust dac24d68. |
| World3D near shadows | Local | World3D.near_shadows | World3DGl.SetNearShadows | Branch add3d-next. One or two sharper shadow maps that follow the camera and blend into the one of the sun. Off by default everywhere, the app decides. Seen on Windows OpenGL (C#) and in Chromium (Rust). Same picture on Vulkan (BV8800) and Metal (M1), 2027-01-01, Rust dac24d68. |
| Color look without a pass | Local | World3D::set_color_look, ColorLook3D | World3DGl.SetColorLook, ColorLook3D | Branch add3d-next. Exposure, contrast, saturation, balance and color table while materials draw. Same numbers as PostProcessing3D, applied once. Seen on Windows OpenGL (C#) and in Chromium (Rust). Vulkan and Metal compile, no device run. |
| Ribbons and trails | Alpha | World3D.ribbon | World3DGl.AddRibbon, UpdateRibbon | Tapered strips, double-sided, clean where a trail turns back sharply (native ae0e62b). C# test page run 2026-12-24 on OpenTK GL, BV8800 Vulkan, iPhone 16 Pro Metal, headless Chromium and WebKit; no memory growth over 60 s. See-through strips: SetSurface(alphaBlend: true) plus tint alpha. Separate from Model/Scene lines. |
| Terrain scatter | Alpha | Scatter2D | Scatter2D, ScatterPoint | Same points as Rust for the same seed (85b9c211c). Repeatable placement and exclusion filters. App owns terrain and species. |
| GLB models in a world | Local | import_glb, import_glb_copies, ImportedModel3D, detach | World3DGl.ImportGlb, ImportGlbCopies, SetMaterial, WorldTransform, Detach | Branch add3d-next. Solid, cut-out and see-through materials (alpha, transmission), occlusion on a second UV set, sRGB color maps, bounds, material ids, copies share geometry. Windows OpenGL in both engines, Chromium in Rust. Vulkan and Metal compile, no device run. No morph targets. |
| Sky picture as light in a world | Local | World3D.set_sky, Sky3D | World3DGl.AddSky, SetSky, IsSkyBusy | Branch add3d-next. Fill (9 harmonics) and blurred reflections from one .hdr, fades between skies; a new one set during a fade goes on from the light of that moment (panoramas of one size). Windows OpenGL: about 0.4 ms at 1920 x 1080 for a scene filling the frame, largest step of a 1 s fade 3 of 255, slowest frame of a change 5.4 ms in 17 of 18 runs and 47 ms once, right after a build. Phone cost not measured. Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| Baked shadow map on a second UV set | Local | Material3D.occlusion_uv2, srgb_maps | World3DGl.SetOcclusionUv, SetSrgbMaps | Branch add3d-next. Dims fill light only. C# test on Windows OpenGL: the sun's part stays the same under the map. From GLB by itself. |
| Thin glass in a world | Local | Material3D.thin_glass | World3DGl.SetGlass | Branch add3d-next. Alpha dims tint and background only, highlights and sky at full strength: within 5% of the opaque pane at alpha 0.15 on Windows OpenGL (C# test: sun and sky, night lamps, clear coat). Set for KHR_materials_transmission. Phone cost not measured. No refraction. Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| Skins and clips in a world | Local | World3D.animator, Animator3D, advance_animations | ImportedModel3D.Animator, Animator3D, World3DGl.AdvanceAnimations | Branch add3d-next. Play, once, hold, blend of two clips, speed, time; own pose per copy; shadows, culling, distant level, planar and screen reflections, picking, object blur. 341 joints a skin. Windows OpenGL in both engines, Chromium in Rust. Phone cost not measured (target 0.7 ms for 12 copies x 30 joints x 3,000 triangles on BV8800). Seen 2027-01-01 from the packages 11.0.1 on BV8800 (Vulkan and OpenGL ES), Windows, Linux, Chrome, Firefox and WebKit. Metal: agent-mac runs the same page. |
| Cutout foliage | Alpha | decode_with_alpha, with_alpha_coverage | Texture3D.DecodeWithAlpha, SetSurface alphaCutoff | Coast woodland masks and coverage mipmaps. C# far-coverage test on add3d-one-native (761bb3e5b). Check backend shadow quality and wind separately. |
| Material hooks and UV decals | Alpha | MATERIAL_DECAL, MATERIAL_SURFACE | World3DGl.SetMaterialHooks, SetUniform, Map.Decal | Coast graphics and deposits. C# tests on add3d-one-native (1569cc0df). Arbitrary projected decals are separate scope. |
| Materials in SkSL | Local | Material3D.shader, MaterialShader3D (surface, light, mirror, added, finish, vertex, place) | World3DGl.SetMaterialShader, MaterialShader3D, SetSceneUniform, SetMap by name | Branches world-sksl-materials (both). One text for OpenGL, WebGL2, Vulkan and Metal. Same picture as library materials on Windows OpenGL (Intel), Chrome WebGL2, Vulkan (Mali, 1x and 4x) and Metal (M1), no pixel differs. C# seen on Windows OpenGL; C# on phones and in the browser not run yet. |

## Model and Scene

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Embedded glTF models and scenes | Core | SkiaModel3D, SkiaScene3D | SkiaModel3D, SkiaScene3D | Also exported by React. Includes procedural shapes, model animation and basic picking. |
| Material images and touch | Core | set_material_image | SetMaterialImage, HitTest | Product screen texture swaps and part interaction. Live UI input forwarding remains separate. |
| Cross-model attachment | Alpha | attach | SkiaScene3D.Attach | Attach child to named object or node. Product assemblies and keychain links. |
| World-space instances | Alpha | Scene instances | AddInstances, MeshInstance3D.World | Rigid single-primitive batches. Per-copy selection and glass require different handling. |
| Clear coat | Alpha | set_material_clearcoat | SetMaterialClearcoat | Product lacquer. Scalar strength and roughness, from code and from glTF files. C#: GL, WebGL2, Vulkan and Metal (BV8800 and iPhone 16 Pro against Windows GL, with fog, shadows, a panorama and copies with different finishes, 2026-12-24). Rust: GL, WebGL2 and Vulkan, not Metal (source read 2026-12-24). |
| Brushed finish | Alpha | set_material_anisotropy | SetMaterialAnisotropy | Scalar strength and rotation, from code and from glTF files; the file's direction texture (anisotropyTexture) later, in both engines. C#: GL, WebGL2, Vulkan and Metal (same runs as clear coat). Rust: GL, WebGL2 and Vulkan, not Metal (source read 2026-12-24). |
| Studio light strips | Alpha | EnvironmentImage::from_hdr_with_panels, StudioPanel | EnvironmentImage.FromHdr(bytes, maxWidth, panels), StudioPanel | Soft boxes painted into an HDR panorama while it is read, no cost while drawing. C#: branch atelier-photoreal, 2026-12-31, test A_studio_panel_adds_its_light_where_it_stands, seen in Atelier on Windows OpenGL. |
| Thin glass | Alpha | set_material_transmission | SetMaterialTransmission | Screen copy and refraction. No nested glass or water simulation guarantee. C#: GL, WebGL2, Android Vulkan and Metal draw it (2026-12-24, one picture each on BV8800 and iPhone 16 Pro beside Windows, plain and with bloom, ambient occlusion, shadows and mirror floor). Rust: GL, WebGL2, Vulkan and Metal. A frame without glass copies nothing. |
| Selection outline | Alpha | set_selection_outline | SkiaScene3D.SetSelectionOutline | Object or part targeting in both engines. C# OpenTK GL test; Vulkan and Metal code in 4e637c896, compiled at integration, not run on device. |
| Depth of field and custom passes | Alpha | set_depth_of_field, set_post_chain | DepthOfField, PostChain3D | Atelier desktop and web. Check specific pass inputs and backend. |
| Material shaders | Alpha | set_material_color_shader | SetMaterialColorShader | Shared shader hooks. Verify translation and runtime separately. |
| Animated shape keys and clip posing | Alpha | glTF morph animation | PoseAt | C#: GL, WebGL2 and Android Vulkan (2026-12-24, Khronos MorphStressTest and AnimatedMorphCube held at 3 times on BV8800 beside Windows, with shadows) and Metal (same scene, iPhone 16 Pro). Rust: GL and WebGL2, Vulkan and Metal planned. Up to 8 morph targets. |
| External glTF resources and variants | Alpha | glTF loading | FromGltf, ModelFromGltf, VariantNames | Resolve URIs against explicit asset allowlist. |
| Meshopt and Basis textures | Alpha | Optional codecs | Meshopt in the native library, KTX2 with the package DrawnUi.Add3d.Ktx2 | C#: two compressed models with KTX2 pictures read from the package on Windows, in the browser (.NET 10 and 11) and on BV8800, 2026-12-24. A picture on screen on BV8800. Open: iPhone, Linux, Mac and other processors need their files in the package. Level 0 only, unpacked to RGBA8. Draco remains open. |
| KTX2 maps compressed on the GPU, in a world | Local | Feature ktx2: import_glb, Texture::decode; GlbFile3D.read, import_file; in the browser GlbFile3D.open, step | Package DrawnUi.Add3d.Ktx2: ImportGlb, SetMapFile; GlbFile3D.ReadAsync, ImportGlb(file) | Branch add3d-next. ASTC, BC7, BC1 / BC3 or ETC2 with the file's mipmaps, normal maps included; models read off the render thread, in the browser a picture at a time between frames (Chromium, six maps: longest stop 70 ms, 297 ms when read at once). Same picture as JPG on Windows OpenGL (Rust, C#) and in Chromium (Rust). Vulkan and Metal compile, no device run. Browser in C# not run. Files without mipmaps, cutouts and changed textures use RGBA. |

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

## Not checked yet

- Small shaders (Android): lost graphics device, first start with them on, speed on a cool phone.
- New SMAA on an iPhone: runs at 120 FPS in all four modes (alpha-base a2030a4). Open: SMAA alone misses edges between two sides of one object.
- KTX2 pictures on iPhone, Linux and Mac: their files are not built.
- KTX2 on screen: seen on BV8800 (one compressed strap, 2026-12-24); on Windows and in the browser only the reading ran.
- Native libraries from DrawnUi.Rust c11765d: Windows x64, Android arm64 and browser only. The cheaper reflection fix 07e95e7 comes with the next build.
- Gallery on a narrow phone: wrapped buttons and the top tabs are checked as a headless layout, not on a phone.
- Flat camera and finishes with c11765d: last run with ae0e62b.
- Mac Catalyst runs the iPhone's code and has not been looked at since glass, mirror floor and animated shapes.
- iPhone builds of this branch need a native library from DrawnUi.Rust fd6986a or newer (dui_decode_v1).
- Bloom reaches the same number of pixels on every screen, so its widest ring looks smaller on a screen with more pixels (per code, all renderers).

## After the preview

- Vertex colors (COLOR_0) and maps with their own texture coordinates (texCoord 1): C# draws both on GL, WebGL2, Android Vulkan and iPhone Metal (Khronos VertexColorTest and MorphStressTest on BV8800 and iPhone 16 Pro beside Windows, 2026-12-24); Rust on GL and WebGL2, Vulkan and Metal planned.
- Brushed finish: read the direction texture (anisotropyTexture), .NET and Rust.
- A picture's unpacked pixels stay in memory after they are on the GPU: free them, unpack again only when the GPU is lost. About 160 MB for the city (calculated); the gallery on the City page takes 0.94 GB on iPhone 16 Pro and 1.1 GB on BV8800 (measured 2026-12-24).
- Gallery: what a scene page keeps after a visitor leaves it. The city's file is not read again on return (iPhone 16 Pro), memory after leaving is not measured.
- Wet street on BV8800: a first frame over 100 ms in 7 of 199 starts and 2 of 36 (usually 59 to 84 ms), cause not known.
- Wet street on BV8800: one start of 30 showed the street after 2.7 s (usually 0.5 to 0.8 s), cause not known.

## Host evidence

11.0.1 from 8565cfecb (1 January 2027), packages only. Page one: model with shadows, walking characters, small world. Page two: World3D effects (skinned copies, glass, picture particles, mark, soft shadows), transparent picture edges clean.

| Where | Page one | Page two |
|---|---|---|
| Windows x64, Intel Arc: WPF, OpenTK, WinUI 3 (.NET 10 and 11), MAUI | passed | passed |
| Linux x64 (WSL, Mesa 23.2): OpenTK | passed | passed |
| macOS, OpenTK, arm64, OpenGL 4.1 | passed | passed |
| Android 11 phone, Mali, arm64: Vulkan and OpenGL ES | passed | passed, about 91 FPS |
| Chromium 151, Firefox 162, WebKit 26.5 on Windows | passed with Blazor | passed with pure Wasm |

Never run: Windows ARM64, 32-bit Android, real Linux PC. iPhone with this build: open.

| Feature | Stage | Rust | C# | Evidence and limits |
|---|---|---|---|---|
| Browser WebGL2 | Alpha | Coast | Blazor and standalone Wasm | Both browser hosts exercised. Visibility measured in Blazor Isles at 260 with configured far 500. Branch add3d-next, 2026-12-29, Chrome on Windows: Rust gallery, Blazor gallery (every scene) and Blazor Isles draw right, no console errors. |
| Windows x64 | Alpha | OpenGL | WPF, MAUI Windows, OpenTK | WPF visibility and reset passed. ARM64 runtime and distribution open. |
| Android Vulkan | Alpha | WorldCheck | MAUI 9 and 10 | BV8800. Visibility verified on .NET 10. Real device loss and frame pacing remain open. |
| Apple Metal | Alpha | M1 Coast reported | AppKit, Catalyst, iOS Simulator, iPhone 16 Pro | Visibility draws 2 → 1 → 2 on all 4. iPhone Debug and Release passed parenting, LOD, 10/10 warm-up and combined effects with 0 Metal validation errors. Fixed-size AppKit window on M1. Intel Mac pending. |
| Native Android, no MAUI | Local | — | DrawnUi.Android.Add3d, Add3dGalleryAndroid | Branch add3d-next. Same Vulkan and OpenGL ES renderer sources as MAUI. Release gallery run on BV8800 (Mali-G57, Vulkan), 2026-12-29: all three tabs, turning by finger, page scroll and return from Home checked by screenshots. OpenGL ES (UseVulkan = false): globe, City, Sunset, Studio and Boss fight draw; Sunset runs at 10 FPS there against 49 on Vulkan. World3D: Isles run on BV8800 Vulkan 2026-12-29: both cameras tried, rain, sundown, touch steering and return from Home right; 45 to 50 FPS at the lowest automatic resolution (25 %). |
| Native iOS, no MAUI | Local | — | DrawnUi.iOS.Add3d, Add3dGalleryIos | Branch add3d-next. Same Metal renderer sources as MAUI. Library (also with WORLD3D_METAL) and gallery code compile on Windows. Release gallery run by agent-mac on iPhone 16 Pro, iOS 27.2.1, 2026-12-29: gallery page, Slots, Street, City, Sunset and Boss fight draw, models turn by finger, page scrolls, FPS label 120 on every page read. World3D: Isles draws right on iPhone 16 Pro 2026-12-29, portrait and landscape, touch steering works; 119 to 120 FPS for 42 s, then 70 to 110 once the phone reported heat state Serious (charging, hotspot on). Gallery with the World3D library linked: 120 FPS on every page measured. |
| Native macOS (AppKit), no MAUI | Local | — | DrawnUi.MacOS.Add3d, Add3dGalleryMacOS | Branch add3d-next. Same Metal renderer sources as iOS. Release gallery run on an M1 Mac 2026-12-29: globe, sofa, Slots, Street and Boss fight draw, 60 FPS, drag, scroll and resize work (system mouse input: hover, click, drag, double click, wheel). Pinch, Cmd + scroll zoom and trackpad scrolling not tried. Intel build compiles, not run. World3D: Isles draws right on an M1 Mac 2026-12-29, also after resizes, with the native library of drawnui-net-native; 60 FPS on its 60 Hz screen in every window size, input not tried. |
| Mac Catalyst, no MAUI | Local | — | DrawnUi.MacCatalyst.Add3d, Add3dGalleryMacCatalyst | Branch add3d-next. Same Metal renderer sources as iOS. Release gallery run on an M1 Mac 2026-12-29: globe, sofa, Slots, Street and Boss fight draw, 60 FPS, drag, scroll and resize work (system mouse input: hover, click, drag, double click, wheel). Pinch, Cmd + scroll zoom and trackpad scrolling not tried. Intel build compiles, not run. World3D and the gallery scenes from the packages 11.0.1 run by agent-mac, 2026-12-31. |
| WinUI 3 | Local | — | DrawnUi.WinUI.Add3d, Add3dGalleryWinUI | Branch add3d-next. Gallery started on Windows x64, globe page looked at. Model, scene and World3D drawn from the packages 11.0.1, .NET 10 and 11, 2026-12-31. |
| Linux | Alpha | — | OpenTK, DrawnUi.OpenTk.Add3d | Model, scene, World3D and the newer World3D effects drawn from the packages 11.0.1 in WSL (Ubuntu 22.04, Mesa 23.2), 2027-01-01. A real Linux PC and ARM64 not run. |
| React World3D | Open | — | — | React exports SkiaModel3D and SkiaScene3D. No World3D export found in reviewed index. |

## Evidence map

- World3D API · Rust drawnui-add3d/src/world.rs and src/world modules. C# [World3DGl.cs](../src/SharedAdd3d/World3DGl.cs) and [SkiaWorld3D.cs](../src/SharedAdd3d/SkiaWorld3D.cs).
- Model and Scene · Rust src/layer.rs and src/render. C# [Finishes3D](../src/SharedAdd3d/Finishes3D.cs), [PostChain3D](../src/SharedAdd3d/PostChain3D.cs) and [scene composition](../src/SharedAdd3d/SkiaScene3D.Spatial.cs).
- Examples · Rust drawnui-add3d/examples/coast. C# [Isles](../src/Shared/Samples/Isles). Review actual sample code before promoting effects to library features.
- Checks · 158 Rust tests passed. 394 public World3D signatures matched in 14 managed builds with Apple feature enabled. These counts cover API shape and selected tests, not full runtime parity.
