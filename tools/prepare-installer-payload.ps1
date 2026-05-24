[CmdletBinding()]
param(
    [string]$SourceRoot = "C:\Arcane",
    [string]$OutputDir = (Join-Path $PSScriptRoot "..\artifacts\installer\payload")
)

$ErrorActionPreference = "Stop"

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
    if ($name -like "Launcher.*") { return $true }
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

if (Test-Path -LiteralPath $resolvedOutputDir) {
    Remove-Item -LiteralPath $resolvedOutputDir -Recurse -Force
}

New-Item -ItemType Directory -Path $resolvedOutputDir -Force | Out-Null
Copy-ArcaneInstallerPayload -ResolvedSourceRoot $resolvedSourceRoot -ResolvedOutputDir $resolvedOutputDir

$fileCount = (Get-ChildItem -LiteralPath $resolvedOutputDir -Recurse -File | Measure-Object).Count
Write-Host "Prepared installer payload: $resolvedOutputDir ($fileCount files)"
