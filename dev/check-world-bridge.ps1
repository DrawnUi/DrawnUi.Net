#requires -Version 7.2
# Compare P/Invoke names to native exports without loading either module.
# Symbol matching cannot establish calling convention or layout compatibility.
param(
    [Parameter(Mandatory)][string]$Assembly,
    [Parameter(Mandatory)][string]$Bridge,
    [string]$LlvmBin = "$env:ProgramFiles/LLVM/bin"
)
$ErrorActionPreference='Stop'
$stream=[IO.File]::OpenRead((Resolve-Path -LiteralPath $Assembly).Path)
try {
    $pe=[Reflection.PortableExecutable.PEReader]::new($stream)
    $reader=[Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
    $imports=@(foreach($handle in $reader.MethodDefinitions) {
        $method=$reader.GetMethodDefinition($handle)
        if(!($method.Attributes -band [Reflection.MethodAttributes]::PinvokeImpl)){continue}
        $import=$method.GetImport()
        $module=$reader.GetModuleReference($import.Module)
        $library=$reader.GetString($module.Name)
        $symbol=$reader.GetString($import.Name)
        if($library -eq 'drawnui_add3d' -or ($library -eq '__Internal' -and $symbol -clike 'dui_world_*')) {
            $symbol
        }
    })
} finally {
    if($pe){$pe.Dispose()}
    $stream.Dispose()
}
if(!$imports.Count){throw "No World3D imports in $Assembly"}
$path=(Resolve-Path -LiteralPath $Bridge).Path
$symbols=switch([IO.Path]::GetExtension($path)){
    '.dll' { & "$LlvmBin/llvm-readobj" --coff-exports $path }
    '.so' { & "$LlvmBin/llvm-nm" --dynamic --defined-only $path }
    '.dylib' { & "$LlvmBin/llvm-nm" --extern-only --defined-only $path }
    '.a' { & "$LlvmBin/llvm-nm" --extern-only --defined-only $path 2>&1 | Where-Object {$_ -notmatch ": no symbols$"} }
    default { throw "Unsupported bridge format $path" }
}
if($LASTEXITCODE){throw "Cannot inspect $path"}
$exports=@($symbols | ForEach-Object {if($_ -match '(?:^|\s)_?(dui_world_\w+_v[0-9]+)$'){$Matches[1]}})
$missing=@($imports | Where-Object {$_ -cnotin $exports})
if($missing.Count){throw "Mismatched bridge $path missing $($missing -join ', ')"}
"$Assembly matched $($imports.Count) imports in $path"
