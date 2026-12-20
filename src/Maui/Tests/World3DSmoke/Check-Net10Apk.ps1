#requires -Version 7.2
# Release arm64 World3DSmoke with .NET 10 static JNI registration only.
param(
    [Parameter(Mandatory)][string]$Apk,
    [Parameter(Mandatory)][string]$Bridge,
    [string]$LlvmBin = "$env:ProgramFiles/LLVM/bin"
)
$ErrorActionPreference='Stop'
$temp=[IO.Path]::GetTempFileName()
try {
    $zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Apk).Path)
    foreach($file in 'libdrawnui_add3d.so','libxamarin-app.so') {
        $entry=$zip.GetEntry("lib/arm64-v8a/$file")
        if(!$entry){throw "Missing $file in $Apk"}
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$temp,$true)
        if($file -eq 'libdrawnui_add3d.so' -and (Get-FileHash $temp).Hash -ne (Get-FileHash -LiteralPath $Bridge).Hash) {
            throw 'APK contains different World3D bridge'
        }
    }
    $exports=& "$LlvmBin/llvm-nm" --dynamic --defined-only $temp
    if($LASTEXITCODE){throw 'Cannot inspect libxamarin-app.so'}
    if(!($exports -cmatch ' Java_\w+_MauiApplication_n_1onCreate$')){
        throw 'Missing MAUI startup callback. Clean and rebuild .NET 10 smoke host before installing.'
    }
    'Matched arm64 bridge and MAUI startup callback'
} finally {
    if($zip){$zip.Dispose()}
    Remove-Item -LiteralPath $temp
}
