# Runs the sample's checks, then makes sure XAML with native MAUI classes stops the build.
$ErrorActionPreference = 'Stop'
$tests = Join-Path $PSScriptRoot '..\tests'

dotnet run --project "$tests\DrawnUi.Xaml.Tests"
if ($LASTEXITCODE -ne 0) { exit 1 }

$output = dotnet build "$tests\Refused" --no-incremental -nologo 2>&1
$buildFailed = $LASTEXITCODE -ne 0
$found = $output | Select-String 'Native\.xaml\((\d+),\d+\): error DUX' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value } | Sort-Object -Unique
$expected = 9, 10, 11, 12, 15, 20, 23, 24

if (-not $buildFailed -or (Compare-Object @($found) $expected)) {
    Write-Host "FAIL refused lines: $($found -join ', '), expected $($expected -join ', ')"
    exit 1
}

Write-Host 'native classes refused: ok'
exit 0
