# Runs the checks for the web and for WinUI, then makes sure XAML with native MAUI classes stops the build of both,
# and builds the samples: one XAML file, two targets.
$ErrorActionPreference = 'Stop'
$tests = Join-Path $PSScriptRoot '..\tests'
$samples = Join-Path $PSScriptRoot '..\samples'

foreach ($name in 'DrawnUi.Xaml.Tests', 'DrawnUi.Xaml.WinUI.Tests') {
    Write-Host "== $name"
    dotnet run --project "$tests\$name"
    if ($LASTEXITCODE -ne 0) { exit 1 }
}

$expected = 9, 10, 11, 12, 15, 20, 23, 24
foreach ($name in 'Refused', 'Refused.WinUI') {
    $output = dotnet build "$tests\$name" --no-incremental -nologo 2>&1
    $buildFailed = $LASTEXITCODE -ne 0
    $found = $output | Select-String 'Native\.xaml\((\d+),\d+\): error DUX' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value } | Sort-Object -Unique

    if (-not $buildFailed -or (Compare-Object @($found) $expected)) {
        Write-Host "FAIL $name, refused lines: $($found -join ', '), expected $($expected -join ', ')"
        exit 1
    }

    Write-Host "$name, native classes refused: ok"
}

foreach ($name in 'Web', 'WinUI') {
    dotnet build "$samples\$name" -nologo -v q
    if ($LASTEXITCODE -ne 0) { exit 1 }

    Write-Host "sample $name builds: ok"
}

exit 0
