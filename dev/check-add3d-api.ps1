#requires -Version 7.2
# Reads PE metadata only. Passing says nothing about renderer dispatch or native packaging.
param([string]$Configuration='Release', [switch]$RequireWorld, [string]$AppleOutput)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$targets=@{
    Blazor=@('net10.0')
    Wasm=@('net10.0')
    Wpf=@('net10.0-windows','net9.0-windows')
    OpenTk=@('net10.0','net9.0')
    Maui=@('net10.0-windows10.0.19041.0','net10.0-android','net10.0-ios','net10.0-maccatalyst','net9.0-windows10.0.19041.0','net9.0-android','net9.0-ios','net9.0-maccatalyst')
}
# Compare public World signatures without loading target assemblies. Native view
# construction depends on host backend, so exclude only World3DGl constructors.
function Get-WorldContract([string]$Path) {
    $ref=[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($Path)
    $core=[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([object].Assembly.Location)
    $runtime=[Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile([System.Reflection.Assembly]::Load('System.Runtime').Location)
    $comp=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('Audit').AddReferences([Microsoft.CodeAnalysis.MetadataReference[]]@($core,$runtime,$ref))
    $asm=$comp.GetAssemblyOrModuleSymbol($ref)
    $format=[Microsoft.CodeAnalysis.SymbolDisplayFormat]::CSharpErrorMessageFormat.WithMemberOptions(
        'IncludeParameters, IncludeType, IncludeContainingType, IncludeRef, IncludeModifiers'
    ).WithParameterOptions('IncludeType, IncludeName, IncludeParamsRefOut, IncludeDefaultValue')
    $members=[Microsoft.CodeAnalysis.INamespaceOrTypeSymbol].GetMethod('GetMembers',[type[]]@())
    $display=[Microsoft.CodeAnalysis.ISymbol].GetMethod('ToDisplayString')
    foreach($name in 'World3DGl','World3DGl+FrameStats','World3DGl+Map','SkiaWorld3D','WorldShaderWarmup','PointLight3D','SpotLight3D','Glow3D','VolumetricFog3D','PostProcessing3D','Rain3D','ParticleSystem3D','Camera3D','Texture3D','ImportedModel3D','ImportedPart3D','WorldHit3D','Animator3D','Clip3D','GlbFile3D','ParticleSheet3D','ColorLook3D','Mark3D','AmbientOcclusion3D') {
        $type=$asm.GetTypeByMetadataName("DrawnUi.Add3d.$name")
        if(!$type){throw "Missing type $name in $Path"}
        foreach($member in $members.Invoke($type,@())) {
            if($member.DeclaredAccessibility -ne 'Public'){continue}
            if($name -eq 'World3DGl' -and $member.Name -eq '.ctor'){continue}
            $display.Invoke($member,@($format))
        }
    }
}
$baseline=$null
$failed=$false
foreach ($head in $targets.Keys | Sort-Object) {
    foreach ($tfm in $targets[$head]) {
        $name="DrawnUi.$head.Add3d"
        $path="$root/src/$head/Addons/$name/bin/$Configuration/$tfm/$name.dll"
        # Optional isolated Apple builds use <root>/<tfm>/<assembly>.dll.
        if($AppleOutput -and $tfm -match '-(ios|maccatalyst)$') {
            $path=[IO.Path]::GetFullPath("$AppleOutput/$tfm/$name.dll",$PWD.Path)
        }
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
            $missing=@(foreach($member in 'Add','Render','SetSurface','AddRain','SetEmissive','SetWetness','AddParticles','SetProbe','SetPlane','SetReflected','get_MirrorBatches','SetPointLights','AddGlow','SetVolumetricFog','SetPostProcessing','SetObjectMotion','PollShaderWarmup','SetVisible','SetDistantLod','ClearDistantLod') {
                if ($types['World3DGl'] -notcontains $member) {$member}
            })
            if ($types['SkiaWorld3D'] -notcontains 'WarmUpAsync') {$missing+='WarmUpAsync'}
            foreach ($type in 'World3DGl','SkiaWorld3D') {
                foreach ($accessor in 'get_MsaaSamples','set_MsaaSamples','get_VisibilityDistance','set_VisibilityDistance','get_DisabledFeatures','set_DisabledFeatures','get_MirrorY','set_MirrorY','get_AdaptiveTiming','set_AdaptiveTiming') {
                    if ($types[$type] -notcontains $accessor) { $missing += "$type.$accessor" }
                }
            }
            $expected=$RequireWorld -or $head -ne 'Maui' -or $tfm.Contains('windows') -or $tfm.Contains('android')
            if (!$basic -or ($expected -and !$world) -or ($world -and $missing.Count)) {$failed=$true}
            if($world) {
                $contract=@(Get-WorldContract $path)
                if(!$baseline){
                    $baseline=$contract
                    $reference="$head $tfm"
                    "Comparing $($contract.Count) public signatures against $reference"
                } else {
                    $delta=Compare-Object $baseline $contract -CaseSensitive
                    if($delta){
                        $failed=$true
                        foreach($row in $delta){Write-Warning "$head $tfm $($row.SideIndicator) $($row.InputObject)"}
                    }
                }
            }
            $status=if(!$world){'absent'}elseif($missing.Count){$missing -join ','}else{'present'}
            "$head $tfm model+scene=$basic World3D=$status"
        } finally { if ($pe) {$pe.Dispose()}; $stream.Dispose() }
    }
}
if($failed){throw 'Missing Add3D assemblies, required members or divergent World signatures'}
