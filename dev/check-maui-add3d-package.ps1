#requires -Version 7.2
# Validate local MAUI Add3D packages before distribution. Pass same optional
# native inputs as dotnet pack. Does not execute code from package.
param(
    [Parameter(Mandatory)][string]$Package,
    [string]$Add3DWorldAndroidArm64,
    [string]$Add3DWorldWinX64,
    [string]$Add3DWorldWinArm64,
    [string]$Add3DWorldApple
)
$ErrorActionPreference='Stop'
function Assert-PackageEntry($archive, [string]$name, [string]$source) {
    $entry=$archive.GetEntry($name)
    if(!$entry -or !$entry.Length){throw "Missing or empty $name"}
    $stream=$entry.Open()
    try {
        $expected=(Get-FileHash -LiteralPath $source).Hash
        if((Get-FileHash -InputStream $stream).Hash -ne $expected){throw "Stale $name compared with $source"}
    } finally { $stream.Dispose() }
}
function Assert-Framework($archive,[string]$folder,[string]$framework) {
    $root=(Resolve-Path -LiteralPath $folder).Path
    foreach($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
        if($file.Name -ne 'Info.plist' -and $file.Extension -ne '.a'){continue}
        $relative=[IO.Path]::GetRelativePath($root,$file.FullName).Replace('\','/')
        Assert-PackageEntry $archive "buildTransitive/native/$framework/$relative" $file.FullName
    }
}
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).Path)
try {
    if($zip.Entries | Group-Object FullName | Where-Object Count -gt 1){throw 'Duplicate package entries'}
    $project="$PSScriptRoot/../src/Maui/Addons/DrawnUi.Maui.Add3d"
    $targets='buildTransitive/DrawnUi.Maui.Add3d.targets'
    Assert-PackageEntry $zip $targets "$project/$targets"
    Assert-Framework $zip "$project/Apple/Native/drawnui_add3d_glsl.xcframework" 'drawnui_add3d_glsl.xcframework'
    if($Add3DWorldApple){
        Assert-Framework $zip $Add3DWorldApple 'drawnui_add3d.xcframework'
    } elseif($zip.GetEntry('buildTransitive/native/drawnui_add3d.xcframework/Info.plist')){
        throw 'Unexpected Apple World3D archive. Supply matching Add3DWorldApple.'
    }
    if($Add3DWorldWinX64){Assert-PackageEntry $zip 'runtimes/win-x64/native/drawnui_add3d.dll' $Add3DWorldWinX64; foreach($file in 'msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll'){Assert-PackageEntry $zip "runtimes/win-x64/native/$file" (Join-Path (Split-Path $Add3DWorldWinX64) $file)}}
    if($Add3DWorldWinArm64){Assert-PackageEntry $zip 'runtimes/win-arm64/native/drawnui_add3d.dll' $Add3DWorldWinArm64; foreach($file in 'msvcp140.dll','vcruntime140.dll'){Assert-PackageEntry $zip "runtimes/win-arm64/native/$file" (Join-Path (Split-Path $Add3DWorldWinArm64) $file)}}
    if($Add3DWorldAndroidArm64){
        foreach($net in 'net9.0','net10.0'){
            $entries=@($zip.Entries | Where-Object FullName -Like "lib/$net-android*/DrawnUi.Maui.Add3d.aar")
            if($entries.Count -ne 1){throw "Expected 1 Android archive for $net"}
            $aar=[IO.Compression.ZipArchive]::new($entries[0].Open(),[IO.Compression.ZipArchiveMode]::Read)
            try {Assert-PackageEntry $aar 'jni/arm64-v8a/libdrawnui_add3d.so' $Add3DWorldAndroidArm64; if($aar.Entries | Where-Object Name -eq 'libdrawnui_add3d_glsl.so'){throw 'The shader translator is in libdrawnui_add3d.so already: pack with all four Add3DWorldAndroid* properties'}}
            finally {$aar.Dispose()}
        }
    }
    "Matched native inputs for $Package"
} finally {$zip.Dispose()}
