#requires -Version 7.2
# Reads PE metadata only. Passing says nothing about renderer dispatch or native packaging.
param([string]$Configuration='Release', [switch]$RequireWorld)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$targets=@{
    Blazor=@('net10.0')
    Wasm=@('net10.0')
    Wpf=@('net10.0-windows','net9.0-windows')
    OpenTk=@('net10.0','net9.0')
    Maui=@('net10.0-windows10.0.19041.0','net10.0-android','net10.0-ios','net10.0-maccatalyst','net9.0-windows10.0.19041.0','net9.0-android','net9.0-ios','net9.0-maccatalyst')
}
$failed=$false
foreach ($head in $targets.Keys | Sort-Object) {
    foreach ($tfm in $targets[$head]) {
        $name="DrawnUi.$head.Add3d"
        $path="$root/src/$head/Addons/$name/bin/$Configuration/$tfm/$name.dll"
        if (!(Test-Path -LiteralPath $path)) {
            Write-Warning "Missing $path"
            $failed=$true
            continue
        }
        $stream=[IO.File]::OpenRead($path)
        try {
            $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
            $reader=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $types=@{}
            foreach($handle in $reader.TypeDefinitions) {
                $type=$reader.GetTypeDefinition($handle)
                if (($type.Attributes -band 7) -ne 1 -or $reader.GetString($type.Namespace) -ne 'DrawnUi.Add3d') { continue }
                $types[$reader.GetString($type.Name)]=@(foreach($m in $type.GetMethods()) {
                    $method=$reader.GetMethodDefinition($m)
                    if (($method.Attributes -band 7) -eq 6) { $reader.GetString($method.Name) }
                })
            }
            $basic=$types.ContainsKey('SkiaModel3D') -and $types.ContainsKey('SkiaScene3D')
            $world=$types.ContainsKey('SkiaWorld3D') -and $types.ContainsKey('World3DGl')
            $missing=@(foreach($member in 'Add','Render','SetSurface','AddRain','SetWetness','AddParticles','SetProbe','SetPlane','SetPointLights','AddGlow','SetVolumetricFog','SetPostProcessing','SetObjectMotion','PollShaderWarmup') {
                if ($types['World3DGl'] -notcontains $member) {$member}
            })
            if ($types['SkiaWorld3D'] -notcontains 'WarmUpAsync') {$missing+='WarmUpAsync'}
            $expected=$RequireWorld -or $head -ne 'Maui' -or $tfm.Contains('windows')
            if (!$basic -or ($expected -and !$world) -or ($world -and $missing.Count)) {$failed=$true}
            $status=if(!$world){'absent'}elseif($missing.Count){$missing -join ','}else{'present'}
            "$head $tfm model+scene=$basic World3D=$status"
        } finally { if ($pe) {$pe.Dispose()}; $stream.Dispose() }
    }
}
if($failed){throw 'Missing Add3D assemblies or expected public APIs'}
