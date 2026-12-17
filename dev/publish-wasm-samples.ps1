param(
    [string]$OutputRoot = ".\docs\_site"
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

if ([System.IO.Path]::IsPathRooted($OutputRoot)) {
    $publishRoot = [System.IO.Path]::GetFullPath($OutputRoot)
} else {
    $publishRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $OutputRoot))
}

if (-not (Test-Path -LiteralPath $publishRoot)) {
    New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
}

$samples = @(
    @{
        Name = 'sandbox'
        Project = 'src/Blazor/Samples/BlazorSandbox/BlazorSandbox.csproj'
        BaseHref = '/sandbox/'
    }
)

foreach ($sample in $samples) {
    $projectPath = Join-Path $repoRoot $sample.Project
    $destination = Join-Path $publishRoot $sample.Name
    $publishOutput = Join-Path $destination '_publish'

    if (Test-Path -LiteralPath $destination) {
        Remove-Item -LiteralPath $destination -Recurse -Force
    }

    New-Item -ItemType Directory -Path $destination -Force | Out-Null

    $publishArgs = @(
        'publish'
        $projectPath
        '-p:UseSource=false'
        '--configuration'
        'Release'
        '--output'
        $publishOutput
        "-p:BaseHref=$($sample.BaseHref)"
        '-p:NoWarn=1701%3B1702%3BXLS0505%3BCS0108'
    )

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "WASM publish failed for $($sample.Name)" }

    $siteRoot = Join-Path $publishOutput 'wwwroot'
    if (-not (Test-Path -LiteralPath $siteRoot)) {
        $siteRoot = $publishOutput
    }

    $indexPath = Join-Path $siteRoot 'index.html'
    if (-not (Test-Path -LiteralPath $indexPath)) {
        throw "Publish failed for sample '$($sample.Name)': index.html not found."
    }

    $indexHtml = Get-Content -LiteralPath $indexPath -Raw
    if ($indexHtml.Contains('%BASE_HREF%')) {
        $indexHtml = $indexHtml.Replace('%BASE_HREF%', $sample.BaseHref)
    } else {
        $baseTagPattern = '<base\s+href="[^"]*"\s*/?>'
        $baseTagReplacement = [string]::Format('<base href="{0}" />', $sample.BaseHref)
        $updatedIndexHtml = [System.Text.RegularExpressions.Regex]::Replace($indexHtml, $baseTagPattern, $baseTagReplacement, 1)

        if ($indexHtml -notmatch $baseTagPattern) {
            throw "Publish failed for sample '$($sample.Name)': base href tag not found."
        }

        $indexHtml = $updatedIndexHtml
    }

    Set-Content -LiteralPath $indexPath -Value $indexHtml -NoNewline

    # Render public Razor routes with DrawnUi.Net after rewriting the deployment base.
    # Root docs/robots.txt advertises this sitemap and scopes the WASM rule to /sandbox/.
    $twin = Join-Path $repoRoot 'src/Blazor/Samples/BlazorSandbox.Prerender'
    Copy-Item -LiteralPath (Join-Path $repoRoot 'src/Blazor/Samples/HelloBlazor/wwwroot/og.jpg') -Destination $siteRoot
    $oldFolder = $env:DRAWNUI_PRERENDER
    $oldSite = $env:DRAWNUI_SITE_URL
    try {
        $env:DRAWNUI_PRERENDER = $siteRoot
        $env:DRAWNUI_SITE_URL = "https://drawnui.net$($sample.BaseHref)"
        & dotnet run --project $twin -c Release -p:UseSource=false -p:WasmBuildNative=false
        if ($LASTEXITCODE -ne 0) { throw 'Sandbox SEO Pre-render failed' }
    } finally {
        $env:DRAWNUI_PRERENDER = $oldFolder
        $env:DRAWNUI_SITE_URL = $oldSite
    }
    Remove-Item -LiteralPath (Join-Path $siteRoot 'index.template.html')

    # Blazor computed offline integrity before base rewriting and pre-rendering.
    $manifestPath = Join-Path $siteRoot 'service-worker-assets.js'
    $manifestText = Get-Content -LiteralPath $manifestPath -Raw
    $manifest = ($manifestText -replace '^self\.assetsManifest\s*=\s*', '' -replace ';\s*$', '') | ConvertFrom-Json
    $homeAsset = @($manifest.assets | Where-Object url -eq 'index.html')
    if ($homeAsset.Count -ne 1) { throw 'Missing index.html in offline manifest' }
    $hash = [Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($indexPath))
    $homeAsset[0].hash = 'sha256-' + [Convert]::ToBase64String($hash)
    $manifest.version += '-' + [Convert]::ToHexString($hash).Substring(0, 12)
    $json = ConvertTo-Json -InputObject $manifest -Depth 6 -Compress
    Set-Content -LiteralPath $manifestPath -Value "self.assetsManifest = $json;" -NoNewline
    foreach ($suffix in '.gz', '.br') {
        if (Test-Path -LiteralPath "$manifestPath$suffix") { Remove-Item -LiteralPath "$manifestPath$suffix" }
    }

    Get-ChildItem -LiteralPath $siteRoot -Force | ForEach-Object {
        Move-Item -LiteralPath $_.FullName -Destination $destination -Force
    }

    if (Test-Path -LiteralPath $publishOutput) {
        Remove-Item -LiteralPath $publishOutput -Recurse -Force
    }
}