# Publishes a Blazor sample site of this repo to its Cloudflare Pages project. Needs CLOUDFLARE_API_TOKEN (user env)
# and the wasm-tools workload.
#   dev\publish-blazor-site.ps1 -Site hello   -> https://helloblazor.drawnui.net (src/Blazor/Samples/HelloBlazor)
#   dev\publish-blazor-site.ps1 -Site add3d   -> https://add3dblazor.drawnui.net (src/Blazor/Samples/Add3dGallery)
#
# drawnui.net lets browsers keep .js files for 4 hours, and .NET keeps the name of _framework/dotnet.<hash>.js when only
# the list of app files inside it changes, so a returning visitor ran the previous build. The script renames that file
# after its content and stamps the other plain names index.html loads, so every new build is fetched at once.
#
#   -NuGet     HelloBlazor on the released packages instead of this repo's DrawnUI source
#   -NoDeploy  build and stamp only
param([ValidateSet('hello', 'add3d')] [string]$Site = 'hello', [switch]$NuGet, [switch]$NoDeploy)
$ErrorActionPreference = 'Stop'

$project = Join-Path $PSScriptRoot @{ hello = '..\src\Blazor\Samples\HelloBlazor\HelloBlazor.csproj'; add3d = '..\src\Blazor\Samples\Add3dGallery\Add3dGallery.csproj' }[$Site]
$pages = @{ hello = 'helloblazor-drawnui'; add3d = 'add3dblazor-drawnui' }[$Site]
$out = Join-Path ([IO.Path]::GetTempPath()) "blazor-publish-$Site"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

$useSource = if ($NuGet) { 'false' } else { 'true' }
dotnet publish $project -c Release -nologo -p:UseSource=$useSource -o $out
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

$root = Join-Path $out 'wwwroot'
# Cloudflare compresses by itself
Get-ChildItem $root -Recurse -Include *.br, *.gz | Remove-Item -Force

function Get-ShortHash([string]$path) {
    (Get-FileHash $path -Algorithm SHA256).Hash.Substring(0, 10).ToLowerInvariant()
}

$index = Join-Path $root 'index.html'
$html = Get-Content $index -Raw

# dotnet.<hash>.js -> dotnet.<hash>.<content hash>.js
$framework = Join-Path $root '_framework'
foreach ($file in Get-ChildItem $framework -Filter 'dotnet.*.js' | Where-Object { $_.Name -match '^dotnet\.[a-z0-9]+\.js$' }) {
    $stamped = $file.Name -replace '\.js$', ".$(Get-ShortHash $file.FullName).js"
    Rename-Item $file.FullName $stamped
    $html = $html.Replace($file.Name, $stamped)
    Write-Host "stamped $($file.Name) -> $stamped"
}

# plain names index.html loads: ?v=<content hash>
foreach ($name in @('_framework/blazor.webassembly.js', 'drawnui_gray.svg', 'favicon.ico', 'og.jpg')) {
    $path = Join-Path $root $name
    if (Test-Path $path) {
        $html = $html.Replace("""$name""", """$name`?v=$(Get-ShortHash $path)""")
    }
}
Set-Content $index $html -NoNewline -Encoding utf8

# HelloBlazor: a static page per screen for search engines and link previews, drawn by the app's console twin
if ($Site -eq 'hello') {
    $env:DRAWNUI_PRERENDER = $root
    $env:DRAWNUI_SITE_URL = 'https://helloblazor.drawnui.net/'
    try {
        dotnet run --project (Join-Path $PSScriptRoot '..\src\Blazor\Samples\HelloBlazor.Prerender\HelloBlazor.Prerender.csproj') -c Release -nologo
        if ($LASTEXITCODE -ne 0) { throw 'prerender failed' }
    }
    finally {
        Remove-Item Env:DRAWNUI_PRERENDER, Env:DRAWNUI_SITE_URL -ErrorAction SilentlyContinue
    }
    Remove-Item (Join-Path $root 'index.template.html') -ErrorAction SilentlyContinue
}

if ($NoDeploy) { Write-Host "built: $root"; return }

if (-not $env:CLOUDFLARE_API_TOKEN) { $env:CLOUDFLARE_API_TOKEN = [Environment]::GetEnvironmentVariable('CLOUDFLARE_API_TOKEN', 'User') }
$env:CLOUDFLARE_ACCOUNT_ID = '7f5151e36f5f37ac8994294c8d9f7180'
npx --yes wrangler@4 pages deploy $root --project-name $pages --branch master --commit-dirty=true
if ($LASTEXITCODE -ne 0) { throw 'deploy failed' }
