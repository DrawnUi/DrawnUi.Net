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

## Android Vulkan

Borrow the canvas instance, physical device, device, queue and queue family. Keep queue submissions externally synchronized. Use `dui_world_frame_vulkan_v1` with prepare set to 1 for frame-specific shader polling or 0 for drawing. The four output words are ready count, total, parallel flag and reserved space during preparation, or image, memory, allocation size and usage during drawing. The existing resolve is bottom-left, R8G8B8A8_UNORM, optimally tiled, SHADER_READ_ONLY_OPTIMAL, one mip and one sample. Keep layout and queue ownership consistent across Skia reads and the next render. Retire resources only after GPU completion using the existing frame and completion serials or equivalent fences. A flush alone does not prove completion.
