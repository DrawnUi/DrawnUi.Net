# Builds libdrawnui_add3d_glsl.so (the 3D add-on's GL ES to Vulkan SPIR-V translator, crate drawnui-add3d-glsl of
# DrawnUi.Rust) for the Android ABIs given (all four by default), from the DrawnUi.Rust commit given, into
# src/Maui/Addons/DrawnUi.Maui.Add3d/Platforms/Android/Native, and records that commit in SOURCE.txt there.
#
#   dev\build-add3d-glsl.ps1 -Rust C:\path\to\DrawnUi.Rust -Commit <sha> [-Abis armeabi-v7a,x86]
#
# Needs: Rust with the aarch64-linux-android, armv7-linux-androideabi, x86_64-linux-android and i686-linux-android
# targets, cargo-ndk, NDK 26 in ANDROID_HOME.
param(
    [Parameter(Mandatory)][string]$Rust,
    [Parameter(Mandatory)][string]$Commit,
    [string[]]$Abis = @("arm64-v8a", "armeabi-v7a", "x86_64", "x86")
)
$ErrorActionPreference = "Stop"
$Abis = $Abis -split ","  # "-Abis a,b" from the command line arrives as one string
$repo = Split-Path $PSScriptRoot -Parent
$native = Join-Path $repo "src\Maui\Addons\DrawnUi.Maui.Add3d\Platforms\Android\Native"
$sdk = if ($env:ANDROID_HOME) { $env:ANDROID_HOME } else { "C:\Tools\Android\android-sdk" }
$ndk = Get-ChildItem (Join-Path $sdk "ndk") -Directory | Where-Object Name -like "26.*" | Select-Object -Last 1
if (-not $ndk) { throw "NDK 26 not found under $sdk\ndk" }

# A worktree at the pinned commit: the build never depends on what the checkout has open. Next to the checkout, so
# the workspace's sibling patches (../android-activity) resolve as they do there.
$work = Join-Path (Split-Path (Resolve-Path $Rust).Path -Parent) "drawnui-add3d-glsl-$Commit"
if (-not (Test-Path $work)) { git -C $Rust worktree add --detach $work $Commit; if ($LASTEXITCODE) { throw "worktree failed" } }
$out = Join-Path $work "target\glsl-out"
$saved = @{}
$set = @{
    ANDROID_NDK = $ndk.FullName; ANDROID_NDK_HOME = $ndk.FullName; ANDROID_NDK_ROOT = $ndk.FullName
    CARGO_PROFILE_RELEASE_LTO = "fat"; CARGO_PROFILE_RELEASE_STRIP = "true"; CARGO_PROFILE_RELEASE_CODEGEN_UNITS = "1"
}
foreach ($k in $set.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k, "Process"); [Environment]::SetEnvironmentVariable($k, $set[$k], "Process") }
try {
    Push-Location $work
    # The repo's .cargo/config.toml links Android libraries for 16 KB pages.
    # No folder of this PC in the library (from 0ffc0609 on).
    if (Test-Path dev\remap-paths.ps1) { . .\dev\remap-paths.ps1 }
    $targets = $Abis | ForEach-Object { "-t"; $_ }
    cargo ndk @targets --platform 26 -o $out build -p drawnui-add3d-glsl --release
    if ($LASTEXITCODE) { throw "cargo ndk failed" }
} finally {
    Pop-Location
    foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], "Process") }
}

$readelf = Get-ChildItem $ndk.FullName -Recurse -Filter llvm-readelf.exe | Select-Object -First 1
foreach ($abi in $Abis) {
    $so = Join-Path $out "$abi\libdrawnui_add3d_glsl.so"
    $align = & $readelf.FullName -lW $so | Select-String "LOAD" | ForEach-Object { ($_ -split "\s+")[-1] } | Sort-Object -Unique
    if ($align -ne "0x4000") { throw "$abi is not aligned for 16 KB pages ($align)" }
    New-Item -ItemType Directory -Force (Join-Path $native $abi) | Out-Null
    Copy-Item $so (Join-Path $native $abi) -Force
    "{0}: {1:N0} bytes" -f $abi, (Get-Item $so).Length
}
@"
libdrawnui_add3d_glsl.so: the 3D add-on's GL ES to Vulkan SPIR-V translator (crate drawnui-add3d-glsl of DrawnUi.Rust,
the same vk_glsl text pass and naga that DrawnUI for Rust uses), built by dev/build-add3d-glsl.ps1.
repository: https://github.com/DrawnUi/DrawnUi.Rust
commit: $Commit
profile: release, fat LTO, one codegen unit, stripped; NDK 26, platform 26, 16 KB pages
"@ | Set-Content (Join-Path $native "SOURCE.txt")
git -C $Rust worktree remove --force $work
