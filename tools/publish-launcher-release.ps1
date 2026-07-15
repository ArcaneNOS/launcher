[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipBuild,
    [switch]$SkipUpload,
    [string]$CdnBaseUrl = "https://cdn.arcanegn.com",
    [string]$CloudflareZoneId = $env:ARCANE_CLOUDFLARE_ZONE_ID,
    [string]$CloudflareApiToken = $env:ARCANE_CLOUDFLARE_API_TOKEN,
    [string]$SignToolPath,
    [string]$CertificateThumbprint
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$launcherProject = Join-Path $repoRoot "Launcher.App\Launcher.App.csproj"
$buildInstaller = Join-Path $PSScriptRoot "build-installer.ps1"
$launcherPublishDir = Join-Path $repoRoot "artifacts\installer\launcher-publish"
$installerPath = Join-Path $repoRoot "artifacts\installer\output\ArcaneSetup.exe"
$releaseRoot = Join-Path $repoRoot "artifacts\launcher-release"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$project = Get-Content -LiteralPath $launcherProject -Raw
    $versionNode = $project.SelectSingleNode('/Project/PropertyGroup/Version')
    $Version = if ($versionNode) { $versionNode.InnerText } else { $null }
}
if ([string]::IsNullOrWhiteSpace($Version) -or $Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Launcher version must be a numeric semantic version such as 1.2.0."
}

$versionRoot = Join-Path $releaseRoot $Version
$packageStage = Join-Path $versionRoot "package"
$packageName = "ArcaneLauncher-$Version-win-x64.zip"
$packagePath = Join-Path $versionRoot $packageName
$feedPath = Join-Path $versionRoot "latest.json"
$releaseManifestPath = Join-Path $packageStage "launcher-release.json"

function Reset-Directory {
    param([Parameter(Mandatory=$true)][string]$Path)
    $resolved = [System.IO.Path]::GetFullPath($Path)
    if ([System.IO.Path]::GetPathRoot($resolved) -eq $resolved) {
        throw "Refusing to reset a drive root: $resolved"
    }
    if (Test-Path -LiteralPath $resolved) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
    New-Item -ItemType Directory -Path $resolved -Force | Out-Null
}

if (-not $SkipBuild) {
    $buildArgs = @{ Version = $Version }
    if ($SignToolPath) { $buildArgs.SignToolPath = $SignToolPath }
    if ($CertificateThumbprint) { $buildArgs.CertificateThumbprint = $CertificateThumbprint }
    & $buildInstaller @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Launcher installer build failed."
    }
}

if (-not (Test-Path -LiteralPath $launcherPublishDir -PathType Container)) {
    throw "Launcher publish directory is missing: $launcherPublishDir"
}
if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Launcher installer is missing: $installerPath"
}

Reset-Directory -Path $versionRoot
New-Item -ItemType Directory -Path $packageStage -Force | Out-Null
Get-ChildItem -LiteralPath $launcherPublishDir -Force | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $packageStage -Recurse -Force
}

$releaseFiles = @(
    Get-ChildItem -LiteralPath $packageStage -Recurse -File -Force |
        Where-Object Name -NE 'launcher-release.json' |
        Sort-Object FullName |
        ForEach-Object {
            $relative = $_.FullName.Substring($packageStage.Length + 1).Replace('\', '/')
            [ordered]@{
                path = $relative
                size = $_.Length
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        }
)

$releaseManifest = [ordered]@{
    version = $Version
    entryPoint = 'Arcane.App.exe'
    files = $releaseFiles
    delete = @('Velopack.dll', 'NuGet.Versioning.dll')
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText(
    $releaseManifestPath,
    ($releaseManifest | ConvertTo-Json -Depth 6),
    $utf8NoBom)

Compress-Archive -Path (Join-Path $packageStage '*') -DestinationPath $packagePath -CompressionLevel Optimal -Force
$package = Get-Item -LiteralPath $packagePath
$packageHash = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
$packageUrl = "$($CdnBaseUrl.TrimEnd('/'))/launcher/releases/${packageName}?v=$packageHash"
$feed = [ordered]@{
    version = $Version
    publishedAtUtc = [DateTimeOffset]::UtcNow.ToString('O')
    packageUrl = $packageUrl
    packageSha256 = $packageHash
    packageSize = $package.Length
}
[System.IO.File]::WriteAllText($feedPath, ($feed | ConvertTo-Json), $utf8NoBom)

Write-Host "Launcher package: $packagePath"
Write-Host "Package SHA-256: $packageHash"
Write-Host "Launcher feed: $feedPath"

if ($SkipUpload) {
    Write-Host "Skipping CDN upload."
    return
}

$endpoint = $env:ARCANE_B2_ENDPOINT_URL
$bucket = $env:ARCANE_B2_BUCKET_NAME
$accessKey = $env:ARCANE_B2_ACCESS_KEY_ID
$secretKey = $env:ARCANE_B2_SECRET_ACCESS_KEY
if ([string]::IsNullOrWhiteSpace($endpoint) -or
    [string]::IsNullOrWhiteSpace($bucket) -or
    [string]::IsNullOrWhiteSpace($accessKey) -or
    [string]::IsNullOrWhiteSpace($secretKey)) {
    throw "Missing ARCANE_B2_ENDPOINT_URL, ARCANE_B2_BUCKET_NAME, ARCANE_B2_ACCESS_KEY_ID, or ARCANE_B2_SECRET_ACCESS_KEY."
}

$env:AWS_ACCESS_KEY_ID = $accessKey
$env:AWS_SECRET_ACCESS_KEY = $secretKey
try {
    $uploads = @(
        @($packagePath, "s3://$bucket/client/launcher/releases/$packageName", 'public, max-age=31536000, immutable'),
        @($installerPath, "s3://$bucket/client/ArcaneSetup.exe", 'public, max-age=300'),
        @($installerPath, "s3://$bucket/client/launcher/releases/ArcaneSetup-$Version.exe", 'public, max-age=31536000, immutable'),
        @($feedPath, "s3://$bucket/client/launcher/releases/latest.json", 'no-store, no-cache, must-revalidate')
    )
    foreach ($upload in $uploads) {
        & aws s3 cp $upload[0] $upload[1] --endpoint-url $endpoint --cache-control $upload[2] --only-show-errors
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to upload $($upload[1])."
        }
    }
}
finally {
    $env:AWS_ACCESS_KEY_ID = $null
    $env:AWS_SECRET_ACCESS_KEY = $null
}

if (-not [string]::IsNullOrWhiteSpace($CloudflareZoneId) -and
    -not [string]::IsNullOrWhiteSpace($CloudflareApiToken)) {
    $headers = @{ Authorization = "Bearer $CloudflareApiToken"; 'Content-Type' = 'application/json' }
    $body = @{ purge_everything = $true } | ConvertTo-Json -Compress
    $purge = Invoke-RestMethod -Method Post `
        -Uri "https://api.cloudflare.com/client/v4/zones/$CloudflareZoneId/purge_cache" `
        -Headers $headers `
        -Body $body
    if (-not $purge.success) {
        throw "Cloudflare purge failed."
    }
}
else {
    Write-Warning "Cloudflare credentials are not set; the release was uploaded but the CDN cache was not purged."
}

Write-Host "Launcher release $Version uploaded."
