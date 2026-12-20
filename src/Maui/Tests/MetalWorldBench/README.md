# Catalyst Metal WorldCheck

This offscreen arm64 Catalyst executable runs the combined WorldCheck scene on a Metal queue. One mode constructs and advances the native Rust scene directly. The other uses the MAUI add-on's World3DGl, including managed transforms, interop, Skia flushing and texture wrapping. Both use a .NET executable, a Skia Metal context and one native render call per frame. Neither presents a window. Process memory includes the runtime in both modes.

## Build

Use the matching DrawnUi.Rust integration branch and a Catalyst-compatible Skia build. From the Rust root run

```sh
CARGO_PROFILE_RELEASE_LTO=false cargo rustc --locked --release -p drawnui-add3d \
  --features metal-bench --target aarch64-apple-ios-macabi --lib --crate-type staticlib
export BRIDGE="$PWD/target/aarch64-apple-ios-macabi/release/libdrawnui_add3d.a"
```

Adjust BRIDGE if using a separate Cargo target directory. From this project directory run

```sh
dotnet build -c Release -f net10.0-maccatalyst -p:TargetFrameworks=net10.0-maccatalyst \
  -p:RuntimeIdentifier=maccatalyst-arm64 -p:WorldBridge="$BRIDGE" \
  -p:CreatePackage=false -p:GeneratePackageOnBuild=false
```

Use the Apple Frame hiding fix when building the shared project with CS0108 as an error. For an older local test checkout, the benchmark build can use `-p:WarningsAsErrors=`. Keep the timing feature confined to test binaries. It retains the last command buffer per rendering thread until the wait.

## Run

Use the same executable and power conditions for each pair. Turn off Metal validation for timing. Run validation separately. Reverse the mode order on the next run and use fresh output directories.

```sh
exe=bin/Release/net10.0-maccatalyst/maccatalyst-arm64/MetalWorldBench.app/Contents/MacOS/MetalWorldBench
out=$(mktemp -d)
for mode in rust net
do
  mkdir "$out/$mode"
  BENCH_OUTPUT="$out/$mode" BENCH_MODE="$mode" /usr/bin/time -l "$exe" >"$out/$mode/run.log" 2>&1 || exit 1
  grep -E 'setup=|wall=|maximum resident|peak memory' "$out/$mode/run.log"
done
for phase in first reload
do
  for frame in combined reset
  do
    cmp "$out/rust/$phase-$frame.png" "$out/net/$phase-$frame.png" || exit 1
  done
done
```

Each process creates a world, warms shaders, discards 180 frames at 1280×720 with verified 4× MSAA, and measures 1,200 frames. It then repeats with a fresh world on the same queue. Setup and first completed frame times both start at scene creation. They exclude process and device initialization. System shader caches may survive process restarts.

The output lists median and nearest-rank p95 in milliseconds. CPU covers pose update through command submission. GPU uses the completed Metal command buffer's timestamps. Wall time includes waiting for that frame before submitting another. This measures serialized latency, so converting it to presented FPS would be misleading. The two readbacks run outside the timed loop at the same pose, with effects enabled and after reset. Check both against the baseline and inspect the images. See dev/World3D-native.md for linking details.

## M1 Catalyst measurements, 20 December 2026

The baseline used the renderer from Rust `437b89895` with timing hooks and the C# bridge from `214f8532f`. Rust `5230d191d` includes the changes. Both used .NET 10 Release, a locally built Catalyst Skia archive, the same shader sources, and no Metal validation during timing. The first pair ran Rust then .NET, the second .NET then Rust. Each cell below gives the median of four run medians and the median of four run p95s. Each run covers 1,200 measured frames after 180 warmup frames. RSS is peak process memory from /usr/bin/time, rounded to 0.1 MiB.

| Path | Wall ms | CPU submit ms | GPU ms | Peak RSS MiB |
| --- | --- | --- | --- | --- |
| Rust before | 7.11 / 8.04 | 1.21 / 1.83 | 5.37 / 5.54 | 147.8–147.9 |
| Rust after | 6.64 / 7.45 | 1.06 / 1.46 | 5.16 / 5.44 | 147.4 |
| .NET before | 7.27 / 8.05 | 1.29 / 1.86 | 5.43 / 5.54 | 149.9–150.0 |
| .NET after | 6.93 / 7.50 | 1.11 / 1.50 | 5.29 / 5.45 | 149.6 |

Alternating five-frame blocks in a separate diagnostic build isolated two costs. Inline instance bytes saved 0.13–0.28 ms of median CPU submission across four runs. Bypassing the idle full-screen camera pass saved 0.07–0.14 ms of median GPU time. The latter requires an unchanged view projection, no heat haze and a finish pass that writes opaque alpha. Object motion stays enabled. Background load and GPU clock changes affect these small differences. The table does not isolate language overhead.

The first baseline process took 3,135 ms through its first GPU completion, including 3,116 ms of setup. Subsequent baseline starts took 30–32 ms. Caches were not purged. After the change, Rust starts took 30.7–33.6 ms and reloads 21.1–21.7 ms. Managed starts took 32.5–38.5 ms and reloads 21.5–21.6 ms. No cold-start speedup was established.

All 16 post-change PNGs matched their baseline counterparts byte for byte. A separate Metal validation run also matched. Reset reduced the scene from ten batches to two and cleared screen, planar and probe counters while retaining the two shadow batches. These numbers apply only to this offscreen Mac workload.
