# Atelier 01

Shared C# product viewer for DrawnUI Add3D. Use .NET 10 SDK from repository root.

    dotnet run -c Release --project src/OpenTk/Samples/AtelierOpenTk
    dotnet workload install wasm-tools
    dotnet publish src/Wasm/Samples/AtelierWeb -c Release -p:RunAOTCompilation=false -o out/atelier
    python -m http.server 47849 --bind 127.0.0.1 --directory out/atelier/wwwroot

Open http://127.0.0.1:47849/ for browser build. For prebuilt Windows archive, install .NET 10 x64 runtime, extract entire archive and launch AtelierOpenTk.exe.

Choose Champagne or Steel. Toggle lacquer, brushing, leather or crystal. Use Macro for close-up. Choose Explode, then Inspect 4 times to focus on movement. Continue with leather enabled to reach strap and toggle Press. Scan switches on custom post-processing.

WatchPage.cs coordinates scene and animation. Watch.cs builds dial and case, Movement.cs builds gear assembly, Straps.cs builds bracelet and leather. Controls.cs connects DrawnUI controls to materials, camera and post effects. Assets contains shared shader sources and studio lighting.

## What makes it look like a photo

- **Light strips.** `EnvironmentImage.FromHdr(bytes, 1024, panels)` paints long soft boxes into the studio panorama while it is read. Polished edges mirror them; they cost nothing while drawing.
- **One lamp.** With an environment and no lights, the environment alone lights the scene and nothing casts a shadow. A spot light whose cone just covers the case adds the shadows of hands and markers. A narrow cone spends the whole shadow map on the part that matters: a sun light covers the bracelet too, and thin hands get lost in it.
- **Two finishes side by side.** Brushed case, lugs and outer links next to a polished bezel and center links. On the links `brushed.sksl` adds fine scratches as a normal shader on top of anisotropy.
- **Sunburst dial.** The plate is a metal lathe disc with anisotropy turned 90 degrees, so its highlight runs from the center out and moves with the view. `sunburst.sksl` adds hair lines. Registers are cut with fine turned rings.
- **Raised print.** Text and scales are extruded paths a thousandth of a radius high: sharp at any zoom.
- **Facets.** Hands and markers are small meshes with sloped sides and one flat normal per face (`Facet` in Watch.cs), so each side catches the light at its own moment.
- **Contact shade and a touch of bloom** settle parts on each other and let only the brightest reflections glow.

## Materials

GL and WebGL2 use shared Rust surface shaders. Lacquer applies independent clear coat (1, 0.12). Brushed is on at start: anisotropy and fine scratches on case, lugs and outer links. Crystal uses LatheSmooth for both domes and Lathe for bevels. Refraction samples one resolved opaque frame with mipmaps at IOR 1.77. This cannot reveal off-screen geometry or simulate multiple glass layers. Preserve translucent fallback colors for other backends. Strap press samples Flex clip with sparse vertex deltas and cubic morph weights through PoseAt. Desktop Chrome build uses WebAssembly without AOT. No measured performance parity with Rust.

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

C# also accepts external resources using ModelFromGltf and FromGltf. KHR_texture_transform applies scale, rotation in radians and offset, honoring texCoord override. Base color UVs also drive picking. Independent normal, metallic-roughness, emissive and occlusion UVs use 2 extra vec4 streams only where needed. Those surfaces draw individually on GL/WebGL2. Avoid explicit instance batches for mixed UVs. Vulkan and Metal lack separate streams.

C# finish overrides also work on SkiaModel3D without object argument. Null restores imported scalar values. Clear coat uses strength and roughness, anisotropy uses strength and rotation in radians, transmission uses amount, IOR and thickness in world units. GL and WebGL2 use shared Rust Lit surface shaders. Per-pixel extension maps are unsupported. Thin glass reads 1 resolved opaque color copy plus mip chain per active view and reserves 1 sampler. It cannot reveal off-screen geometry or refract other glass. Use Mesh3D.LatheSmooth for curved domes, Lathe for crisp bevels. See Atelier. No new Vulkan or Metal finish parity claim.

For local development sync surface sources from Rust add3d-vulkan checkout including pending changes via dev/sync-add3d-shaders.ps1 -Rust <path> -Commit a193b7d -LocalSurfaces. Keep native translator inputs pinned until their renderer bindings support new uniforms.

C# Lathe and LatheSmooth now supply continuous azimuth tangents for directional reflections. Flat bevel normals stay sharp. Explicit tangent streams avoid per-triangle brush directions on circular rims.

### C# parity work, local development 2026-12-19

DrawnUi-add3d-day branch add3d-daylight. SkiaModel3D.FromGltf(bytes, resolve, variant) and SkiaScene3D.ModelFromGltf(name, bytes, resolve, variant) call synchronous Func<string, byte[]> once per distinct external URI. Omit variant for default. Resolve from explicit asset allowlist. Never pass arbitrary model paths directly into file or network APIs. Load before drawing. GL and WebGL2 support COLOR_0, sparse accessors, cubic TRS and up to 8 POSITION/NORMAL/TANGENT morph targets via shared DUI_MORPH shader. SkiaScene3D.PoseAt(objectName, clipName, seconds) clamps and holds main clip. Play or Hold resumes. See Atelier strap Fit and Flex. GL morph data uses vertex texture unit 17. Animated surfaces skip automatic batching and simplification. CPU picking uses posed positions.

For rigid single-primitive batches use scene.Camera and scene.AddInstances(name, model, [MeshInstance3D.World(matrix), ...]). Matrices follow System.Numerics row-vector convention. Positive determinant affine transforms only. batch.SetTransforms(span) replaces equal-size transform block. Keep world and field copies separate. No per-copy selection. Vertex colors, mixed UV streams, morphs and glass require ordinary objects.

EXT/KHR Meshopt is read by the native Add3D library itself (browser: with Add3DEnableWorld=true). KHR_texture_basisu textures come with the package DrawnUi.Add3d.Ktx2, same version as the Add3D package, no code to write: on Android and desktop it adds the small library drawnui_codecs, in the browser and on Apple devices it links the Add3D library with the decoder in it. Level 0 only, ETC1S or UASTC LDR subject to decoder limits, expanded to RGBA8. Desktop Atelier can include compressed fixture through CodecBridge build property. Browser uses ordinary strap.gltf and JPEG. Draco absent.

World3DGl is experimental Windows desktop OpenGL binding in OpenTK addon. Requires matching drawnui_add3d.dll from Rust web-seo with net-world feature. Create and dispose on render thread while original GL context is current. Add meshes once, retain matrix array, call Render once per frame. Returned GPU-backed SKImage is borrowed until next render or disposal. No native texture ownership transfer. SetLighting controls shadows and atmosphere. SetMap and SetWetness drive surface response. SetReceiver, SetPlane and SetProbe configure selected reflections. Pass screenReflections true for planar receivers. Stats exposes pass counts. No automatic host control, browser bridge, Metal or Vulkan verification yet. Existing SkiaModel3D and SkiaScene3D use managed renderers. See dev/Add3d-parity.md in .NET checkout.
