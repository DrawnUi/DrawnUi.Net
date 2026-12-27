# Add3D Alpha readiness · 2026-12-23

Christmas 2026 NuGets are public previews. Add3D Alpha has not shipped. React supports embedded models and scenes. React World3D is outside release scope by design. Use Rust for full World3D on web.

[Feature register](Add3d-features.md) · [Searchable view](Add3d-features.html)

2026-12-21 · Checkpoint 3. Density3D opt-in. Windows bridge checked 1×, 3× and 3.5× inputs. Blazor Isles initial scene viewports were 1280×720 on 1280×720, 1520×855 on 1920×1080, and 1442×663 on 2622×1206 (Chrome forced 3× device scale). GL errors 0. Android ARM64 bridge built. Physical Android and C# iPhone density checks remain open.

2026-12-21 · Checkpoint 5. Native Mac Coast and C# Isles rendered 1520×855 on 2304×1296 Retina. Mac hosted C# at simulated 2622×1206, 3× scale started at 1442×663 and recovered to 1681×773. Global RenderScale 0.8 preserved initial size. At 75% pin, rounding half pixels away from zero gives 1967×905 to match Rust. Blazor regression check on 2670×1230 canvas changed 1468×676 to 1469×677 at 55%. Physical iPhone Rust Coast started at 1442×663 on 2622×1206 with 25–100% bounds. No sustained performance claim during thermal throttling.

2026-12-21 · Checkpoint 3. Auto targets half host refresh. WPF smoke exercised Rust controller through C# bridge at simulated 60/90/120/144 Hz, including recovery. Blazor Isles under injected delay stepped 3D viewport from 1200×720 through 1080×648 and 960×576 to 840×504, keeping canvas size and GL error 0. Android and Apple device checks for this change remain open.

**Release blocker (2026-12-25): Windows 3D needs the Visual C++ runtime.** `drawnui_add3d.dll` imports MSVCP140 and VCRUNTIME140, x64 and ARM64, in every package so far. Ship the runtime files in the packages with the next library set and check on a Windows without the runtime. Details: Windows x64 row of the [feature register](Add3d-features.md).

**Decision — hold cross-platform Alpha.** Windows and web are development previews. Successful compilation does not establish native loading, backend dispatch or feature equivalence.

## Alpha audit · 1 of 5 closed · 4 remaining

**Current work is #2 packaging, #3 API parity and #4 Android Vulkan. #5 Metal integration and runtime verification are in progress.** Numbers match work order below. Each checkpoint stays open until its remaining checks pass.

| # | Checkpoint | Verified progress | Next check |
| --- | --- | --- | --- |
| 1 | Branches and repeatable builds | 8 conflicts resolved. [Rust](https://github.com/DrawnUi/DrawnUi.Rust/tree/add3d-alpha) and [.NET](https://github.com/DrawnUi/DrawnUi.Net/tree/add3d-alpha) fetched and integrated on Mac. Windows WPF smoke passed. | Closed for Windows integration baseline. Clean Rust 964107c passed 149 tests and clean .NET f7b6f941f ran WPF with rebuilt DLL, 217 colors and GL error 0. Other hosts tracked separately. |
| 2 | Windows packages and web linking | WPF, OpenTK and MAUI Windows x64 plus Android arm64 clean NuGet consumers passed on 9 and 10. Both Wasm hosts ran from local packages. | Windows ARM64 runtime and distribution checks. |
| 3 | Public feature parity | Model and Scene present in 14/14 inspected .NET assemblies. 413 World3D public signatures match across 14/14 targets with Apple feature enabled. | Verify behavior, native loading and remaining Rust-only features separately. |
| **4** | **Android Vulkan** | BV8800 Vulkan on native Rust and MAUI .NET 9 and 10. Shadows, dynamic probes, SSR, planar, motion, grade, bloom, focus and volume exercised. | Simulated fallback passed. Verify real device loss, EGL warning and MAUI presentation p95. |
| **5** | **Metal and desktop** | Mac agent reports Coast, Isles and Atelier on M1. Visibility and parenting verified on M1 AppKit, Catalyst, iOS Simulator and iPhone 16 Pro. | Compare Metal and Vulkan pixels and timings. Verify Intel Mac, resizable desktop hosts and matched Three.js scenes. |

Assembly counts include separate .NET 9 and 10 targets. Apple targets use WorldBridge for source builds or Add3DWorldApple when packing. Windows cross-check uses isolated managed builds with WORLD3D_METAL defined. Default packages without bridge still omit World3D on Apple. Type presence checks and World signature comparisons cannot prove GPU output or performance.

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
| Rust Windows GL and Emscripten | integrated, 150 library and 96 Coast tests | earlier Coast web traces | linked archive verified on both .NET browser hosts |
| Rust Android | existing backend | Vulkan verified on BV8800 | Long soak and device loss |
| Rust Apple and Linux | audit separately | M1 rendered Coast on Mac integration branch | physical Apple devices and Linux |
| OpenTK Windows x64 | built | WGL bridge exercised in .NET 10 suite, 10 tests total | clean .NET 10 package consumer passed including LOD, device lifetime remains open |
| WPF Windows x64 | built | .NET 10 accelerated ANGLE smoke, 1/1 warm-up, 2 batches, 396 triangles, 212 colors, width 557 to 657, GL error 0 | teardown, context recreation and device loss |
| MAUI Windows | built | ANGLE .NET 9 and 10 GPU smoke and control resize | resume and packaged app |
| Blazor .NET 10 | built | Isles verified from local packages | mobile and Safari |
| Standalone Wasm .NET 10 | built | Isles verified from local packages | independent mobile and Safari runs |
| MAUI Android | built | .NET 9 and 10 arm64 Vulkan on BV8800 | Device loss and p95 investigation |
| MAUI iOS and Catalyst | Atelier verified on Mac agent | Metal integrated, opt-in Apple package | broader device and Intel desktop coverage |
| Standalone Mac arm64 | outside package scope | M1 offscreen package verified | window, control integration and physical display timing |
| OpenTK Mac and Linux | portable managed assembly | Windows/browser runtime guard | native backend and actual desktop tests, independent of Catalyst |
| React | SkiaModel3D and SkiaScene3D source | World3D intentionally excluded | model and scene embedding only, outside Alpha gates |

## Work order

1. Reconcile branches and establish repeatable builds. Inspect source and binary API inventories separately. Keep Rust first, C# changes and bridge in same patch. Verify a real host before ticking support.
2. Finish Windows packaging and web linking. Local x64 WPF, OpenTK and MAUI NuGets contain exact tested DLL when packed with Add3DWorldWinX64. Validate package dependencies, ABI version mismatch diagnostics, stock ANGLE, cold load, recreation, cleanup and ARM64. Checked both browser package paths in isolated consumers. Repository samples still use manual linking. Resolve build warnings before distribution. NU1903 was reported for Microsoft.Extensions.Validation 10.0.7 and 10.0.15 in Blazor, NU1902 for Microsoft.Build.Tasks.Git 8.0.0 in MAUI. SDK flags .NET 9 mobile workloads as unsupported.
3. Reconcile public features. C# bridge covers indexed meshes and copies, maps, clear coat, fog, points, glow, probes, wetness, planar and screen reflections, particles, rain, motion, post and warm-up. Audit gaps including Rust group hierarchy, ribbons, scatter, local environment zones and custom material stages. Shared Model/Scene work needs separate clear-coat, glass, animation, pick and codec fixtures across GL, Vulkan and Metal. Windows codec bridge remains optional. Draco pending.
4. Android Vulkan in progress. Combined run below covers primary passes on Android arm64. Confirm device loss recovery, check cold startup and sustained thermal behavior. Keep GPU presentation separate from callback rates.
5. Apple Metal and dedicated desktop. Require sample output, visual fixtures and performance by backend. Compare identical workloads to Three.js before making performance claims.

## Repeatable checks

Run from .NET checkout after Release builds. See Add3d-parity.md for native bridge recipe. Smoke project defaults to sibling DrawnUi.Rust/target/release/drawnui_add3d.dll. Use WorldBridge to override.

    pwsh -File dev/check-add3d-api.ps1
    pwsh -File dev/check-add3d-api.ps1 -RequireWorld
    dotnet run -c Release --project src/Wpf/Tests/World3DSmoke
    dotnet pack src/Wpf/Addons/DrawnUi.Wpf.Add3d -c Release -p:Add3DWorldWinX64=<absolute-dll-path>

Normal check inspects 14 platform-specific assemblies for public type and selected member names, excluding platform-neutral MAUI placeholders. World3D signatures are compared across assemblies that enable World3D. Strict mode requires World3D everywhere, including Apple. Use -AppleOutput <directory> for separate feature-enabled builds at <directory>/<tfm>/DrawnUi.Maui.Add3d.dll. This check does not verify native linkage or rendered output. Smoke test alone reads back pixels. Production renderer borrows GPU texture.


### Android Vulkan follow-up · local integration

- Rust Coast now requests warm-up after configuring first frame. Initial setup still blocked for ~1.03 s. 35 variants completed 4.121 s from scene setup on fresh install, 0.465 s cached. 282 progress ticks, maximum measured gap 23 ms after initial setup. Fresh-install repeats took 3.926 to 4.343 s. Verified 7/35 visible on splash. Black interval remains before first progress. Different pass list from experiment above. No like-for-like cold speedup claim.
- MAUI .NET 9 and 10 Android add-on assemblies built with World3D symbols. Initial run used .NET 10 on BV8800 arm64. See combined check below for .NET 9. WPF and MAUI dial scenes with same geometry and camera, different blue finish, reached 1/1, 2 batches and 396 triangles. WPF x64 209 to 218 colors, width 557 to 657, GL error 0. MAUI used Vulkan canvas device and queue, no pixel readback in bridge. Confirmed moving hand, MSAA off/on, 1080×2145 to 936×1785 and back, hot resume same PID.
- Fixed-pose C# shadow check at frames 601 and 901 on BV8800 switched 0 to 2 shadow batches. Bridge now scales default bias to shadow texel size. Stripes disappeared on lit face while hand still casts visible shadow. Check contact on larger scenes separately. OpenTK WorldBridgeTests passed 1/1.
- Build Rust dev/net-world-android.ps1, pass printed property to dotnet build src/Maui/Tests/World3DSmoke -c Release -f net10.0-android. Clean host outputs when switching native binaries. Incremental build once failed at MauiApplication.n_onCreate. No packaged Android support claim.
- Mac agent reports .NET 9/10 iOS and Catalyst builds, Catalyst ARM64 native bridge, Isles HUD and Atelier exploded and macro views. 135 Add3D tests passed there. Isolated Skia patch needed for Catalyst. Later Mac report below supersedes initial Scan and simulator gaps. Changes remain on Mac.

**Vulkan capability limits on add3d-alpha.** A compiled World3DGl method does not guarantee Vulkan pass execution. Android now schedules shadow, mirror, main, camera motion, heat haze, object blur, dynamic probes, SSR and selective planar passes. GL and WebGL2 use separate pass scheduling. Verify each effect with fixed camera and output comparisons.

Android Vulkan development update. World3D.post_processing and volumetric_fog use same finish and volume shader sources and uniforms as GL. C# World3DGl.SetPostProcessing and SetVolumetricFog use existing bindings. Verified grading, bloom, focus blur, fog, combination with MSAA on/off and reset in MAUI .NET 10 on BV8800. Bloom uses quarter-size target. Fog and focus blur replay visible depth writers into single-sampled D16. Replay covers standard alpha cutoff but custom fragment discard and polygon offsets can differ. Avoid enabling extra passes without measuring frame time.

On Android Vulkan development builds set ScreenReflections on SkiaWorld3D and reflection on World3DGl.Add. Use SetReceiver(index,true) plus SetPlane for selective planar reflections. For local cubemap call SetSurface(index,reflection:1), SetReceiver(index,false,probe:1), and SetProbe with explicit subject indices. Use SetObjectMotion and SetShutter for opaque standard-vertex objects. ResetMotionHistory on cuts. Camera-depth replay and scratch targets cost bandwidth. D16 precision and custom fragment discard can differ from GL. Probe copies and mipmaps only scheduled faces. Replacing or moving probe abruptly invalidates others. Verified BV8800 MAUI .NET 10, development bridge only.

World3DGl.SetDistantLod(index, template, near, far) exposes Rust Node::set_distant_lod on add3d-alpha. Register both with Add, hide dedicated template using SetVisible(template,false) and keep its transform slot. Supply same local origin. Target uses template base mesh and material at camera distance >= far, keeps that choice until distance < near, and keeps its own transform. ClearDistantLod(index) restores base geometry. Use matching net-world bridge with dui_world_lod_v1 and dui_world_visible_v1. Rebuild native or Wasm bridge before calling. Apple integration separate.

### Android combined workload · BV8800

Arm64 Release, full 1080×2144, 4x MSAA requested, no adaptive resolution. Rust WorldCheck versus MAUI World3DSmoke with combined intent. Same rotating hand and dial, 396 triangles, 11/11 warm-up, 512 px shadows, 2 probe faces, selective planar, SSR, object and camera motion, fog, bloom and focus. SurfaceFlinger presentation timestamps after 5 s warm-up. MAUI uses activity window and Rust uses SurfaceView. These measure host presentation, not GPU duration. PSS is process snapshot including runtime. MAUI smoke disables AOT and trimming.

| Host | Presented FPS, 2 runs | Median ms | p95 ms | Total PSS KiB |
| --- | --- | --- | --- | --- |
| Rust | 15.77 / 15.78 | 65.47 | 65.55 / 65.56 | 177103 / 191114 |
| MAUI .NET 10 | 15.47 / 15.40 | 65.47 | 87.31 / 87.33 | 337486 / 334486 |
| MAUI .NET 9 | 15.40 / 15.35 | 65.47 | 87.33 / 87.30 | 341545 / 325496 |

First series used cached native Skia 0.153.7 with 0.153.8 bindings. .NET 10, Rust, Rust, .NET 10, then .NET 9 twice. View changes with update count. No thermal controls or fixed phase alignment. At Android default scale 0.8, MAUI .NET 10 presented 23.27 FPS in separate run. Never compare that to full resolution as host speedup. .NET 9 workload warned NETSDK1202. Relaunch with task clearing twice produced 3 independent warm-ups and continued rendering within same .NET 9 process. This does not simulate VK_ERROR_DEVICE_LOST.

### Rebuilding local alpha · Rust 964107c

- Use rust-skia 384c7141d9ce6a944f0e3243e82ac3012ecfee01 as sibling of Rust repo. Match 0.153.8 archive key starting with 384c7141d9ce6a944f0e. Android arm64 Vulkan release URL returned HTTP 404 during check. Run `./dev/skia-binaries.ps1 -Android aarch64-linux-android` with NDK 26, then `./dev/net-world-android.ps1 -TargetDir "$PWD/target/a/android"`. Local ARM64 archive SHA256 was 9334FA306EC0DC609F2E0B6A9B2F436C2CB7EA3DFA6CFB7CDA002562C4C3C36F. Local archive digest identifies this run only. For other cargo builds set SKIA_BINARIES_URL to file URI ending in /target/skia-bin/skia-binaries-{key}.tar.gz.
- Recreate sibling repos from dev/winit-android and dev/android-activity-null-text instructions. Replayed 3 winit patches and 1 activity patch with git am on Windows. Resulting trees match development checkouts a07f6b67dd01502de10986bdbf436a57764a7404 and d63ff3573b7a16a3ba7d3811fe4f1d9fcbf25d15 respectively.
- Install matching native bridge when using SetVisible, SetDistantLod or ClearDistantLod. Windows OpenTK regression covers both transitions, invalid indices, hysteresis, restoration and combined passes. WPF .NET 10 resize passed with 218 colors and GL error 0.

### Repeat with matching native Skia 0.153.8

- Clean Rust checkout 964107c, Cargo offline and locked, fresh siblings with patches reapplied, cached Windows archive and fresh target. 149/149 library tests. Integration checkout 96/96 Coast tests.
- Local NuGet WPF 1.0.0-alpha.964107 consumer outside repo. Only package reference to DrawnUi.Wpf.Add3d. No project or DLL reference. Verified native SHA256 equals Rust output. 217 colors, 557 to 657 resize, GL error 0.
- Rebuilt ARM64 Skia key 384c7141d9ce6a944f0e. Combined stress scene on BV8800 in Rust, .NET 10, .NET 10, Rust order. Rust 15.76 / 15.80 FPS with p95 65.55 ms. MAUI 15.39 / 15.41 with p95 87.36 / 87.30 ms. Median 65.47 ms all 4 runs. PSS 178367–193673 KiB Rust, 337310–342495 KiB MAUI. Separate aborted sequence excluded after ADB timeout. Timing script in examples/worldcheck/measure.py.
- Android MAUI .NET 10 LOD fixture produced 396, 396, 24, 24, 396 triangles with 2 visible instances. WorldCheck and World3DSmoke exercise shared passes. No full-scene parity claim for Coast on Android.
- Same Skia rebuild with .NET 9 returned 15.40 / 15.38 FPS, median 65.47 ms, p95 87.32 / 87.31 ms, PSS 345359 / 329290 KiB. All 5 LOD steps matched .NET 10.
- Linked fresh Emscripten static bridge into local Blazor Isles Release. Chrome WebGL2 Intel Arc ANGLE D3D11, 1200×720. 583 animation frames with instanced draws over 9991.5 ms, p95 16.9 ms, 0 readPixels calls during measurement, GL error 0 at end. Source-linked run. No packaged Wasm claim.

World3D Wasm package opt-in on add3d-alpha. Build matching Rust bridge with IslesBlazor/BuildWorld.ps1. Pack DrawnUi.Blazor.Add3d or DrawnUi.Web.Add3d with -p:Add3DWorldWasm=<absolute path to prepared drawnui_add3d.a>. In net10.0 browser executable referencing that package, set `<Add3DEnableWorld>true</Add3DEnableWorld>` and install wasm-tools. Package imports native archive and WebGL2 flags through buildTransitive. Do not also supply NativeFileReference for same archive. Model/Scene users do not need to opt in. Source projects and packages built without archive still require manual linking. Local Alpha only.

Windows packaging on add3d-alpha. Supply -p:Add3DWorldWinX64 and -p:Add3DWorldWinArm64 with absolute paths to matching net-world DLLs for corresponding NuGet runtime folders. ARM64 cross-build and 30 World3D exports verified. WPF and OpenTK package contents checked for both architectures. Runtime verified on Windows x64 only. Blazor and standalone Wasm package-only Isles ran in Chrome with Add3DEnableWorld. Standalone game host should call StartLoop after first draw.

### Browser and Windows packages · local feeds only

Local package inputs included exact byte-matched DLLs or prepared Emscripten archive. No remote publication. WPF and OpenTK ran with package references on .NET 9 and 10. OpenTK exercised LOD, reflection, volume, motion and reset. WPF returned 212 colors on .NET 9 and 217 on .NET 10. ANGLE GL error 0 on resize. Windows ARM64 binary contains same 30 dui_world_ exports as x64. ARM64 execution unverified.

Browser consumers outside checkout used only local DrawnUI NuGets, shared Isles source/assets, wasm-tools and Add3DEnableWorld=true. No explicit NativeFileReference, project references or manual bridge flags. Blazor 576 frames / 9991.5 ms, p95 17.0 ms. Standalone DrawnUi.Web 571 frames / 9991.7 ms, p95 23.9 ms with game loop started after first paint. Desktop Chrome WebGL2, ANGLE Intel Arc D3D11, 1200×720, 0 readPixels during measured range and final GL error 0. Counts use animation callbacks with instanced draw calls, not compositor timestamps. No speed ranking from these isolated runs.

### Windows MAUI and bridge check

Run src/Maui/Tests/World3DWindows with `-p:WorldBridge=<absolute path to DLL>` on matching Windows host. Stock ANGLE x64, MAUI .NET 9 and 10 reached 1/1, 2 batches and 396 triangles. Control width changed from 504 to 456. GPU-backed image readback returned 221 and 219 colors respectively. Smoke uses offscreen window and readback for assertions. Does not test latency to monitor or device loss.

Run `./dev/check-world-bridge.ps1 -Assembly <managed DLL> -Bridge <native DLL, SO or prepared archive>` with LLVM tools. Each of 8 Windows/browser assemblies matched 29 imports. Each Android assembly matched 28 after excluding unused GL declarations. Tool inspects symbols, not struct layout or calling convention. Check-add3d-api.ps1 now requires World3D on Android plus public LOD and visibility methods. 10 local targets pass. Full audit still fails because 4 Apple assemblies built on Windows lack World3D. Mac work needs integration and rerun.

BV8800 extended run at matched size and same settings, approximately 96 seconds per host after warm-up. Rust 1512 intervals at 15.72 FPS, p95 65.56 ms. MAUI .NET 9 1484 intervals at 15.37 FPS, p95 87.30 ms. Android thermal status 0 throughout. Reported GPU temperature stayed exactly 54.494 °C every poll, so temperature trend inconclusive. Window presentation times cannot isolate cause of tail latency. Real device loss and long-duration thermal performance remain open.

### Local package and host checks

MAUI Windows x64 test consumers outside checkout used local DrawnUi.Maui.Add3d NuGet and no manual native references. Both .NET 9 and 10 returned 1/1 ready, 396 triangles, 219 colors and width 504 to 456. Both Windows runtime folders included in package. No Windows ARM64 execution.

BV8800 incremental .NET 10 Release host failed before Vulkan startup. Broken libxamarin-app.so lacked exported MauiApplication_n_1onCreate callback. Clean host rebuild restored it and passed 396 → 396 → 24 → 24 → 396 triangle sequence. Check-Net10Apk.ps1 rejected broken APK and accepted clean APK. Confirms failure mode only. Root cause of incremental packaging remains open. Do not apply static JNI test to .NET 9.

### Mac agent report · separate commits

Mac-only Rust 798557a2f and .NET 7f5fd3d63. Agent reports Catalyst and iOS 26.5 simulator rendering of Atelier Scan, Macro, Inspect and Isles. Simulator needed pipeline archive bypass and 256-byte uniform offsets. Agent reports 132 Rust and 137 .NET tests passed plus Apple builds for .NET 9 and 10. See physical iPhone results below. Merged Windows changes and combined ABI were unverified in this run. Mesh parent LOD affects own mesh only. Group-level subtree replacement remains open.

### API parity and local NuGet follow-up

- Clean package-only MAUI Android arm64 Release consumers using SDK 10.0.405 on BV8800 passed 396 → 396 → 24 → 24 → 396 with .NET 9 and 10. Both APKs matched Rust bridge hash. SDK 11.0.101 rejected restore of multi-target Android test host due to unsupported net9.0-android. Keep repository SDK pin for comparisons. Do not promise .NET 9 support lifecycle.
- After package runs, metadata comparison found Android-only frame overload of PollShaderWarmup. Added same managed overload to GL and routed WarmUpAsync through it. Windows MAUI .NET 10 source host passed with 1/1 ready, 223 colors and resize 504 → 456. No native ABI change.
- check-add3d-api.ps1 compares 382 displayed public signatures on 10 local World targets using PowerShell Roslyn, including named parameters and optional values. Excludes World3DGl constructor because native contexts differ. Does not compare enum values, struct layout or implementation. Run with -RequireWorld to require Apple targets too. Package runtime checks predate overload. Repacked 5 local Alpha packages after overload. Matched 16 managed DLLs (including 2 MAUI base targets outside rendering matrix), both Android arm64 bridges, Windows x64 and ARM64 DLLs and both browser archives byte for byte against local outputs. No publication.
- Blazor Isles with rebuilt Wasm bridge and shared warm-up call, Chrome 1200×720. 466 instanced draw callbacks in 9991.6 ms, p95 33.5 ms. Sequential repeat 403 in 9974.9 ms vs previous source build 370 in 9941.5 ms, p95 50 ms both. 0 GL errors and 0 render-loop readbacks. Both under earlier rates. No controlled performance conclusion.

### Metal integration · supersedes initial separate-branch results

Merged Rust cd9deb3 and .NET 44bf509c0 on add3d-alpha. 149 Windows Rust tests passed on merge before Apple-only MSAA flag update. Mac agent verified frame MSAA selection and 396 → 396 → 24 → 24 → 396 LOD on Catalyst and iOS simulator using corresponding implementation. Baseline Metal combined workload skipped reflections and probe passes. Follow-up 437b898 / 214f8532 added them. Mac agent reports 10/10 programs ready, 0 additional pipelines across 3 frames, and verified draws on simulator and Catalyst. 140 Rust and 137 .NET tests passed on Mac. Windows retest passed 149 Rust tests and rebuilt Android arm64 bridge. No direct pixel or performance parity claim.

Use PowerShell 7 and run dev/check-add3d-api.ps1 -RequireWorld -AppleOutput <path> with isolated assemblies under <path>/<tfm>/DrawnUi.Maui.Add3d.dll. Windows cross-check built 4 Apple managed targets with WORLD3D_METAL enabled, without native linking. Real Apple hosts require native bridge per World3D-native.md. Referencing core library and System.Runtime during inspection resolved spurious nullable differences. 387 compared signatures, including accessors, on all 14 targets. Host constructors excluded. This check alone cannot verify static linking, P/Invoke layout or callback behavior.

### Full-scale performance checks · 2026-12-20

- [MetalWorldBench](../src/Maui/Tests/MetalWorldBench/README.md) on M1 Catalyst, 1280×720 at 4× MSAA. Median serialized frame latency including GPU wait improved from 7.11 to 6.64 ms Rust and 7.27 to 6.93 ms C#. p95 after changes 7.45 and 7.50 ms. 16/16 post-change images matched baseline. No display FPS or iPhone claim.
- Android BV8800 at 1080×2144, combined workload with moving object and static camera. MAUI .NET 10 before 15.37/15.38 FPS. Omitting unused transient depth alone 15.42/15.38 FPS. Also skipping identity camera reprojection 15.78/15.72 FPS. Rust with depth change 15.73/15.75 FPS, then 16.07/16.07. Repeated 16-second windows per build. Both medians ~65.47 ms. p95 stayed near 87.3 ms MAUI and 65.55 ms Rust. PSS varied, no measured memory win. Timings cover separate Android presentation layers, not CPU or GPU isolation.
- Dynamic captures retain 11/11 warm-up and scene counters. Closest pair among 6 before and 6 after averaged 0.62 levels absolute error per RGB channel on downsampled crop. Poses differ. No pixel equality claim.
- Initial MAUI Apple package lacked native GLSL translator. See subsequent Apple package checks below.

### Android callback versus presentation pacing

Use World3DSmoke and Rust examples/worldcheck/measure.py --pace --seconds 34 maui maui. Android 11 BV8800, full-scale Vulkan combined at 1080×2144. 360 consecutive render-thread intervals per run after warm-up. Median 63.27/63.32 ms, p95 65.25/65.09 ms, max 66.69/66.86 ms. No managed GC collections in either interval. Overlapping SurfaceFlinger activity-window samples 537/541 at 15.74/15.76 FPS, median 65.47 ms and p95 87.30/87.31 ms.

Separate 120-row gfxinfo framestats slice during second run showed DrawStart intervals p95 66.36 ms and FrameCompleted intervals p95 82.20 ms. QueueBufferDuration median 59.74 ms and p95 72.50 ms. Durations overlap GPU work. Do not add them to callback times or attribute all delay to MAUI. TextureView passes through Android UI composition, Rust SurfaceView uses separate layer. Investigate presentation path before changing C# allocation or shader translation. No claim of direct per-frame correlation.

### GL validation

Stationary reprojection bypass keeps heat haze, camera cuts, motion history reset and opaque alpha. Moving-object overlay remains separate. Windows Rust 150 tests and C# OpenTK WorldBridgeTests passed. Release Blazor Isles 1200×720, Chrome Intel Arc D3D11, 563 callbacks with instanced draws in 9991.7 ms, p95 33.3 ms, 0 readbacks during timing and 0 GL errors. No isolated GL speedup claim.

### Apple packaging and local release checks

MAUI now includes GLSL translator by default. World3D opt-in uses Add3DWorldApple when packing. See [native instructions](World3D-native.md). Mac agent reports Catalyst Release and iOS simulator Debug passed from isolated NuGet consumers. 29 World3D symbols in opt-in app and 0 in default app. Initial simulator Release failed at SetLighting. Fix 26db21061 isolates Mono/LLVM vector alignment issue behind private by-reference call. Mac agent confirmed all 22 values in Rust and rendered 396 triangles with 10/10 programs, shadows, reflections and probes on both Catalyst and simulator Release. No duplicate native symbols. Simulator reported 2 nonblocking assembly warnings. Physical iPhone verified separately below. Separate macOS dylib with shared C# sources passed.

DrawnUi.Net.World3D.Metal on add3d-alpha supports direct offscreen World3D on net10.0/osx-arm64. Host owns Metal device, queue and presentation. Pack with Add3DWorldOsxArm64 pointing to matching dylib. Keep separate from OpenTK add-on due to duplicate shared types. No SkiaWorld3D control or Model/Scene renderer in this package. See dev/World3D-native.md. Mac agent verified isolated M1 package consumer rendered with MSAA on and off and loaded packaged native binary. No public release.

Run dev/check-maui-add3d-package.ps1 -Package <nupkg> with same optional native path arguments as pack. Validates bundled translator, transitive targets and supplied native inputs. Windows run rejected stale .NET 9 Android library and accepted rebuilt package matching .NET 9/10 ARM64 Android plus both Windows architectures. dev/check-world-bridge.ps1 supports Apple __Internal and Mach-O symbol prefixes. Negative test against translator-only arm64 archive identified all 29 missing World3D exports.

### Checkpoint 4 · sustained combined workload

BV8800, 1080×2144, sequential 120 s per host after 5 s startup. Run python examples/worldcheck/measure.py --seconds 120 maui rust in Rust checkout. Includes presentation. No real device loss injected.

| Host | FPS by 30 s interval | Overall FPS | Median / p95 ms | PSS KiB at end |
| --- | --- | --- | --- | --- |
| MAUI .NET 10 | 15.73 / 15.72 / 15.70 / 15.75 | 15.72 | 65.46 / 87.30 | 330720 |
| Rust | 16.11 / 16.08 / 16.09 / 16.13 | 16.10 | 65.46 / 65.55 | 174926 |

Both stayed stable in these short windows. MAUI was 2.4% behind by average FPS with worse tail latency. PSS includes host and runtime. Battery sensor went from 28.2 to 29.2 °C across both runs. GPU temperature unknown. Separate Android presentation layers and sequential runs limit inference.

Android Vulkan fallback on add3d-alpha. World3D requires Vulkan. If DrawnView switches to GL after failure, World3D skips drawing, logs once and rejects new WarmUpAsync requests with PlatformNotSupportedException. Provide 2D fallback. No automatic recovery of World3D on GL.

World3DSmoke .NET 10 Release on BV8800 with --ez fallback true calls private host failure handler after 30 frames in test process only. Verified switch to MauiSKGLTextureView, 1 World3D warning, rejected warm-up and 12 subsequent refresh requests without crash. Android logged libEGL call without current context during GL startup. This simulates fallback, not actual GPU loss. Force-stop test process before retesting Vulkan.

### Checkpoint 5 · Coast renderer comparisons

Rust `add3d-alpha` at `effe602` shares camera traversal with horizontal mirrors on GL, Vulkan and Metal. No public API change. Rebuild matching bridge. Direct C# World3D has no horizontal mirror switch. Its selective plane API remains separate.

M1 Metal, 960×540, 4× MSAA, 300 frames per scene and build after warm-up, synchronous GPU completion. Yacht and traffic captures matched byte for byte. Disabling mirror changed 248909 pixels in yacht view. Disabling dynamic probes changed 1350 pixels in traffic. 142 Mac Release tests passed after fixing Apple import guard.

| Scene | Traversal median ms | CPU submission median ms | GPU median ms |
| --- | --- | --- | --- |
| Yacht | 2.454 → 1.960 | 5.050 → 4.821 | 8.052 → 8.305 |
| Traffic with probe | 1.673 → 1.334 | 4.602 → 4.426 | 8.142 → 8.402 |

Chromium WebGL2, Intel Arc via ANGLE D3D11, Coast High Rain. Fixed view 44 at 1080p yielded 11.7 → 9.9 ms median callback and 58.24 → 58.43 FPS. Moving 1080p trial yielded 4.53 → 2.16 ms collection and 50.67 → 48.89 FPS. Fixed 1440p yielded 38.41 → 39.51 FPS. Terminal RGB captures matched in all 3 comparisons. These runs support lower traversal cost. No consistent throughput improvement.

Rejected 4-tap shadow kernel after interleaved testing. GPU improvement inconclusive on Arc and M1. Channel changes up to 2/255. Separate color and depth blits and extra per-batch depth draws did not demonstrate savings either.

#### Adaptive GL and WebGL2 resize · 93df588

Coast instrumented Chromium WebGL2 replay, Intel Arc ANGLE D3D11, 2560×1440 High Rain. Prepared scene-sized resources before drawing. Kept sample counts, effect settings and scale schedule. Independent terminal RGB captures matched exactly. Excluded initial moving baseline affected by unrelated build load. Compared repeated baseline against changed build. Numbers below measure calls on CPU including driver waits.

| Measurement | Baseline | Prepared |
| --- | ---: | ---: |
| Fixed view 44, 42 forced resizes, median callback ms | 36.15 | 13.90 |
| Moving replay, 13 scale changes, median callback ms | 30.6 | 19.9 |
| Moving resize p95 callback ms | 69.3 | 57.6 |
| Median duration of next 3 display intervals ms | 66.7 | 50.0 |
| Moving 2 delayed allocations, median callback ms | 32.70 | 8.85 |
| Framebuffer checks across 15 allocation frames | 118 | 98 |
| Total time in framebuffer checks ms | 467.8 | 267.4 |
| Steady callback median ms | 5.8 | 5.9 |
| Overall FPS, 2600 frames | 52.7 | 52.6 |

No post-draw framebuffer checks observed in changed run. Long frame gaps outside callbacks persist in both builds. Scope is resize latency. No sustained 60 FPS claim.

Windows Release suite passed 151 tests. Android arm64 bridge rebuilt. No new on-device run for this patch. Rebuilt Rust Wasm and .NET 10 Blazor Isles Release on Windows Chromium with Intel Arc D3D11, 1200×720, 586 callbacks over 10008 ms, p95 16.8 ms, 0 readbacks and 0 GL errors. Isles exercises shared GL path, not Coast horizontal mirror.

### Moving Coast stall isolation

Chromium headless, Intel Arc ANGLE D3D11, High Rain, 2560×1440 output. Both 2100-frame replays below ran without GPU timer queries, forced waits or readbacks. GL errors 0.

| Replay | Gap near frame 1605 | 1650 | 1837–1838 | 2075 |
| --- | ---: | ---: | ---: | ---: |
| Adaptive schedule | 533 ms | 367 ms | 417 ms | 467 ms |
| Fixed 2048×1152 scene | 683 ms | 333 ms | 517 ms | 633 ms |

Fixed replay kept scene viewport through all 2100 frames. Framebuffer checks occurred only at frame 1997. Adaptive changes and timer queries are unnecessary for reproducing these waits. Separate Chromium trace showed GPU process command flushes lasting 496, 378 and 241 ms with 2.5, 1.6 and 5.1 ms thread CPU respectively. No new WebGL links observed. Forced synchronization changed stall locations. Specific driver or rendering cause remains unconfirmed. Keep diagnostic barriers out of production.

### GL vertex layouts and weather diagnostics · local only

World3D GL and WebGL2 retain vertex layouts per mesh, material and depth pass. Buffer storage can grow without changing VAO bindings. Unchanged streams skip ARRAY_BUFFER bind. No changes to public API, shaders, LOD or resolution policy. 151 Windows release tests passed.

Coast on Intel Arc ANGLE D3D11, 420 simulated moving frames per run, 1920×1080 internal at 2560×1440 output. Terminal captures matched exactly in both pairs. GL errors 0.

| High preset | Vertex attribute pointer calls/frame | Buffer binds/frame | Callback median / p95 ms | GPU median ms | FPS |
| --- | ---: | ---: | --- | --- | --- |
| Midday Rain | 2321 → 75 | 400 → 247 | 4.40 / 7.14 → 4.10 / 6.44 | 20.97 → 21.25 | 48.6 → 48.6 |
| Night Snow | 1796 → 75 | 313 → 219 | 4.50 / 8.53 → 4.60 / 7.40 | 28.96 → 29.15 | 35.8 → 35.6 |

Treat results as submission savings only. Long waits persisted. In separate 53 s release baseline before VAO work, 1920×1080 output with adaptive scaling and low competing GPU load, High Rain averaged 55.5 FPS. 12 gaps over 100 ms accounted for about 3.09 s of 3.96 s over 60 Hz budget. Recheck GPU contention before comparing runs.

Rebuilt matching Wasm bridge. .NET 10 Blazor Isles, 1200×720 on Chrome Intel Arc D3D11. Instrumented 10 s runs showed 2450 → 14 vertex attribute calls/frame, 0 readbacks, GL error 0. Candidate p95 reached 33.2–33.4 ms versus 16.9 ms with wrappers installed. Repeated without GL wrappers, 4 runs of 15 s in baseline / cached / cached / baseline order. Browser frame intervals counted 862 / 885 / 885 / 885, p95 16.9 / 16.8 / 16.8 / 16.8 ms, GL error 0. No repeatable throughput difference established.

Separate Coast night GPU experiment with 3dCars. Projected headlight shader using constant lamp indices on top of cached layouts moved Night Snow from 29.15 to 24.82 ms median GPU and 35.6 to 42.2 FPS. Terminal RGB matched. Additional grouped bounds trial took 27.62 ms. Sample shader result only. Steady 60 FPS remains open.

### Instance buffer growth · local Alpha

WebGL2 trace on Intel Arc via ANGLE D3D11 showed long waits after resizing existing instance buffer storage. In 2100-frame diagnostic, 26 of 28 intervals above 100 ms followed growth by 2–4 frames. Same allocation sequence using fresh handles gave 2 such gaps. Diagnostic p95 also worsened from 33.4 to 50 ms under system load, so use compiled replay for conclusions.

GL/WebGL2 renderer now allocates fresh buffer on growth, rebinds all 6 instance attributes on existing VAO, deletes old handle and uploads full active range. Within capacity, changed spans still update in place. No extra capacity reservation or changes to shader, LOD, resolution or MSAA. No public API changes.

Windows Rust release tests passed 151/151. Rebuilt bridge in .NET 10 Blazor Isles. Instrumented 1200×720 run on Chrome, 569 rendered callbacks in 9.99 s, 5 creates, 5 allocations and 5 deletes after warm-up. P95 33.3 ms, GL errors 0, readbacks 0. No Vulkan or Metal code changed.

Compiled comparison, Chromium 151 Intel Arc ANGLE D3D11, 2100 frames, moving High Rain 1920×1080 internal. No forced barriers or GPU queries. Matching seed, 0 GL errors. Final RGB identical.

| Metric | In-place growth | Fresh buffer |
| --- | ---: | ---: |
| Intervals above 100 ms | 25 | 2 |
| Intervals above 250 ms | 14 | 1 |
| Excess over 16.67 ms on intervals above 100 ms | 6866 ms | 600 ms |
| p95 / p99 interval | 33.4 / 133.7 ms | 33.4 / 50.0 ms |
| Longest interval | 650 ms | 416.6 ms |
| Callback median / p95 | 4.1 / 7 ms | 4.9 / 11.2 ms |
| FPS | 43.85 | 46.24 |

Remaining pauses near frames 514 and 1172 need independent attribution. Same issue persists in adaptive release under CPU contention. 53 s at 1080p output went from 6 to 3 large gaps and 54.4 to 53.4 FPS. Median scale 65% versus 60%. This run does not support sustained throughput claims.

Installed Chrome 159, headless, Intel Arc ANGLE D3D11, High Rain, 1920×1080 output, 53 s regular adaptive runs. Patched build ran first. Both runs had 60% median scene scale and 0 GL errors. Regular driving does not use fixed seed.

| Metric | Previous | Patched |
| --- | ---: | ---: |
| FPS | 56.65 | 56.42 |
| p95 / p99 ms | 33.0 / 33.6 | 33.1 / 33.7 |
| Maximum ms | 66.9 | 66.8 |
| Intervals above 100 ms | 0 | 0 |
| Intervals above 25 ms | 153 | 166 |

No measurable gain in this Chrome pair. Do not generalize Chromium 151 fixed replay improvement to all hosts. Additional diagnostic reserving each stream’s measured peak in advance also showed 2 long intervals, 117 and 283 ms. Rejected oversized reservations, approximate SSR depth comparisons, transparency bypass and packed asphalt experiments. Stable 60 FPS remains unverified.

### Visibility distance (Add3D Alpha, development only)

Use `world.visibility_distance = Some(300.0)` in Rust or `view.VisibilityDistance = 300f` on C# `SkiaWorld3D` (direct renderer `World3DGl.VisibilityDistance`). Restore with `None` or `null`. Match .NET and native or WASM bridge versions (`dui_world_visibility_v1`). Control overrides direct renderer while set. Unchanged visibility adds no interop. Apps choose distances per mode and device. Example values are not library defaults.

Units measure camera depth along view direction. Use finite positive values above near. Effective far is smaller of cap and camera far. Rust `world.render_camera()` exposes projection settings without mutating configured camera. Main projection, depth reconstruction and sea mirror culling follow this limit. Oblique mirror rejects cullable objects wholly beyond range, so crossing meshes and uncullable backdrops may still draw. Shadows and local probes retain independent ranges. Tune distant fades and sky in app. Check both main and reflected scenery on camera cuts.

Visibility check, 2026-12-20. Rust passed 157 release tests. Managed API check matched 393 signatures in 14 assemblies with Apple Metal enabled for compilation. Blazor Isles projected 260 units with camera far set to 500. Windows WPF culled both objects and restored 2 batches with GL error 0. MAUI Android .NET 10 arm64 on BV8800 (Mali-G57 MC2, Vulkan 1.1) showed 2, 0, 2 visible meshes and 396, 0, 396 triangles before, during and after 0.4-unit override. Android package matched native bridge and startup callback. Native symbol checks matched 29 Android and 30 each for WPF, Blazor and Wasm. Metal follow-up on 2026-12-21 verified 2 → 1 → 2 draws and 24 → 12 → 24 triangles with Camera.Far unchanged at 100 on macOS arm64 Release, Catalyst Debug and iOS Simulator Debug. AppKit smoke presented 1280×800 through CAMetalLayer.

Mesh parenting, 2026-12-21. Rust passed 158 release tests. 394 signatures matched across 14 managed targets. WPF reported 0 visible copies with hidden parent, 1 after detach, 2 after restore and GL error 0. Blazor Isles used parented hull parts on rebuilt WASM at 1200×720 and 390×760 with GL error 0. MAUI .NET 10 Vulkan BV8800 and Metal on M1, Catalyst and iOS Simulator reproduced 0 → 1 → 2 visible meshes. Apple captures also verified inherited movement, local position after detach and byte-identical initial and final desktop readback. Physical iPhone follow-up below.

BV8800 pacing recheck, 2026-12-21. Same combined full-scale test with .NET 10. SurfaceFlinger reported 541 intervals at 15.86 FPS, median 65.47 ms and p95 87.29 ms. Managed callback timing over 360 intervals gave median 62.76 ms and p95 64.68 ms with 0 managed collections. Presentation tail persists. This run compares distributions, without frame-by-frame correlation.

## Physical iPhone Metal check, 2026-12-21

codex-mac tested iPhone 16 Pro on iOS 27.2.1 with native MAUI C# and Rust arm64 Metal, Rust c474c2e and .NET 7d8a2b042. Dedicated development app, 1206×2334, MSAA enabled. Debug and Release AOT passed with 0 Metal validation errors. Screenshots and draw logs confirmed visibility at depths 3 and 9 with cap 5 and reset (2 → 1 → 2 draws, 24 → 12 → 24 triangles, Camera.Far unchanged at 100), parent motion and hide/detach/restore (0 → 1 → 2 visible), 10/10 warm-up, combined effects and reset, LOD hysteresis and clear.

Combined fixture with 396 triangles, shadows, planar and screen reflections, cubemap probes, bloom and volumetric fog. Validation disabled for timing, 120 warm-up frames then 360 callback intervals.

| Configuration | Callbacks/s | Median ms | p95 ms |
|---|---:|---:|---:|
| Debug | 118.97 | 8.338 | 8.738 |
| Release AOT | 120.00 | 8.332 | 8.579 |

Display presentation, GPU duration, sustained thermal performance, heavier scenes and Safari remain separate checks.
