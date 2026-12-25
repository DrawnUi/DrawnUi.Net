# World3D Vulkan smoke

Development host for Android arm64, API 26 or later. Use DrawnUi.Rust and DrawnUi.Net from matching add3d-alpha revisions. Install Android workload, NDK, cargo-ndk and Rust aarch64-linux-android target. Use matching Skia binaries for Android. Run dev/net-world-android.ps1 from Rust root. Copy absolute path printed by script into $bridge below.

From .NET root in PowerShell

```powershell
$bridge = 'C:/path/to/libdrawnui_add3d.so'
$project = 'src/Maui/Tests/World3DSmoke'
dotnet clean $project -c Release -f net10.0-android -p:BuildProjectReferences=false
dotnet build $project -c Release -f net10.0-android "-p:Add3DWorldAndroidArm64=$bridge"
$apk = Get-ChildItem "$project/bin/Release/net10.0-android" -Recurse -Filter '*-Signed.apk' | Select-Object -First 1
& "$project/Check-Net10Apk.ps1" -Apk $apk.FullName -Bridge $bridge
adb install -r $apk.FullName
adb shell am start -W -n net.drawnui.worldsmoke/.MainActivity
adb logcat -s WorldSmoke:I AndroidRuntime:E
```

Use ANDROID_SERIAL for device selection when multiple devices are connected. Check-Net10Apk.ps1 requires LLVM and checks bridge hash and static JNI callback in this .NET 10 Release host only. Skip it on .NET 9 which can register callbacks dynamically. Clean step avoids stale generated Java callbacks after native library changes. This host disables trimming and AOT for diagnosis.

Run visibility check separately with `adb shell am start -S -W -n net.drawnui.worldsmoke/.MainActivity --ez visibility true`. In WorldSmoke logs expect 2 visible meshes at frame 20, 0 at frame 50 with 0.4 depth cap and 2 at frame 80 after reset. No change to camera far or mesh data. Keep running to frame 170. Expect 0 visible at frame 110 after hiding parent, 1 at frame 140 after detaching child, and 2 at frame 170 after restoring parent.

- Check blue dial and orange hand with moving pose. WarmUpAsync should report 1/1 ready, 2 batches and 396 triangles.
- At frames 90 and 180 MSAA toggles off and back on. At 240 and 420 margins resize and restore control.
- At 540 hand stops above dial under side lighting. Compare frames 601 and 901. Only change at 810 is enabling 512 px shadow map. Expect cast shadow, 2 shadow batches and stable lighting on unoccluded surfaces.
- At updates 1080, 1320, 1560 and 1800 compare grayscale, bloom, focus blur and volume fog. At 2040 combine fog and post, at 2280 turn off MSAA, at 2520 return to baseline.
- At 2760 check screen reflections. From 3000 check moving hand, 3280 resets motion history on every frame, 3560 disables shutter. At 3840 check planar reflection. At 4080 and 4320 check local probe at 128 px / 2 faces and 64 px / 6 faces. At 4560 disable probe. Compare against 901.
- Start with `--ez reflections true` for polished dial and skip intermediate post phases. Force-stop test package before changing intent extras.
- Start with `--ez combined true` for matching Rust `examples/worldcheck` load. Full render scale with 1 physical pixel bottom inset at 3x on BV8800. This overrides Android default 0.8 only in combined mode. Expect 396 triangles, 2 shadow batches, 1 screen batch, 2 planar batches, 2 probe faces, camera shutter, object motion, fog, focus blur and bloom. Background and reopen activity. Verify frame count continues and hand moves.

Start separately with `--ez lod true` for 5 camera steps. Hidden template contributes no direct draw. Expected triangle counts are 396, 396, 24, 24, 396. Repeat at 3.6 units demonstrates hysteresis.

Start with `--ez pace true` for combined mode without periodic stats logging. After 90 frames it measures 360 render-thread callback intervals and reports median, p95, maximum in milliseconds and GC collection count deltas. Compare against concurrent SurfaceFlinger samples. Callback timing includes scheduling and waits between frames.

Start with `--ez weather true` for a street that goes from dry to rain to night. Add `--ez prepare true` to get each change ready with PrepareState first, `--ez specialized true` for SpecializedShaders. Clear the app data before each run, so no program comes from the cache of the last one. The log gives the median and longest frame around each change. On BV8800 the change to rain takes 250 to 260 ms in one frame at once and no longer than a usual rain frame when prepared. The change to night builds nothing new here. Compare the last picture of each run.

Counts represent managed updates. Measure presented FPS separately. Smoke does not simulate device loss.

Android Vulkan fallback on add3d-alpha. World3D requires Vulkan. If DrawnView switches to GL after failure, World3D skips drawing, logs once and rejects new WarmUpAsync requests with PlatformNotSupportedException. Provide 2D fallback. No automatic recovery of World3D on GL.

World3DSmoke .NET 10 Release on BV8800 with --ez fallback true calls private host failure handler after 30 frames in test process only. Verified switch to MauiSKGLTextureView, 1 World3D warning, rejected warm-up and 12 subsequent refresh requests without crash. Android logged libEGL call without current context during GL startup. This simulates fallback, not actual GPU loss. Force-stop test process before retesting Vulkan.

Record separate PID-filtered logcat files from cold launches with --ez combined true, --ez lod true and --ez fallback true. Allow at least 2 combined reports and 5 LOD steps. Run `./Check-WorldSmoke.ps1 -Combined combined.log -Lod lod.log -Fallback fallback.log`. Checks expected pass counts, LOD sequence and fallback notification. Pixel comparisons and device loss require separate checks.
