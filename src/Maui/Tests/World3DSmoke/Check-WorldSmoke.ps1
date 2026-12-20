#requires -Version 7.2
# Supply logcat -v time --pid=<PID> from one cold World3DSmoke process per mode.
param(
    [Parameter(Mandatory)][string]$Combined,
    [Parameter(Mandatory)][string]$Lod,
    [Parameter(Mandatory)][string]$Fallback
)
$ErrorActionPreference='Stop'
function Read-SmokeLog([string]$File) {
    $body = Get-Content -Raw -LiteralPath $File
    if (!$body -or $body -match 'FATAL EXCEPTION|Fatal signal|Unhandled exception|ANR in net.drawnui.worldsmoke') {
        throw "Empty log or process failure in $File"
    }
    return $body
}
$frames = [regex]::Matches((Read-SmokeLog $Combined),'combined=(\d+) [^\r\n]+')
if ($frames.Count -lt 2 -or [int]$frames[-1].Groups[1].Value -le [int]$frames[0].Groups[1].Value) {
    throw 'Missing advancing combined frames'
}
foreach ($frame in $frames) {
    if ($frame.Value -notmatch 'ProbeBatches = [12],') { throw "Unexpected probe workload $frame" }
    foreach ($item in 'Ready = 11, Total = 11,','Complete = True','ShadowBatches = 2,','ScreenBatches = 1,','PlanarBatches = 2,','ProbeFaces = 2,','Triangles = 396 }') {
        if (!$frame.Value.Contains($item)) { throw "Expected $item in $frame" }
    }
}
$lodSteps = [regex]::Matches((Read-SmokeLog $Lod),'lod=(\d+) [^\r\n]+?Triangles = (\d+)')
$sequence = ($lodSteps | Select-Object -First 5 | ForEach-Object { $_.Groups[1].Value + '=' + $_.Groups[2].Value }) -join ','
if ($sequence -ne '0=396,1=396,2=24,3=24,4=396') { throw "Unexpected LOD sequence $sequence" }
$transition=Read-SmokeLog $Fallback
if ($transition -notmatch 'WorldSmoke simulated failure' -or $transition -notmatch 'fallback=MauiSKGLTextureView warmup rejected' -or
    [regex]::Matches($transition,'World3D requires accelerated Vulkan canvas').Count -ne 1) {
    throw 'Missing simulated fallback, rejected warmup or single diagnostic'
}
if ($transition -match 'no current context') { Write-Warning 'GL context diagnostic during host fallback' }
"Verified $($frames.Count) combined frames logged, LOD $sequence and simulated fallback. No actual device loss tested."
