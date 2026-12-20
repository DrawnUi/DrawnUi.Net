# World3D Vulkan smoke

Development host for Android arm64, API 26 or later. Use DrawnUi.Rust and DrawnUi.Net from matching add3d-alpha revisions. Install Android workload, NDK, cargo-ndk and Rust aarch64-linux-android target. Use matching Skia binaries for Android. Run dev/net-world-android.ps1 from Rust root. Copy absolute path printed by script into $bridge below.

From .NET root in PowerShell

```powershell
$bridge = 'C:/path/to/libdrawnui_add3d.so'
$project = 'src/Maui/Tests/World3DSmoke'
dotnet clean $project -c Release -f net10.0-android -p:BuildProjectReferences=false
dotnet build $project -c Release -f net10.0-android "-p:Add3DWorldAndroidArm64=$bridge"
$apk = Get-ChildItem "$project/bin/Release/net10.0-android" -Recurse -Filter '*-Signed.apk' | Select-Object -First 1
adb install -r $apk.FullName
adb shell am start -W -n net.drawnui.worldsmoke/.MainActivity
adb logcat -s WorldSmoke:I AndroidRuntime:E
```

Use ANDROID_SERIAL for device selection when multiple devices are connected. Clean step avoids stale generated Java callbacks after native library changes. This host disables trimming and AOT for diagnosis.

- Check blue dial and orange hand with moving pose. WarmUpAsync should report 1/1 ready, 2 batches and 396 triangles.
- At frames 90 and 180 MSAA toggles off and back on. At 240 and 420 margins resize and restore control.
- At 540 hand stops above dial under side lighting. Compare frames 601 and 901. Only change at 810 is enabling 512 px shadow map. Expect cast shadow, 2 shadow batches and stable lighting on unoccluded surfaces.
- Animation resumes at 1080. Background and reopen activity. Verify frame count continues, image remains visible and hand moves.

Counts represent managed updates. Measure presented FPS separately. Smoke does not simulate device loss.
