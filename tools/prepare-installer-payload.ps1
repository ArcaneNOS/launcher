[CmdletBinding()]
param(
    [string]$SourceRoot = "C:\Arcane",
    [string]$OutputDir = (Join-Path $PSScriptRoot "..\artifacts\installer\payload"),
    # By default the installer ships only the launcher "base": every file listed in the
    # download manifest is excluded because the launcher fetches/updates it from the CDN on
    # first run. Pass -IncludeManifestFiles to bundle the full game into the installer instead.
    [switch]$IncludeManifestFiles
)

$ErrorActionPreference = "Stop"

# Relative paths (normalized) of every file the launcher downloads from the CDN. Populated from
# the download manifest in $SourceRoot; left empty when -IncludeManifestFiles is set.
$script:ManifestDownloadPaths = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

function Initialize-ManifestDownloadPaths {
    param([Parameter(Mandatory = $true)][string]$ResolvedSourceRoot)

    $manifestPath = Join-Path $ResolvedSourceRoot "manifest.json"
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "Base-only payload requested but no download manifest found at: $manifestPath (pass -IncludeManifestFiles to bundle the full game)."
    }

    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    foreach ($entry in $manifest.files) {
        $normalized = $entry.path.Replace('/', '\').TrimStart('\')
        [void]$script:ManifestDownloadPaths.Add($normalized)
    }
    Write-Host "Loaded download manifest: $($script:ManifestDownloadPaths.Count) launcher-downloaded files will be excluded from the installer base."
}

function Get-FullPath([string]$Path) {
    return [System.IO.Path]::GetFullPath(($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)))
}

function Test-ArcaneInstallerPayloadExcluded {
    param(
        [Parameter(Mandatory = $true)][string]$RelativePath,
        [Parameter(Mandatory = $true)][System.IO.FileInfo]$File
    )

    $name = $File.Name
    if ($name -ieq "NostaleEU.ini") { return $true }
    if ($name -like "Launcher.*" -and $RelativePath -ine "launcher.config.json") { return $true }
    if ($name -like "*.pdb") { return $true }
    if ($name -like "*.tmp") { return $true }
    if ($name -like "*.dmp") { return $true }
    if ($name -like "*.bak") { return $true }
    if ($name -like "*.log") { return $true }
    if ($name -like "*.log.prev") { return $true }
    if ($name -match '(?i)\.log(\..*)?$') { return $true }
    if ($name -match '(?i)\.bak$') { return $true }
    if ($RelativePath -match '(?i)(^|[\\/])\.git([\\/]|$)') { return $true }
    if ($RelativePath -match '(?i)(^|[\\/])\$Recycle\.Bin([\\/]|$)') { return $true }

    # Base-only: skip anything the launcher downloads/updates from the CDN (everything in the
    # download manifest). Leaves just the launcher's own files in the installer payload.
    $normalizedRelative = $RelativePath.Replace('/', '\').TrimStart('\')
    if ($script:ManifestDownloadPaths.Contains($normalizedRelative)) { return $true }

    return $false
}

function Copy-ArcaneInstallerPayload {
    param(
        [Parameter(Mandatory = $true)][string]$ResolvedSourceRoot,
        [Parameter(Mandatory = $true)][string]$ResolvedOutputDir
    )

    $sourceRootWithSlash = $ResolvedSourceRoot.TrimEnd('\') + '\'
    Get-ChildItem -LiteralPath $ResolvedSourceRoot -Force -Recurse -File | ForEach-Object {
        $relative = $_.FullName.Substring($sourceRootWithSlash.Length)
        if (Test-ArcaneInstallerPayloadExcluded -RelativePath $relative -File $_) {
            return
        }

        $target = Join-Path $ResolvedOutputDir $relative
        $targetDirectory = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $targetDirectory)) {
            New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null
        }

        Copy-Item -LiteralPath $_.FullName -Destination $target -Force
    }
}

$resolvedSourceRoot = Get-FullPath $SourceRoot
$resolvedOutputDir = Get-FullPath $OutputDir

if (-not (Test-Path -LiteralPath $resolvedSourceRoot -PathType Container)) {
    throw "Source root does not exist: $resolvedSourceRoot"
}

if ([System.IO.Path]::GetPathRoot($resolvedOutputDir) -eq $resolvedOutputDir) {
    throw "Refusing to use a drive root as payload output: $resolvedOutputDir"
}

if ($IncludeManifestFiles) {
    Write-Host "IncludeManifestFiles set: bundling the full game into the installer (no base-only filtering)."
}
else {
    Initialize-ManifestDownloadPaths -ResolvedSourceRoot $resolvedSourceRoot
}

if (Test-Path -LiteralPath $resolvedOutputDir) {
    Remove-Item -LiteralPath $resolvedOutputDir -Recurse -Force
}

New-Item -ItemType Directory -Path $resolvedOutputDir -Force | Out-Null
Copy-ArcaneInstallerPayload -ResolvedSourceRoot $resolvedSourceRoot -ResolvedOutputDir $resolvedOutputDir

$fileCount = (Get-ChildItem -LiteralPath $resolvedOutputDir -Recurse -File | Measure-Object).Count
Write-Host "Prepared installer payload: $resolvedOutputDir ($fileCount files)"
