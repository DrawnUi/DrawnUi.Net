param(
    [string]$RustRoot = "$PSScriptRoot/../../../../../DrawnUi.Rust",
    [string]$Emsdk = $env:EMSDK
)
$ErrorActionPreference='Stop'
if (-not $Emsdk) { throw "Set EMSDK or pass -Emsdk with path to Emscripten SDK." }
$RustRoot=(Resolve-Path $RustRoot).Path
Push-Location $RustRoot
try {
    . ./dev/web-env.ps1
    $saved=Set-WebEnv -Root $RustRoot -Emsdk $Emsdk
    if (Get-WebSkiaArchive $RustRoot) {
        $env:SKIA_BINARIES_URL="file://$($RustRoot.Replace('\','/'))/target/skia-bin/skia-binaries-{key}.tar.gz"
    }
    cargo rustc --release --target wasm32-unknown-emscripten -p drawnui-add3d --features net-world --crate-type staticlib
    if ($LASTEXITCODE) { throw 'World3D native build failed' }
    $out = "$RustRoot/target/wasm32-unknown-emscripten/release"
    python "$PSScriptRoot/prepare.py" "$out/libdrawnui_add3d.a" "$out/drawnui_add3d.a" "$Emsdk/upstream/bin/llvm-ar.exe"
    if ($LASTEXITCODE) { throw 'Archive preparation failed' }
} finally {
    if ($saved) { Restore-WebEnv $saved }
    Pop-Location
}
