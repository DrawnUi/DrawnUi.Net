# DrawnUi.Blazor.Xaml, DrawnUi.Wpf.Xaml, DrawnUi.WinUI.Xaml: runs the checks of each head, makes sure XAML with native
# MAUI classes stops its build, and builds its sample: one XAML file, three heads. -Head runs one of them.
param([ValidateSet('Blazor', 'Wpf', 'WinUI')][string[]]$Head = @('Blazor', 'Wpf', 'WinUI'))

$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot '..\..\src'
$expected = 9, 10, 11, 12, 15, 20, 23, 24, 25

foreach ($name in $Head) {
    $suffix = if ($name -eq 'Blazor') { '' } else { ".$name" }
    $sample = if ($name -eq 'Blazor') { 'DeparturesWeb' } else { "Departures$name" }

    Write-Host "== $name"
    dotnet run --project "$src\$name\Tests\DrawnUi.Xaml$suffix.Tests"
    if ($LASTEXITCODE -ne 0) { exit 1 }

    $output = dotnet build "$src\$name\Tests\DrawnUi.Xaml.Refused$suffix" -nologo 2>&1
    $buildFailed = $LASTEXITCODE -ne 0
    $found = $output | Select-String 'Native\.xaml\((\d+),\d+\): error DUX' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value } | Sort-Object -Unique

    if (-not $buildFailed -or (Compare-Object @($found) $expected)) {
        Write-Host "FAIL $name, refused lines: $($found -join ', '), expected $($expected -join ', ')"
        exit 1
    }

    Write-Host "$name, native classes refused: ok"

    dotnet build "$src\$name\Samples\$sample" -nologo -v q
    if ($LASTEXITCODE -ne 0) { exit 1 }

    Write-Host "sample $sample builds: ok"
}

exit 0
