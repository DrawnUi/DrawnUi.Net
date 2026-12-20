# Isles Metal smoke test

On macOS, build the Rust bridge from the DrawnUi.Rust root.

```sh
cargo rustc --locked -p drawnui-add3d --features net-world --lib --crate-type cdylib
```

From this test directory, point WorldBridge at the resulting library. The output directory is optional and defaults to the system temporary directory.

```sh
MTL_DEBUG_LAYER=1 dotnet run -p:WorldBridge=/absolute/path/to/libdrawnui_add3d.dylib -- /tmp/isles
```

The test runs the shared Isles page and its Build and Frame callbacks on an offscreen Metal-backed Skia context. It checks shader preparation, drawing, shadows, image content, resizing, and switching MSAA off. It writes two PNGs. The test omits the MAUI window and HUD.

For a MAUI iOS build, supply the architecture-matched static library as WorldBridge when building the Add3d project. Build the library with the same Cargo command using `--target aarch64-apple-ios --crate-type staticlib` in place of `--crate-type cdylib`. The native library must also be linked into the final app.
