# World3D native bridge

Check [feature register](Add3d-features.md) for current Rust and C# coverage and runtime evidence.

## Shared v1 contract

Keep one scene and one set of mutation, warm-up, stats, free, and abandon exports in Rust `world/gpu/net_world.rs`. The C# entry points are `SharedAdd3d/World3DGl.cs` and `SkiaWorld3D.cs`. Use backend-specific create and frame exports only where the context or output differs. Restrict GL-only branches to Windows and Emscripten when enabling Android.

- The host ID is a nonzero `u64` in a render-thread-local map. Use the creating thread for all calls. Native code copies managed inputs before returning.
- Share frame validation and updates. Pass `id: u64`, signed 32-bit pixel width and height, a pointer to 16-float System.Numerics matrices in registration order, `count: u32`, and a pointer to 12 floats. The floats are eye XYZ, aim XYZ, vertical FOV in degrees, near, far, seconds, MSAA and screen reflections. Pass positive values for enabled flags.
- The shared GL and Metal warm-up flags use bit 0 for cancel and bit 1 for screen reflections. On Metal, bit 2 requests a single sample. The frame overload of `PollShaderWarmup` sends that bit when MSAA is disabled. Results are 0 for error, 1 for pending, and 2 for ready. Progress contains three u32 values for ready count, total and parallel mode.
- Skia owns the canvas context. Rust owns render resources. C# owns the borrowed image wrapper. Submit prior Skia reads before reuse. Rewrap on size, MSAA, or texture change. Dispose the wrapper before freeing a live host. On context loss abandon the old host and rebuild the scene. Never delete stale handles through a replacement context.

### Visibility distance

`SkiaWorld3D.VisibilityDistance` and `World3DGl.VisibilityDistance` share nullable world-unit depth limits across hosts. Prefer control property for hosted scenes. Direct renderers can set their property on render thread. Set either to `null` to restore camera range. Control takes precedence while set and clears renderer override on reset.

```csharp
view.VisibilityDistance = settings.ViewDistance; // float? in world units
```

Rust equivalent is `world.visibility_distance = settings.view_distance` with `Option<f32>`. Use positive finite values above near plane. Effective far never exceeds configured camera far. Main camera, depth effects and bounded sea mirror submissions follow this depth. Mirror meshes crossing limit can still draw. Shadow and probe ranges stay independent. Apps own graphics presets, device thresholds, horizon fade and transitions.

Hosts without MAUI: `DrawnUi.Android.Add3d`, `DrawnUi.iOS.Add3d`, `DrawnUi.MacCatalyst.Add3d` and `DrawnUi.MacOS.Add3d` compile the Vulkan and Metal renderers of `DrawnUi.Maui.Add3d` by link; the three Apple ones share `src/iOS/Addons/DrawnUi.iOS.Add3d/DrawnUi.Apple.Add3d.props`. Their projects keep `ANDROID` / `IOS` / `MACCATALYST` / `MACOS` defined (the 3D sources use them for the GPU API) and add `DRAWNUI_NET`. Everything that depends on the app framework, the canvas's system view, its Metal device and queue and the cache folder, lives in `src/SharedAdd3d/PlatformCanvas.cs`: extend that file, never add a MAUI type to a renderer. An app that references the Apple add-ons as projects imports `DrawnUi.Apple.Add3d.App.props` beside that props file: it links the translator, or with `-p:Add3DWorldApple=<drawnui_add3d.xcframework>` the World3D library instead.

Build matching bridge for each target. `dui_world_visibility_v1` receives world handle and float distance, with zero reserved for reset. Unchanged limits add no native calls. Use `dev/check-add3d-api.ps1 -RequireWorld` for managed signatures and `dev/check-world-bridge.ps1` for imports. Static archives (browser, Apple) also need `-AudioAssembly <DrawnUi.Audio.dll>`: they are the only Rust library in the app, so the check requires the audio decoders in them, and on Apple the GLSL translator (crate `drawnui-net-native`, not `drawnui-add3d`). Exercise reset with WPF or Android World3DSmoke before shipping.

## Metal

`dui_world_create_metal_v1(device, queue)` retains the two Metal objects from the canvas. `dui_world_frame_metal_v1` returns a borrowed native-width RGBA8 texture pointer, valid until the next render or disposal. Wrap bottom-left, on the same queue. A null pointer signals failure. GL context resets are unnecessary.

For MAUI Apple builds pass `-p:WorldBridge=/absolute/path/to/libdrawnui_add3d.a` to enable the bridge and link the matching native library in the app. The final MAUI app also needs its own static NativeReference to this library with SmartLink enabled, C++ linking, and the Metal, QuartzCore, CoreFoundation, CoreGraphics, CoreText and ImageIO frameworks. Model/Scene alone does not require WorldBridge. Keep its existing GLSL translator reference.

ARM64 Catalyst validation used Rust target `aarch64-apple-ios-macabi` and a separate Skia source build at `61e7ca4e`. For this target only, the build needed the macOS SDK, iOSSupport framework and include paths for Objective-C++, a versioned `arm64-apple-ios14.0-macabi` assembler target, and removal of an unused MobileCoreServices include in SkImageGeneratorCG.cpp. These changes were isolated from the regular iOS SDK build.

### Local MAUI Apple NuGet packages

A normal `DrawnUi.Maui.Add3d` pack includes the Metal GLSL translator for Model and Scene. Apple World3D is a **pack-time** option. To include it, supply `Add3DWorldApple` with an absolute path to the World3D static XCFramework. This enables the managed Metal bridge in the Apple assemblies and ships the native code in the same package. Use distinct local prerelease versions for the two variants. NuGet caches by package ID and version.

Build the matching DrawnUi.Rust `drawnui-net-native` crate for each intended target: one static library with World3D, the GLSL translator for models and scenes, and the DrawnUi.Audio decoders, because two Rust static libraries cannot share one app. It needs a DrawnUi.Audio checkout beside DrawnUi.Rust. Use the appropriate Skia binaries or source configuration for each target, including the Catalyst settings above. For example, from the Rust root, with separate target-specific Skia configuration in place, run the following for each Rust triple.

```sh
cargo build --release --manifest-path drawnui-net-native/Cargo.toml --target "$triple"
```

Name each slice `libdrawnui_add3d.a`, the name the package targets look for. For native macOS (`DrawnUi.MacOS.Add3d`) add the slices `aarch64-apple-darwin` and `x86_64-apple-darwin`, joined with `lipo`.

For an arm64 device, simulator and Catalyst package, assemble the three slices. Use a fresh output directory and adjust the Cargo target root if needed.

```sh
root="${CARGO_TARGET_DIR:-$PWD/drawnui-net-native/target}"
for t in aarch64-apple-ios aarch64-apple-ios-sim aarch64-apple-ios-macabi; do
  cp "$root/$t/release/libdrawnui_net_native.a" "$root/$t/release/libdrawnui_add3d.a"
done
export APPLE_WORLD="$(mktemp -d)/drawnui_add3d.xcframework"
xcodebuild -create-xcframework \
  -library "$root/aarch64-apple-ios/release/libdrawnui_add3d.a" \
  -library "$root/aarch64-apple-ios-sim/release/libdrawnui_add3d.a" \
  -library "$root/aarch64-apple-ios-macabi/release/libdrawnui_add3d.a" \
  -output "$APPLE_WORLD"
```

From the .NET root, pack the core and add-on at the same local version. This local example limits the pack to .NET 10 iOS and Catalyst using a temporary props file. Omit the override to pack all configured frameworks on a machine with the required workloads.

```sh
feed="$(mktemp -d)"
version=1.0.0-local.1
echo '<Project><PropertyGroup><TargetFrameworks>net10.0-ios;net10.0-maccatalyst</TargetFrameworks></PropertyGroup></Project>' > "$feed/apple.props"
dotnet pack src/Maui/DrawnUi/DrawnUi.Maui.csproj -c Release -o "$feed" \
  -p:CustomAfterDirectoryBuildProps="$feed/apple.props" -p:PackageVersion="$version"
dotnet pack src/Maui/Addons/DrawnUi.Maui.Add3d/DrawnUi.Maui.Add3d.csproj -c Release -o "$feed" \
  -p:CustomAfterDirectoryBuildProps="$feed/apple.props" -p:PackageVersion="$version" \
  -p:Add3DWorldApple="$APPLE_WORLD"
```

Restore the consuming app against that local feed and its dependency sources. Reference `DrawnUi.Maui.Add3d` at the chosen version. Keep the package's `buildTransitive` assets enabled. The app needs no project references, manual native references, or rendering defines. The targets add the translator once and link the optional bridge through the Apple SDK's slice selection. Remove old manual references when migrating. The targets recognize the standard XCFramework and static library names to avoid adding a second copy. Use `WorldBridge` only for the project-reference workflow above.

Inspect the nupkg for `buildTransitive/DrawnUi.Maui.Add3d.targets` and `buildTransitive/native/drawnui_add3d_glsl.xcframework`. The World3D variant also contains `buildTransitive/native/drawnui_add3d.xcframework`. The arm64 example does not supply Intel simulator or Catalyst binaries. A native macOS .NET desktop host cannot consume a Mac Catalyst slice. The separate `src/Net/Tests/World3DMetalSmoke` host uses the macOS dylib and shared sources.

For a distribution smoke test, run the combined World3D scene in a package-only **Release** app on arm64 iOS Simulator with the default AOT settings. Exercise `SetLighting` with distinct ground and clear colors and a nonzero shadow size. Check the rendered frame and shadow pass. This catches a Mono/LLVM difference in stack alignment for consecutive `Vector3` parameters that a Debug run can miss. In a separate default-package app, render a Model or Scene. Both linked executables should define `_dui_glsl_translate_msl` once. Only the World3D app should define `_dui_world_create_metal_v1`.

## Standalone macOS Metal on Apple silicon

For a plain `net10.0` app targeting `osx-arm64`, reference **DrawnUi.Net.World3D.Metal**. The package depends on DrawnUi.Net and SkiaSharp.NativeAssets.macOS. It carries the Rust bridge at `runtimes/osx-arm64/native/libdrawnui_add3d.dylib`. No Apple workload, Catalyst slice, manual native copy or rendering define is needed by the app.

The host supplies a Metal-backed SkiaSharp `GRContext` and the same device and command queue to `new World3DGl(gr, device, queue)`. Keep them alive through world disposal. Render and dispose on the creating thread. Consume the borrowed GPU image before another render or disposal. The host owns window presentation. See `src/Net/Tests/World3DMetalSmoke/Program.cs` for context setup, warm-up, drawing and readback. The accompanying `MetalWindow.cs` presents the borrowed image through an AppKit window and a CAMetalLayer on the same queue.

This package covers the direct World3D API. The OpenTK window uses OpenGL. Keep the OpenTK add-on separate because both assemblies define shared 3D types. The desktop package supplies no OpenTK window adapter, SkiaWorld3D control or Model/Scene renderer. The source smoke host adds the control and Isles through shared sources.

### Local build and package-only smoke test

From DrawnUi.Rust with the matching macOS Skia configuration, build the release cdylib. Use a staging copy for the install name and local ad hoc signature.

```sh
export FEED="$(mktemp -d)"
export VERSION=1.0.0-local.1210
export BRIDGE="$FEED/libdrawnui_add3d.dylib"
CARGO_PROFILE_RELEASE_LTO=false cargo rustc --locked --release -p drawnui-add3d \
  --features net-world --target aarch64-apple-darwin --lib --crate-type cdylib
cp "${CARGO_TARGET_DIR:-target}/aarch64-apple-darwin/release/libdrawnui_add3d.dylib" "$BRIDGE"
install_name_tool -id @rpath/libdrawnui_add3d.dylib "$BRIDGE"
codesign --force --sign - "$BRIDGE"
xcrun vtool -show-build "$BRIDGE"
nm -gU "$BRIDGE" | grep _dui_world_create_metal_v1
```

From DrawnUi.Net in the same shell, pack both projects at the same fresh local version. Set `DEPS` to a local folder containing the transitive dependency packages. The isolated smoke app takes one exact package reference.

```sh
dotnet pack src/Net/DrawnUi/DrawnUi.Net.csproj -c Release -o "$FEED" -p:Version="$VERSION"
dotnet pack src/Net/Addons/DrawnUi.Net.World3D.Metal -c Release -o "$FEED" \
  -p:Version="$VERSION" -p:Add3DWorldOsxArm64="$BRIDGE"
APP="$(mktemp -d)"
cp src/Net/Tests/World3DMetalSmoke/*.csproj src/Net/Tests/World3DMetalSmoke/*.cs "$APP/"
cd "$APP"
dotnet build -c Release -r osx-arm64 -p:WorldMetalPackageVersion="$VERSION" \
  -p:NuGetAudit=false --source "$FEED" --source "$DEPS" --packages "$APP/packages"
MTL_DEBUG_LAYER=1 ./bin/Release/net10.0/osx-arm64/World3DMetalSmoke "$APP/frame.png"
MTL_DEBUG_LAYER=1 ./bin/Release/net10.0/osx-arm64/World3DMetalSmoke --window
```

Verified on Apple M1 with macOS 27.2.1, macOS SDK 26.5, rustc 1.94.1, .NET SDK 10.0.404, C# compiler 5.9.0-1.26529.119 and CoreCLR 10.0.15. The 480×320 combined test reads back six frames each with MSAA enabled and disabled. Both modes reported 10/10 shaders ready, 396 triangles, two shadow batches, one screen batch and two planar batches. The test also checks cubemap coverage, pass reset and the 384-to-12 triangle LOD transition with hysteresis and clear. The combined workload and LOD checks run offscreen.

The separate `--window` check uses a 640×400 point AppKit window on macOS arm64. It shows a near and far cube, caps visibility at 5 world units, then resets the cap to `null`. The orange cube should disappear and return while the green cube stays visible. Each stage lasts four seconds. The host checks for 2, 1 and 2 visible draws with `Camera.Far` fixed at 100. The offscreen check also samples the corresponding pixels.

## Android libraries

`dev/net-world-android.ps1 -Abis arm64-v8a,armeabi-v7a,x86_64,x86` in DrawnUi.Rust builds `libdrawnui_add3d.so` for each ABI without symbols into `target/net-world-android/lib/<abi>` and keeps the same build with symbols in `symbols/<abi>`. Keep both with every release: `ndk-stack -sym symbols/<abi> -dump crash.txt` reads a crash report.

Before building any library for a package, load `dev/remap-paths.ps1` (Windows) or `dev/remap-paths.sh` (Mac, Linux) of DrawnUi.Rust in the same shell: folders in the finished file then read `/cargo/...` and `/src/...`. `net-world-android.ps1` loads it itself.

The library also translates the shaders of SkiaModel3D and SkiaScene3D (`dui_glsl_translate`). When all four `Add3DWorldAndroid*` properties are set, as for every package, the add-on uses it and leaves `libdrawnui_add3d_glsl.so` out. A build for one ABI says so with `-p:Add3DOneLibrary=true`. A build from source without the World3D library keeps the small one. Needs a library of DrawnUi.Rust with `dui_glsl_translate` in it: `llvm-nm -D libdrawnui_add3d.so | grep dui_glsl`.

## Android OpenGL ES

Where the canvas draws with OpenGL ES (no Vulkan on the device, `UseVulkan = false`, or Vulkan failed while the app ran), create the world with `dui_world_create_gles_v1` during paint, on the canvas's render thread with its context current. Draw with `dui_world_frame_gles_v1`, same arguments as `dui_world_frame_v1`; it returns the texture name. Warm up with `dui_world_warmup_v1`. Reset Skia's context after each frame. Free on the same thread, or call `dui_world_abandon_v1` when the context is gone. `SkiaWorld3D` does all of this by itself. Native libraries need Rust 7db094a or later.

## Android Vulkan

Borrow the canvas instance, physical device, device, queue and queue family. Keep queue submissions externally synchronized. Use `dui_world_frame_vulkan_v1` with prepare set to 1 for frame-specific shader polling or 0 for drawing. The four output words are ready count, total, parallel flag and reserved space during preparation, or image, memory, allocation size and usage during drawing. The existing resolve is bottom-left, R8G8B8A8_UNORM, optimally tiled, SHADER_READ_ONLY_OPTIMAL, one mip and one sample. Keep layout and queue ownership consistent across Skia reads and the next render. Retire resources only after GPU completion using the existing frame and completion serials or equivalent fences. A flush alone does not prove completion.

## World3D mesh hierarchy (Alpha)

Register parent first. In Rust use `world.set_parent(child, Some(root))` or pass parent to `add`. Detach with `world.set_parent(child, None)`. Invalid edges return false. In C# call `world.SetParent(child, root)` during Build or on render thread and `world.SetParent(child, null)` to detach. Invalid indices, self-parenting and later parents throw ArgumentOutOfRangeException. Supply one transform per copy. Child retains its local matrix on attachment and detachment, so world pose may change. Parent visibility propagates to descendants. Hierarchy changes reset object motion history. Isles uses first hull panel as parent. Empty groups remain Rust-only. Rebuild matching bridge with `dui_world_parent_v1`.


### Adaptive target

World3D adaptive resolution (add3d-alpha, matching bridge export `dui_world_adaptive_v1`). Auto targets 0.5 × host refresh across adaptive presets. 60/90/120 Hz give 30/45/60 FPS. Target guides internal 3D scaling without capping presentation. Keep app scale limits and fixed modes separate. Browser uses measured animation callbacks, so reported rate may differ from panel maximum. Unknown refresh defaults to 60 Hz. Rust `Resolution::auto_target_fps(hz)` gives target. Use `world.set_quality(Quality3D::default())` once for automatic quality, `Quality3D::Full` for fixed. Native iOS including iPad defaults to mobile, Mac Catalyst to desktop. C# hosted controls opt in with `view.AdaptiveResolution = true`, optional `view.DisplayRefreshHz` override (null restores host detection, WPF reads primary display at startup), `MinimumScale` / `MaximumScale` default 0.55 / 1. Read `CurrentScale` for diagnostics. Direct C# rendering calls `world.SampleResolution(refreshHz, frameMilliseconds, minimum, maximum)` once per rendered frame and multiplies both render dimensions by returned scale once. Pass 0 ms to reset to maximum. Bounds satisfy 0.25 ≤ minimum ≤ maximum ≤ 1. Avoid double scaling or sampling during shader preparation.

### World3D sample count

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

### Materials in SkSL

Development branch, needs the native library of Rust branch `world-sksl-materials`. Give a material a look of its own with one SkSL text. Same text draws on OpenGL, WebGL2, Vulkan and Metal. Light, shadows, fog, reflections, depth and the app's other settings stay the library's work: your text holds only what is different.

```csharp
// Snow settles on whatever faces up.
world.SetMaterialShader(roof, new MaterialShader3D("""
    uniform float cover;
    void surface(inout Surface3D s) {
        float settled = smoothstep(.55, .8, s.normal.y) * cover;
        s.color = mix(s.color, float3(.85, .9, 1.), settled);
        s.roughness = mix(s.roughness, .7, settled);
    }
    """));
world.SetUniform(roof, "cover", .8f);
```

Write any of these functions. What you leave out costs nothing.

| Function | Runs |
|---|---|
| `void surface(inout Surface3D s)` | after maps and decal, before light. On an unlit material it is whole effect |
| `void light(inout Surface3D s, inout Light3D l)` | sun and fill are known, not used yet |
| `void mirror(inout Surface3D s, inout Light3D l, inout Mirror3D m)` | each look into surroundings: base, then clear coat (`m.coat`) |
| `void added(inout Surface3D s, inout Light3D l, inout float3 rgb)` | all light is in, before exposure |
| `void finish(inout Surface3D s, inout Light3D l, inout float3 rgb)` | after haze, before display encoding |
| `void vertex(inout Vertex3D v)` | moves points of mesh in its own space; shadow moves with them |
| `void place(float3 position, inout float4 clip)` | changes where a point lands on screen |

What each struct holds stands in [material.sksl](https://github.com/DrawnUi/DrawnUi.Rust/blob/main/drawnui-add3d/src/world/material.sksl). `own` hands values from function to function, `v.custom` hands them from `vertex` to surface (`iCustom`).

Declare what you read as uniforms:

- Point: `float3 iPosition`, `float3 iNormal` (faces viewer, without normal map), `float iSide` (1 front, -1 back), `float3 iViewDirection`, `float2 iUV`, `float4 iColor`, `float4 iData`, `float4 iAttribute0`, `float4 iCustom`, `float4 iLightField`, `float4 iFragCoord`.
- Scene: `float3 iEye`, `float3 iSun`, `float3 iSunColor`, `float3 iSkyLight`, `float iTime`, `float4x4 iViewProjection`, and `float4x4 iModel` in `vertex`.
- Your own values: `SetUniform(index, name, ...)` for one material, `SetSceneUniform(name, ...)` for every material that declares it. 1 to 4 floats, a `Matrix4x4` (`float4x4`) or vectors for an array: `uniform float4 lamps[16];`.
- Pictures: `uniform shader moss;` reads `SetMap(index, "moss", texture)`. Coordinates go from 0 to 1, not in pixels as in a 2D effect: `moss.eval(uv)`, `moss.eval(atLevel(uv, 3.))`, `moss.eval(withSteps(uv, dx, dy))`, `moss.eval(moving(uv, flow))`. A picture material has not set reads as 0 and its reads are left out of program. Built-in pictures count among six per material.

Helpers: `changeX`, `changeY` and `pixelWidth` (per pixel, `float` to `float4`), `sunShadow(normal)`, `sunShadowOnce(normal)` with one read, `lightField(position)`, `skyRadiance(ray, level)`, `haze(rgb)`, `hazeTo(rgb, position)`, and shared functions of `reflection.sksl`, `wetness.sksl` and `clearcoat.sksl`.

Several texts make one material: `new MaterialShader3D(helpers, snow, rain)`. They share functions and uniforms, and repeated hooks run in that order. `.When("moss", moss)` adds a text only while that picture is set. `.Fixed("FAR", true)` changes `const bool FAR = false;` in text, so one text serves near and far material and what it turns off is not in program. `.Raw()` on an unlit material (`SetSurface(index, unlit: true)`) writes color and alpha as they are, without haze, encoding and multiplying by alpha.

`SetMaterialShader` compiles texts the first time, as Skia compiles a 2D effect, and throws with text and line of a mistake. `Check()` does it ahead.

Write numbers with a decimal point where a float is meant (`x * 2.`), index arrays by a loop counter with a constant end, and set `s.cut = true` only where pixels are really dropped: a discard slows phones down.

### Color look without a pass of its own

```csharp
world.SetColorLook(new ColorLook3D(Exposure: .35f, Contrast: 1.15f, Saturation: 1.2f, Balance: new(1.06f, 1, .92f)));
```

Grades colors while materials draw, for phones and worlds without `PostProcessing3D`. The same numbers look the same in both, and colors are graded once: the look takes the place of the grading of `SetPostProcessing`, and a finishing pass that runs anyway (bloom, lens blur, volumetric fog) applies it. `Table` is a handle of `AddPicture`: a PNG strip of N tiles, N x N pixels each (256 x 16), red across a tile, green down, blue from tile to tile. Set `new ColorLook3D()` before the shaders warm up when a look comes later; its numbers then change freely.

### Picture particles

`ParticleSystem3D.Sheet` draws pictures in place of soft round dots: smoke, flames, dust, debris. `AddPicture` reads the sheet once; emitters can share it.

```csharp
int smoke = world.AddPicture(smokePng);
world.AddParticles(wheel, new ParticleSystem3D(100, Vector3.Zero, new(0, .45f, .5f), new(.25f, .2f, .4f), Vector3.Zero, 1.2f, .3f, 1.2f, new(.86f, .86f, .9f, .3f))
{
    Sheet = new ParticleSheet3D(smoke, Columns: 4, Rows: 4) { Rotation = 180, Spin = 40, FadeOut = .6f },
});
```

First frame top left, row by row, each blending into the next. The color of the emitter multiplies the picture. `Frames`, `Loops`, `RandomStart`, `Rotation` and `Spin` (degrees, random either way), `FadeIn` and `FadeOut` (shares of the life). Use images with straight alpha. Leave `DepthFade` at 0 on phones.

`WorldSpace = true`: particles stay where they were born while the emitter drives on (tire smoke, dust, exhaust). The opacity of `SetParticleState` is then the strength of what is born now: at 0 the emitter stops and what is in the air lives on. Call it every frame, also at 0, so a respawn is told from fast driving; a respawn leaves no line of smoke. The acceleration runs along the world's axes.

`Lit`, 0 to 1: how much of the light of the scene the particles take (sky, sun, point and spot lights in reach), brighter on the side of the light. Set `Exposure` to the exposure of the ground. Flames stay at 0. Shadows are not read.

### Projected marks

Dirt, cracks, paint and grime on surfaces that are already there. A mark follows curved ground exactly and lies only on the objects you name: a mark on the road leaves the cars on it clean.

```csharp
// In Build: room for the marks of one material, 4000 triangles in all, one draw and one transform (identity).
int marks = world.AddMarks(4000);
world.SetMapFile(marks, World3DGl.Map.Base, marksPng, repeat: false);
world.SetSurface(marks, exposure: 1f);

// Any time later, on the render thread:
int crack = world.PlaceMark(marks, new Mark3D(point, -Vector3.UnitY, -Vector3.UnitZ, Width: 2, Height: 2)
{
    Cell = new(.5f, 0, .5f, .5f),
}, road);
world.SetMarkOpacity(marks, crack, .5f);
world.RemoveMark(marks, crack);
```

Position is the middle of the box, `Direction` points into the surface, `Up` where the top of the picture points, `Depth` how far the box reaches along `Direction`. `Cell` takes a part of the picture (left, top, width, height as shares), so one picture holds many kinds of marks. Use straight alpha with transparent edges; `Color` multiplies it and its alpha is the strength.

Dirt on a car: a second `AddMarks`, `SetParent(dirt, body)`, and `PlaceMark(dirt, ..., body)`. The mark is cut where the objects stand at the next frame, then travels with its parent. Receivers are opaque meshes without a skeleton. A mark that reaches no surface shows nothing. When the room is used up the oldest marks go, an eighth of the room at a time; finer ground needs more room. No depth is read and no pass is added.

On a wet road, give the marks the roughness and reflection of the road (`SetSurface(marks, reflection: ...)`). Screen reflections then lie over paint and asphalt alike, and dirt on a car shows in its mirror image too.

Marks are an ordinary object, so what changes the ground under them changes them too: `SetSurface`, `SetMap(marks, Map.Wear, ...)` and `SetWetness(marks, ...)` when the road gets wet.

### Big surfaces in stretches

Terrain, a road or long walls in one mesh are drawn whole even when a corner of them is in view. `AddStretches` cuts such a surface into stretches of ground: those out of sight are skipped, and far ones show a simple version that meets the full ones without a gap.

```csharp
// In Build: an object that carries the far material (fewer pictures), itself hidden. Optional.
int plain = world.Add(Mesh3D.Cuboid(1, 1, 1), new(.3f, .5f, .2f));
world.SetVisible(plain, false);

int hills = world.AddStretches(terrain, new(.3f, .5f, .2f), new Stretches3D(Size: 128, Far: 180, Error: 1.1f, FarMaterial: plain), roughness: .9f);

// A quality setting moves the distance later. Infinity for both keeps every stretch full.
world.SetDistantRange(hills, far * .95f, far);
```

- It is one object with one transform. `SetMap`, `SetSurface`, `SetWetness`, `SetTint`, `SetVisible`, `PlaceMark` and `Pick` take its index and mean all of it. It has far versions of its own, so `SetDistantLod` refuses it.
- `Far` counts from the camera to the nearest point of a stretch. Choose `Error` near one pixel at `Far`: `Far * 2 * tan(field of view / 2) / picture height`. More is fine for rough rock, less for straight edges next to the road.
- `Size: float.PositiveInfinity` keeps a small thing, an island or a stand, in one stretch.
- The simple versions are made in the call: call it while loading. The surface never bends later; it can move.
- `SetDistantRange` also moves the distances of `SetDistantLod`.
- An older native library draws the surface whole.

### Ambient occlusion

Soft shade in corners, under and between objects.

```csharp
// In Build, before the shaders warm up. Radius in world units; intensity up to about 3. Null turns it off.
world.SetAmbientOcclusion(new AmbientOcclusion3D(Radius: .6f, Intensity: 1));
```

- It dims the light from all around only: the sky and ground colors, or the picture of `SetSky`. Sun, lamps, glow and reflections keep their full strength, so sunny ground stays as bright as it was.
- The opaque scene is drawn once more at half size, depth only, before the frame; three small passes work out and smooth the shade, and each material reads it while it draws. Glass, particles and marks give no shade.
- It sees what the camera sees: a wall hidden behind an edge gives none.
- It fades out where the radius is only a few pixels on screen, so open ground stays clean to the horizon.
- Measured in Full HD on an Intel Arc in a small street scene: about 0.65 ms without MSAA, about 1.6 ms with MSAA 4x. Off by default on every platform: the app decides where to turn it on. Measure it on a phone first.
- Off, no shader and no pass is made for it, and the picture is the same to the pixel. Set it before the shaders warm up; `WorldFeatures3D` switches it at run time.
- Draws the same on OpenGL, WebGL2, Vulkan and Metal.

### HDR frame

Lamps that shine, walls that stay white.

```csharp
world.SetHdr(true);
world.SetPostProcessing(new(Bloom: .35f));
```

- Light above white is kept, up to about nine times white, until the end of the frame. Bloom then comes from what is truly bright, in its own color, as a round glow; lens blur keeps a bright lamp bright; screen reflections show a lamp in its color.
- Exposure works on light: two stops darker turns a white wall gray and leaves the lamp shining. The curve to screen colors runs once, at the end; contrast, saturation and the color table come after it.
- With no effect on, the picture is the one without HDR, to one step in 255 (with MSAA, edges between bright and dark differ a little).
- Exposure and balance other than their defaults give another picture than without HDR, because they now work on light. Tune them with HDR on.
- How bright a lamp is comes from `SetEmissive(index, color, strength)`: 10 to 30 for lamps and headlights.
- A shader of your own keeps drawing as before: what it writes up to 1 stays as it is.
- Cost in Full HD on an Intel Arc with bloom on: about 0.2 to 0.3 ms without MSAA, 1.1 to 1.5 ms with MSAA 4x. It takes twice the memory for the frame. Off by default on every platform: the app decides where to turn it on. Measure it on a phone first.
- Set it before the shaders warm up; `WorldFeatures3D` switches it at run time. Draws the same on OpenGL, WebGL2, Vulkan and Metal; a graphics chip without float targets draws the scene without it.

### Sharpening the finished picture

A world drawn below the screen's resolution (a phone at a third or half of its pixels) looks soft once it is scaled up. `Sharpen` makes it crisper.

```csharp
scene.Sharpen = 0.5f; // SkiaWorld3D
world.Sharpen = 0.5f; // World3DGl, render thread
```

- 0 is off (default): the same pixels and the same passes as without it. 1 is the most. Values that are not a number, infinite or negative count as 0.
- Contrast adaptive: soft detail gains most, an edge that is strong already gains little. Each pixel stays between its neighbours' values, so there are no halos.
- One full-screen pass, the last one: scene, post-processing, SMAA, sharpening. So the steps SMAA smoothed stay smooth. What depth of field blurs stays blurred.
- Works with and without HDR and a color look, on OpenGL, WebGL2, Vulkan and Metal.
- Set it before the shaders warm up. Changing the amount later costs nothing; the first change from 0 makes one small shader.

### Near shadows

One shadow map over 200 m has texels of 10 cm. Two small ones in front of the camera make them a few millimeters.

```csharp
world.SetLighting(sun, radiance, sky, ground, clear, shadowSize: 2048, span: 200, center);
world.SetNearShadows(near: 13, middle: 50);
```

- The numbers are widths in world units, 0 = no map. Give the nearest one what stands right in front of the camera, a car or a person (10 to 15), and each next one about four times as much. A width that is not smaller than the sun's own map is left out.
- The near maps follow the camera by themselves and move by whole texels, so edges stay still while you drive. The map of `SetLighting` stays the far map, placed by the app; keep the camera inside it.
- Each map fades into the next over its outer fifth, so there is no line where they meet. Shadows also start closer to what casts them, as the bias shrinks with the texels.
- Tall things far up toward the sun keep their shadow in every map.
- All maps have the resolution and the filter of the far one. A map whose casters, sun and place did not change is kept; while the camera moves the near ones are drawn every frame, with only the objects they reach.
- Cost in Full HD with MSAA 4x and maps of 2048 on an Intel Arc: about 1 to 1.5 ms with a still camera, 2.1 to 2.8 ms while it moves (105 shadow draws more). Off by default on every platform: the app decides where to turn it on. Measure it on a phone first.
- Fog, light shafts and shaders of your own read the far map, as before. Set the widths before the shaders warm up; `WorldFeatures3D` switches them at run time. They draw the same on OpenGL, WebGL2, Vulkan and Metal.

### Models read ahead and KTX2 maps

`GlbFile3D.ReadAsync(bytes)` unpacks a GLB (meshes, pictures, clips) on a pool thread while the world draws on. The import on the render thread then only adds it. In the browser, which has no threads, it reads a picture at a time between frames, so a loading screen goes on moving (20 to 70 ms for a 1K KTX2 picture on a desktop).

```csharp
var file = await GlbFile3D.ReadAsync(bytes);
// Render thread:
var cars = world.ImportGlbCopies(file, 12);
```

Each file is for one import; dispose it when it is not imported. An unreadable model throws `InvalidDataException` with the reason.

With the package `DrawnUi.Add3d.Ktx2` every map can be KTX2 / Basis: pictures inside a GLB (`KHR_texture_basisu`) and single maps, normal maps included. They stay compressed on the GPU (ASTC, BC7, BC1 / BC3 or ETC2, what the device reads) with the mipmaps of the file, at a quarter to an eighth of the memory.

```csharp
world.SetMapFile(index, World3DGl.Map.Normal, ktx2Bytes); // PNG, JPEG and WebP too
```

Make the files with all mipmaps and sides that are multiples of 4: UASTC for normal maps, ETC1S or UASTC for color. `WORLD3D.md` in DrawnUI for Rust has the `toktx` commands. Files without mipmaps and alpha-mask materials are unpacked to RGBA. An app without the package is as large as before, and a KTX2 file then throws an error that names the package.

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

## WebAssembly exception handling for .NET 11

For local dual-archive packs of `DrawnUi.Blazor.Add3d` and `DrawnUi.Web.Add3d`, keep existing .NET 10 archive in `Add3DWorldWasm`. Build separate .NET 11 archive from Rust checkout with configured Emscripten environment. Run from Rust root, adjusting paths for checkout and LLVM tools.

```powershell
cargo rustc --release --target wasm32-unknown-emscripten -p drawnui-add3d --features net-world --crate-type staticlib -- -Cllvm-args=-wasm-use-legacy-eh=false
python ../DrawnUi.Net-alpha/src/Blazor/Samples/IslesBlazor/prepare.py target/wasm32-unknown-emscripten/release/libdrawnui_add3d.a target/drawnui_add3d_net11.a llvm-ar
```

Pass both absolute paths to pack using `-p:Add3DWorldWasm=...` and `-p:Add3DWorldWasmNet11=...`. Use separate output filenames so rebuilding for 11 cannot overwrite prepared .NET 10 archive. Keep `Add3DEnableWorld=true` in executable. Target selects `native/net11.0/drawnui_add3d.a` on .NET 11 when present. Older targets retain original archive.

Rust compiler helpers can still contain legacy `try` alongside `try_table`. For .NET 11 keep SDK post-link wasm-opt enabled. Add3D supplies `--translate-to-exnref` and `--emit-exnref` before fingerprinting. Validate final module in Chrome and exercise live World3D draws. Successful linking alone misses mixed instructions.

Use matching native dependencies for SDK toolchain. Christmas test uses SDK 11.0.101, SkiaSharp family 4.159.0-rc.1.26567.13 and HarfBuzzSharp family 15.0.0.100-rc.1.26567.13. These pins belong to test project. Mono AOT compiler assertions and DevServer native loading require separate verification.

## World3D effect switches

Local Alpha. Set exclusions before shader warm-up or between frames. Default `None` leaves every configured effect alone. Assigning new mask replaces previous exclusions. Reset restores authored settings without rebuilding scene. Use matching bridge exporting `dui_world_disabled_features_v1`.

```csharp
// Hosted SkiaWorld3D. For direct World3DGl use same property on render thread.
view.DisabledFeatures = WorldFeatures3D.Probes | WorldFeatures3D.Bloom;
view.DisabledFeatures = WorldFeatures3D.All;  // includes horizontal mirror
view.DisabledFeatures = WorldFeatures3D.None;
```

```rust
use drawnui_add3d::world::WorldFeatures3D as F;
world.set_disabled_features(F::PROBES | F::BLOOM);
world.set_disabled_features(F::ALL);
world.set_disabled_features(F::NONE);
```

| Rust | C# | Scope |
|---|---|---|
| `ATMOSPHERE` | `Atmosphere` | Analytical air including shafts. Configured legacy fog remains available. |
| `SHAFTS` | `Shafts` | Analytical shadow taps only. Keeps height haze. |
| `VOLUMETRIC_FOG` | `VolumetricFog` | Camera volume pass independent of analytical air. |
| `CLEARCOAT` | `Clearcoat` | Physical top layer on standard materials. |
| `SSR` | `Ssr` | Screen reflections including dependent planar layer. |
| `PLANAR` | `Planar` | Selective planar capture only. Sea mirror remains available. |
| `PROBES` | `Probes` | Dynamic probe capture and sampling. Baked environment remains available. |
| `OBJECT_MOTION` | `ObjectMotion` | Moving object blur. Camera blur and heat haze remain available. |
| `POST_PROCESSING` | `PostProcessing` | Bloom, depth of field and grading together. Independent volumetric composite can still run. |
| `BLOOM` | `Bloom` | Bloom only. |
| `DEPTH_OF_FIELD` | `DepthOfField` | Lens focus blur only. |
| `GRADING` | `Grading` | Balance, exposure, contrast and saturation. |
| `POINT_LIGHTS` | `PointLights` | World point lights including volume scattering. |
| `GLOW` | `Glow` | Built-in glow billboards. |
| `PARTICLES` | `Particles` | Built-in particle emitters, excluding Rain3D. |
| `RAIN` | `Rain` | Rain3D drops and impacts. |
| `WETNESS` | `Wetness` | Built-in wear alpha response in standard and reflection passes. Does not remove surface textures. |
| `SMAA` | `Smaa` | Reserved on Alpha. Only active in renderers with preview SMAA. MSAA unchanged. |
| `SEA_MIRROR` | `SeaMirror` | Horizontal mirror only. Selective planar, probes and screen reflections remain independent. |
| `AMBIENT_OCCLUSION` | `AmbientOcclusion` | Shade in corners and under objects. |
| `HDR` | `Hdr` | Light above white kept for bloom, lens blur and exposure. |
| `NEAR_SHADOWS` | `NearShadows` | Sharper shadow maps near the camera. The far map stays. |

Mask filters renderer work. App simulation, custom shader logic, handmade precipitation, LOD, visibility, shadows, camera settings and resolution remain app-controlled. Turning off wetness alone can still leave reflective receivers. For comparable measurements lock camera, traffic, time, internal dimensions and AA. Record frame times and pass counts. Enabling previously excluded effects may require shader compilation on first use.

### Hide horizontal mirror during occlusion

Apps decide when water is hidden. Configure height with Rust `world.mirror_y = Some(-4.5)` or C# `view.MirrorY = -4.5f`. Size of capture is picture size divided by Rust `world.mirror_divisor` or C# `view.MirrorDivisor`: 3 by default, 1 is sharpest, 10 gives soft blur for choppy water and costs less. Mark opaque materials using Rust `material.reflected = true` or C# `world.SetReflected(index)` during build. Instances sharing material share this choice. Capture supplies `planarMap` to custom water shaders. Standard materials do not automatically become water.

```csharp
// Keep other exclusions intact. Use SkiaWorld3D or direct World3DGl on render thread.
view.DisabledFeatures = hidden
    ? view.DisabledFeatures | WorldFeatures3D.SeaMirror
    : view.DisabledFeatures & ~WorldFeatures3D.SeaMirror;
```

```rust
// baseline excludes any other effects selected by app.
world.set_disabled_features(if hidden { baseline | F::SEA_MIRROR } else { baseline });
```

While excluded, renderer skips reflected collection and capture, sets `hasPlanar=0` and retains existing target while configured. Restoring at same size reuses storage. Resize or context loss can require allocation. Clear height with `None` or `null` to release on subsequent render. Check Rust `world.stats.get().reflection_batches` or C# `world.MirrorBatches` on render thread. Bit 18 is 262144. Historical mask 262143 leaves mirror enabled. Mask 524287 leaves ambient occlusion enabled. Mask 1048575 leaves the HDR frame enabled. Mask 2097151 leaves near shadow maps enabled. All 22 bits total 4194303. Requires matching bridge including `dui_world_mirror_v1`, `dui_world_reflected_v1` and `dui_world_mirror_batches_v1`.
