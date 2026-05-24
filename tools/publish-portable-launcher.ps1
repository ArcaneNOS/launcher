[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$RuntimeIdentifier = "win-x64",
    [string]$OutputRoot,
    [string]$PackageName = "ArcaneLauncherPortable",
    [switch]$NoZip,
    [switch]$ObfuscateLauncher,
    [string]$SignToolPath,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot "artifacts\portable"
}

$resolvedOutputRoot = [System.IO.Path]::GetFullPath(
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputRoot))
$publishDir = Join-Path $resolvedOutputRoot "publish"
$packageDir = Join-Path $resolvedOutputRoot "package"
$zipPath = Join-Path $resolvedOutputRoot "$PackageName-$RuntimeIdentifier.zip"
$projectPath = Join-Path $repoRoot "Launcher.App\Launcher.App.csproj"

function Reset-Directory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $resolvedPath = [System.IO.Path]::GetFullPath($Path)
    if ([System.IO.Path]::GetPathRoot($resolvedPath) -eq $resolvedPath) {
        throw "Refusing to reset a drive root: $resolvedPath"
    }

    if (Test-Path -LiteralPath $resolvedPath) {
        Remove-Item -LiteralPath $resolvedPath -Recurse -Force
    }

    New-Item -ItemType Directory -Path $resolvedPath -Force | Out-Null
}

function Invoke-CodeSign {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not $SignToolPath -or -not $CertificateThumbprint) {
        return
    }

    if (-not (Test-Path -LiteralPath $SignToolPath -PathType Leaf)) {
        throw "signtool.exe not found at: $SignToolPath"
    }

    & $SignToolPath sign /fd SHA256 /tr $TimestampUrl /td SHA256 /sha1 $CertificateThumbprint $Path
    if ($LASTEXITCODE -ne 0) {
        throw "Code signing failed for: $Path"
    }
}

function Write-UnsignedPackageWarning {
    if ($SignToolPath -and $CertificateThumbprint) {
        return
    }

    Write-Warning "No code-signing certificate was supplied. SmartScreen may show 'Unknown publisher' until the launcher is signed with a trusted code-signing certificate and gains reputation."
}

New-Item -ItemType Directory -Path $resolvedOutputRoot -Force | Out-Null
Reset-Directory -Path $publishDir
Reset-Directory -Path $packageDir
Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue

$publishArgs = @(
    "publish",
    $projectPath,
    "-c",
    $Configuration,
    "-r",
    $RuntimeIdentifier,
    "--self-contained",
    "true",
    "-v",
    "minimal",
    "-o",
    $publishDir,
    "-p:PublishSingleFile=true",
    "-p:EnableCompressionInSingleFile=false",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:DebugType=none",
    "-p:DebugSymbols=false"
)

if (-not $ObfuscateLauncher) {
    $publishArgs += "-p:SkipObfuscation=true"
    $publishArgs += "-p:SkipIntegrityCheck=true"
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "Portable launcher publish failed."
}

$launcherPath = Join-Path $publishDir "Arcane.App.exe"
if (-not (Test-Path -LiteralPath $launcherPath -PathType Leaf)) {
    throw "Published launcher was not found: $launcherPath"
}

Invoke-CodeSign -Path $launcherPath
Copy-Item -Path (Join-Path $publishDir "*") -Destination $packageDir -Recurse -Force

if (-not $NoZip) {
    Compress-Archive -Path (Join-Path $packageDir "*") -DestinationPath $zipPath -CompressionLevel Optimal -Force
}

Write-UnsignedPackageWarning
Write-Host "Portable launcher folder: $packageDir"
if (-not $NoZip) {
    Write-Host "Portable launcher zip: $zipPath"
}
