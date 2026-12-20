# Add3D Alpha readiness · 2026-12-20

**Decision — hold cross-platform Alpha.** Windows and web are development previews. Successful compilation does not establish native loading, backend dispatch or feature equivalence.

## Alpha audit · 0 of 5 closed · 5 remaining

**Current work is #4 Android Vulkan. #5 Metal runs in parallel.** Numbers match work order below. Each checkpoint stays open until its remaining checks pass.

| # | Checkpoint | Verified progress | Next check |
| --- | --- | --- | --- |
| 1 | Branches and repeatable builds | 8 conflicts resolved. [Rust](https://github.com/DrawnUi/DrawnUi.Rust/tree/add3d-alpha) and [.NET](https://github.com/DrawnUi/DrawnUi.Net/tree/add3d-alpha) fetched and integrated on Mac. Windows WPF smoke passed. | Rebuild from clean checkouts with pinned Skia archives and declared dependencies. |
| 2 | Windows packages and web linking | Local x64 packages contain tested DLL when configured. | Run clean NuGet consumers, ARM64, MAUI Windows and packaged Wasm. |
| 3 | Public feature parity | Model and Scene present in 14/14 inspected .NET assemblies. World3D present in 10/14 including local Android work. | Integrate 4 Apple MAUI targets and verify feature behavior separately. |
| **4** | **Android Vulkan** | BV8800 native Rust frame, adaptive run, hot resume and distance fades verified. MAUI .NET 10 Vulkan dial and shadow transition passed. | Verify advanced effects and device loss. |
| **5** | **Metal, desktop and React** | Mac agent reports Coast, Isles and Atelier on M1. | Integrate Metal changes and verify missing Scan pass. Verify Apple mobile, desktop hosts, React and matched Three.js scenes. |

Assembly counts include separate .NET 9 and 10 targets. Missing World3D targets in Windows integration checkout are iOS and Catalyst on both versions. Mac agent has compiled those separately. Presence checks cover names only. They cannot prove GPU output or performance.

## Integration · 2026-12-20

Rust branch `add3d-alpha` at `2d4f1fd` combines snapshots `7ce6de3` and `9e6d7d9`. All 8 conflicts resolved. Original working trees remain independent. Integration branches pushed at Rust `2542426` and .NET `dea5cbf9d`. No package release.

- Windows release tests with `net-world,coast-tuned` passed 146 library, 4 Atelier and 96 Coast tests. Fetch ignored studio.hdr before building Atelier. Rebuilt Windows x64 net-world DLL passed WPF .NET 10 smoke with 1/1 programs, 2 batches, 396 triangles, 218 colors, resize 557 to 657 and GL error 0.
- BV8800 Mali-G57 MC2, Android ARM64 native Coast with COAST_TRACE=1, isolated app ID net.drawnui.coast.alpha. Confirmed Vulkan 1.1, first submission 22 programs, 106 main, 56 reflection and 0 shadow batches. Cold interval to frame 2 was 3516 ms. Dry midday autopilot frames 121–1524 averaged 38.25 FPS, median 25.26 ms, p95 31.44 ms, worst 489.12 ms. Adaptive internal resolutions 1093×498 and 1202×548. Tunnel subset 287 intervals at 38.58 FPS. CPU frame intervals include presentation waits, no GPU timing. Background and hot resume showed moving frames in same process.
- Android Skia bindings 0.153.8 used cached native 0.153.7 ARM64 archive locally. Source diff 53f72c4e to 384c7141 contains only version changes in 2 Cargo manifests. Rebuild matching artifact before packaging.
- Follow-up Vulkan diagnostic on same BV8800 traced 487 ms and 152 ms to 2 first-use constant-alpha pipelines. Over 460–640 m, worst interval dropped from 502.8 ms to 41.3 ms after preparing fade variants, then 36.0 ms on relaunch. Interval to frame 2 changed from 3031 ms to 3754 ms on first run, then 642 ms with saved cache. Adaptive settings, separate autopilot runs, no frame lock. Empty-cache startup still needs work.
- Rust commit `2542426` passed 147 library tests. BV8800 release with compile diagnostics removed and frame logging enabled, warm cache: 641 ms interval to frame 2, then 38.15 FPS over 1831 intervals from frame 121, median 25.57 ms, p95 31.94 ms, maximum 102.92 ms. Across 460–640 m worst interval was 67.56 ms including partial next lap. No sustained 60 FPS claim.
- Initial Android gaps included MAUI World3D Vulkan interop, cold-start stall, separate shadow and advanced effects coverage, device loss. This run does not establish full renderer parity.

### Android startup experiment · checkpoint 4

BV8800, fresh app installs with same test package, 1421×647 initial render, 23 programs, 106 main batches and 56 reflection batches. Values measure interval to frame 2, excluding Android process startup. First 4 runs used parallel, serial, serial, parallel order. Separate caches ran last with diagnostic logging. No thermal controls or driver-wide cache reset.

| Pipeline preparation | Run 1 | Run 2 |
| --- | ---: | ---: |
| Serial | 4.823 s | 4.274 s |
| 4 workers sharing cache | 4.783 s | 4.152 s |
| 4 workers with separate caches | 6.402 s | 5.332 s |

Keep serial path and persistent cache. Shared-cache difference fell within run variation. Separate-cache experiment showed no benefit. See staged preparation results below.

## Before integration

- Rust web-seo at 00f9b60 plus local edits contains World3D. add3d-vulkan at 7c872f9 plus local edits has newer model work including morphs and material clear coat. Committed tips differ by 49 and 169 commits. Git merge-tree reports conflicts in Cargo.lock, Cargo.toml, drawnui-add3d/Cargo.toml and src/{layer,lib,render,render/vk_glsl,render/vulkan}.rs under that crate.
- .NET add3d-daylight at cb35c42c6 plus local edits contains new controls and bridge. net10 tip lacks World3D. Committed net10 and add3d-daylight tips have 55 and 107 unique commits, respectively. Dry merge reported 0 conflicts. Neither simulation includes working tree edits. No .NET branch merge or publication yet.
- Preserve dirty work separately before integration. Include new untracked files, shared shader inputs and generators. Build clean from pinned Rust, .NET, Skia and translator revisions. Run local packages in clean consumers without sibling repositories.

## Evidence by surface

| Target | Model and Scene | World3D | Evidence still needed |
| --- | --- | --- | --- |
| Rust Windows GL and Emscripten | integrated, 147 library tests | earlier Coast web traces | rerun web after shared edits and merged shaders |
| Rust Android | existing backend | Vulkan verified on BV8800 | MAUI and pass-specific comparison |
| Rust Apple and Linux | audit separately | M1 rendered Coast on Mac integration branch | C# Metal bridge, Apple mobile and Linux |
| OpenTK Windows x64 | built | WGL bridge exercised in .NET 10 suite, 10 tests total | clean consumer and device lifetime |
| WPF Windows x64 | built | .NET 10 accelerated ANGLE smoke, 1/1 warm-up, 2 batches, 396 triangles, 212 colors, width 557 to 657, GL error 0 | teardown, context recreation, device loss and package install |
| MAUI Windows | built | ANGLE .NET 9 and 10 compiled | actual WinUI GPU presentation, resume and resize |
| Blazor .NET 10 | built | earlier Isles and Christmas playback with linked archive | repeat from packaged archive, mobile and Safari |
| Standalone Wasm .NET 10 | built | API present | link archive, exercise real app |
| MAUI Android | built | .NET 10 arm64 Vulkan on BV8800 | .NET 9 runtime, device loss and missing render passes |
| MAUI iOS and Catalyst | built | absent | Metal renderer and binding, device verification |
| OpenTK Mac and Linux | portable managed assembly | Windows/browser runtime guard | native backend and actual desktop tests, independent of Catalyst |
| React | SkiaModel3D and SkiaScene3D source | no World3D export found | separate CanvasKit integration decision |

## Work order

1. Reconcile branches and establish repeatable builds. Inspect source and binary API inventories separately. Keep Rust first, C# changes and bridge in same patch. Verify a real host before ticking support.
2. Finish Windows packaging and web linking. Local x64 WPF, OpenTK and MAUI NuGets contain exact tested DLL when packed with Add3DWorldWinX64. Validate package dependencies, ABI version mismatch diagnostics, stock ANGLE, cold load, recreation, cleanup and ARM64. Browser samples still link local archives. Resolve build warnings before distribution. NU1903 was reported for Microsoft.Extensions.Validation 10.0.7 and 10.0.15 in Blazor, NU1902 for Microsoft.Build.Tasks.Git 8.0.0 in MAUI. SDK flags .NET 9 mobile workloads as unsupported.
3. Reconcile public features. C# bridge covers indexed meshes and copies, maps, clear coat, fog, points, glow, probes, wetness, planar and screen reflections, particles, rain, motion, post and warm-up. Audit gaps including Rust group hierarchy, distant LOD selection, ribbons, scatter, local environment zones and custom material stages. Shared Model/Scene work needs separate clear-coat, glass, animation, pick and codec fixtures across GL, Vulkan and Metal. Windows codec bridge remains optional. Draco pending.
4. Android Vulkan in progress. Current Rust path has shadows, mirror and shutter/heat pass. Do not assume dynamic probes, selective planar, SSR, object blur, volumetric fog, grading or warm-up from shared shaders. Match passes or explicitly report unavailable capability. Avoid forced GL fallback. Validate C# on same hardware, camera and internal resolution as Rust, with median/p95 frame times, memory and thermal behavior.
5. Apple Metal and dedicated desktop, followed by independent React web coverage. Require sample output, visual fixtures and performance by backend. Compare identical workloads to Three.js before making performance claims.

## Repeatable checks

Run from .NET checkout after Release builds. See Add3d-parity.md for native bridge recipe. Smoke project defaults to sibling DrawnUi.Rust/target/release/drawnui_add3d.dll. Use WorldBridge to override.

    pwsh -File dev/check-add3d-api.ps1
    pwsh -File dev/check-add3d-api.ps1 -RequireWorld
    dotnet run -c Release --project src/Wpf/Tests/World3DSmoke
    dotnet pack src/Wpf/Addons/DrawnUi.Wpf.Add3d -c Release -p:Add3DWorldWinX64=<absolute-dll-path>

Normal check inspects 14 platform-specific assemblies for public type and selected member names, excluding platform-neutral MAUI placeholders. Strict check intentionally fails until missing mobile hosts are covered. Neither examines method signatures or rendered output. Smoke test alone reads back pixels. Production renderer borrows GPU texture.


### Android Vulkan follow-up · local integration

- Rust Coast now requests warm-up after configuring first frame. Initial setup still blocked for ~1.03 s. 35 variants completed 4.121 s from scene setup on fresh install, 0.465 s cached. 282 progress ticks, maximum measured gap 23 ms after initial setup. Fresh-install repeats took 3.926 to 4.343 s. Verified 7/35 visible on splash. Black interval remains before first progress. Different pass list from experiment above. No like-for-like cold speedup claim.
- MAUI .NET 9 and 10 Android add-on assemblies built with World3D symbols. Only .NET 10 executed on BV8800 arm64. WPF and MAUI dial scenes with same geometry and camera, different blue finish, reached 1/1, 2 batches and 396 triangles. WPF x64 209 to 218 colors, width 557 to 657, GL error 0. MAUI used Vulkan canvas device and queue, no pixel readback in bridge. Confirmed moving hand, MSAA off/on, 1080×2145 to 936×1785 and back, hot resume same PID.
- Fixed-pose C# shadow check at frames 601 and 901 on BV8800 switched 0 to 2 shadow batches. Bridge now scales default bias to shadow texel size. Stripes disappeared on lit face while hand still casts visible shadow. Check contact on larger scenes separately. OpenTK WorldBridgeTests passed 1/1.
- Build Rust dev/net-world-android.ps1, pass printed property to dotnet build src/Maui/Tests/World3DSmoke -c Release -f net10.0-android. Clean host outputs when switching native binaries. Incremental build once failed at MauiApplication.n_onCreate. No packaged Android support claim.
- Mac agent reports .NET 9/10 iOS and Catalyst builds, Catalyst ARM64 native bridge, Isles HUD and Atelier exploded and macro views. 135 Add3D tests passed there. Isolated Skia patch needed for Catalyst. No simulator or physical iPhone run and Scan custom post pass missing. Changes remain on Mac.

**Vulkan capability limits on add3d-alpha.** A compiled World3DGl method does not guarantee Vulkan pass execution. Android renderer currently schedules shadow, mirror, main and camera motion / heat-haze passes. Do not advertise dynamic probe capture, SSR, selective planar SSR, per-object velocity blur, volumetric fog or PostProcessing3D bloom, depth of field and grading on this backend. GL and WebGL2 use separate pass scheduling. Verify each effect with fixed camera and output comparisons.
