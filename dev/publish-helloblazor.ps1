# Publishes HelloBlazor (src/Blazor/Samples/HelloBlazor) to https://helloblazor.drawnui.net (Cloudflare Pages project
# helloblazor-drawnui). Needs CLOUDFLARE_API_TOKEN (user env) and the wasm-tools workload.
#
# drawnui.net lets browsers keep .js files for 4 hours, and .NET keeps the name of _framework/dotnet.<hash>.js when only
# the list of app files inside it changes, so a returning visitor ran the previous build. The script renames that file
# after its content and stamps the other plain names index.html loads, so every new build is fetched at once.
#
#   dev\publish-helloblazor.ps1            build from this repo's DrawnUI source (until the next NuGet release carries it)
#   dev\publish-helloblazor.ps1 -NuGet     build on the released packages
#   dev\publish-helloblazor.ps1 -NoDeploy  build and stamp only
param([switch]$NuGet, [switch]$NoDeploy)
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot '..\src\Blazor\Samples\HelloBlazor\HelloBlazor.csproj'
$out = Join-Path ([IO.Path]::GetTempPath()) 'helloblazor-publish'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$useSource = if ($NuGet) { 'false' } else { 'true' }
dotnet publish $project -c Release -nologo -p:UseSource=$useSource -o $out
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

$site = Join-Path $out 'wwwroot'
# Cloudflare compresses by itself
Get-ChildItem $site -Recurse -Include *.br, *.gz | Remove-Item -Force

function Get-ShortHash([string]$path) {
    (Get-FileHash $path -Algorithm SHA256).Hash.Substring(0, 10).ToLowerInvariant()
}

$index = Join-Path $site 'index.html'
$html = Get-Content $index -Raw

# dotnet.<hash>.js -> dotnet.<hash>.<content hash>.js
$framework = Join-Path $site '_framework'
foreach ($file in Get-ChildItem $framework -Filter 'dotnet.*.js' | Where-Object { $_.Name -match '^dotnet\.[a-z0-9]+\.js$' }) {
    $stamped = $file.Name -replace '\.js$', ".$(Get-ShortHash $file.FullName).js"
    Rename-Item $file.FullName $stamped
    $html = $html.Replace($file.Name, $stamped)
    Write-Host "stamped $($file.Name) -> $stamped"
}

# plain names index.html loads: ?v=<content hash>
foreach ($name in @('_framework/blazor.webassembly.js', 'drawnui_gray.svg', 'favicon.ico')) {
    $path = Join-Path $site $name
    if (Test-Path $path) {
        $html = $html.Replace("""$name""", """$name`?v=$(Get-ShortHash $path)""")
    }
}
Set-Content $index $html -NoNewline -Encoding utf8

if ($NoDeploy) { Write-Host "built: $site"; return }

if (-not $env:CLOUDFLARE_API_TOKEN) { $env:CLOUDFLARE_API_TOKEN = [Environment]::GetEnvironmentVariable('CLOUDFLARE_API_TOKEN', 'User') }
$env:CLOUDFLARE_ACCOUNT_ID = '7f5151e36f5f37ac8994294c8d9f7180'
npx --yes wrangler@4 pages deploy $site --project-name helloblazor-drawnui --branch master --commit-dirty=true
if ($LASTEXITCODE -ne 0) { throw 'deploy failed' }
