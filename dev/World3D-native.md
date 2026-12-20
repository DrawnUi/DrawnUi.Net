# World3D native bridge

## Shared v1 contract

Keep one scene and one set of mutation, warm-up, stats, free, and abandon exports in Rust `world/gpu/net_world.rs`. The C# entry points are `SharedAdd3d/World3DGl.cs` and `SkiaWorld3D.cs`. Use backend-specific create and frame exports only where the context or output differs. Restrict GL-only branches to Windows and Emscripten when enabling Android.

- The host ID is a nonzero `u64` in a render-thread-local map. Use the creating thread for all calls. Native code copies managed inputs before returning.
- Share frame validation and updates. Pass `id: u64`, signed 32-bit pixel width and height, a pointer to 16-float System.Numerics matrices in registration order, `count: u32`, and a pointer to 12 floats. The floats are eye XYZ, aim XYZ, vertical FOV in degrees, near, far, seconds, MSAA and screen reflections. Pass positive values for enabled flags.
- The shared GL and Metal warm-up flags use bit 0 for cancel and bit 1 for screen reflections. On Metal, bit 2 requests a single sample. The frame overload of `PollShaderWarmup` sends that bit when MSAA is disabled. Results are 0 for error, 1 for pending, and 2 for ready. Progress contains three u32 values for ready count, total and parallel mode.
- Skia owns the canvas context. Rust owns render resources. C# owns the borrowed image wrapper. Submit prior Skia reads before reuse. Rewrap on size, MSAA, or texture change. Dispose the wrapper before freeing a live host. On context loss abandon the old host and rebuild the scene. Never delete stale handles through a replacement context.

## Metal

`dui_world_create_metal_v1(device, queue)` retains the two Metal objects from the canvas. `dui_world_frame_metal_v1` returns a borrowed native-width RGBA8 texture pointer, valid until the next render or disposal. Wrap bottom-left, on the same queue. A null pointer signals failure. GL context resets are unnecessary.

For MAUI Apple builds pass `-p:WorldBridge=/absolute/path/to/libdrawnui_add3d.a` to enable the bridge and link the matching native library in the app. The final MAUI app also needs its own static NativeReference to this library with SmartLink enabled, C++ linking, and the Metal, QuartzCore, CoreFoundation, CoreGraphics, CoreText and ImageIO frameworks. Model/Scene alone does not require WorldBridge. Keep its existing GLSL translator reference.

ARM64 Catalyst validation used Rust target `aarch64-apple-ios-macabi` and a separate Skia source build at `61e7ca4e`. For this target only, the build needed the macOS SDK, iOSSupport framework and include paths for Objective-C++, a versioned `arm64-apple-ios14.0-macabi` assembler target, and removal of an unused MobileCoreServices include in SkImageGeneratorCG.cpp. These changes were isolated from the regular iOS SDK build.

### Local MAUI Apple NuGet packages

A normal `DrawnUi.Maui.Add3d` pack includes the Metal GLSL translator for Model and Scene. Apple World3D is a **pack-time** option. To include it, supply `Add3DWorldApple` with an absolute path to the World3D static XCFramework. This enables the managed Metal bridge in the Apple assemblies and ships the native code in the same package. Use distinct local prerelease versions for the two variants. NuGet caches by package ID and version.

Build the matching DrawnUi.Rust `drawnui-add3d` crate with `net-world` as a static library for each intended target. Use the appropriate Skia binaries or source configuration for each target, including the Catalyst settings above. For example, from the Rust root, with separate target-specific Skia configuration in place, run the following for each Rust triple.

```sh
cargo rustc --locked --release -p drawnui-add3d --features net-world \
  --target "$triple" --lib --crate-type staticlib
```

For an arm64 device, simulator and Catalyst package, assemble the three slices. Use a fresh output directory and adjust the Cargo target root if needed.

```sh
root="${CARGO_TARGET_DIR:-$PWD/target}"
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

## Android Vulkan

Borrow the canvas instance, physical device, device, queue and queue family. Keep queue submissions externally synchronized. Use `dui_world_frame_vulkan_v1` with prepare set to 1 for frame-specific shader polling or 0 for drawing. The four output words are ready count, total, parallel flag and reserved space during preparation, or image, memory, allocation size and usage during drawing. The existing resolve is bottom-left, R8G8B8A8_UNORM, optimally tiled, SHADER_READ_ONLY_OPTIMAL, one mip and one sample. Keep layout and queue ownership consistent across Skia reads and the next render. Retire resources only after GPU completion using the existing frame and completion serials or equivalent fences. A flush alone does not prove completion.
