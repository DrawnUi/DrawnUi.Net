#requires -Version 7.2
# Compare P/Invoke names to native exports without loading either module.
# Symbol matching cannot establish calling convention or layout compatibility.
param(
    [Parameter(Mandatory)][string]$Assembly,
    [Parameter(Mandatory)][string]$Bridge,
    # DrawnUi.Audio.dll, required for a static archive (.a): packages that link one set DrawnUiRustNativeLinked,
    # so DrawnUi.Audio skips its own archive and this one must hold the decoders too.
    [string]$AudioAssembly,
    [string]$LlvmBin = "$env:ProgramFiles/LLVM/bin"
)
$ErrorActionPreference='Stop'
function Get-NativeImports([string]$Path) {
    $stream=[IO.File]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    try {
        $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
        $reader=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        foreach($handle in $reader.MethodDefinitions) {
            $method=$reader.GetMethodDefinition($handle)
            if(!($method.Attributes -band [Reflection.MethodAttributes]::PinvokeImpl)){continue}
            $import=$method.GetImport()
            [pscustomobject]@{
                Library=$reader.GetString($reader.GetModuleReference($import.Module).Name)
                Symbol=$reader.GetString($import.Name)
            }
        }
    } finally {
        if($pe){$pe.Dispose()}
        $stream.Dispose()
    }
}

$imports=@(Get-NativeImports $Assembly | Where-Object {
    $_.Library -eq 'drawnui_add3d' -or ($_.Library -eq '__Internal' -and $_.Symbol -cmatch '^dui_(world|glsl|decode)_')
} | ForEach-Object Symbol)
if(!$imports.Count){throw "No World3D imports in $Assembly"}
$path=(Resolve-Path -LiteralPath $Bridge).Path
if([IO.Path]::GetExtension($path) -eq '.a') {
    if(!$AudioAssembly){throw "Pass -AudioAssembly <DrawnUi.Audio.dll>: $path is linked as the app's only Rust library"}
    $decoders=@(Get-NativeImports $AudioAssembly | Where-Object {$_.Symbol -clike 'dui_decoder_*'} | ForEach-Object Symbol)
    if(!$decoders.Count){throw "No decoder imports in $AudioAssembly"}
    $imports+=$decoders
}
$symbols=switch([IO.Path]::GetExtension($path)){
    '.dll' { & "$LlvmBin/llvm-readobj" --coff-exports $path }
    '.so' { & "$LlvmBin/llvm-nm" --dynamic --defined-only $path }
    '.dylib' { & "$LlvmBin/llvm-nm" --extern-only --defined-only $path }
    '.a' { & "$LlvmBin/llvm-nm" --extern-only --defined-only $path 2>&1 | Where-Object {$_ -notmatch ": no symbols$"} }
    default { throw "Unsupported bridge format $path" }
}
if($LASTEXITCODE){throw "Cannot inspect $path"}
if($symbols -match '\s_ZN6SkFontC'){throw "$path carries its own Skia, which collides with SkiaSharp's static library: keep Rust objects only (IslesBlazor/prepare.py)"}
$exports=@($symbols | ForEach-Object {if($_ -match '(?:^|\s)_?(dui_\w+)$'){$Matches[1]}})
$missing=@($imports | Where-Object {$_ -cnotin $exports})
if($missing.Count){throw "Mismatched bridge $path missing $($missing -join ', ')"}
"$Assembly matched $($imports.Count) imports in $path"
