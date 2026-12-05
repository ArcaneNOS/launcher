param(
    [Parameter(Mandatory=$true)]
    [string]$GameFolder,

    [Parameter(Mandatory=$true)]
    [string]$Version,

    [string]$PatchNotes = "Version $Version",

    [ValidateRange(1, 2147483647)]
    [int]$ChunkSizeBytes = 1048576,

    [string]$DefaultConfigDatSource = "https://cdn.arcanegn.com/client/Config.dat"
)

$ErrorActionPreference = "Stop"

Write-Host "Generating manifest for version $Version..." -ForegroundColor Cyan
Write-Host "Scanning folder: $GameFolder"
Write-Host ""

. "$PSScriptRoot\client-file-exclusions.ps1"

function ConvertTo-Sha256Hex {
    param(
        [Parameter(Mandatory=$true)]
        [byte[]]$HashBytes
    )

    return ([System.BitConverter]::ToString($HashBytes) -replace "-", "").ToLowerInvariant()
}

function New-ManifestFileRecord {
    param([string]$Path, [string]$RelativePath, [int]$ChunkSize)

    Write-Host "  Processing: $RelativePath"
    $stream = [System.IO.File]::OpenRead($Path)
    $chunks = [System.Collections.Generic.List[object]]::new()
    $wholeHash = [System.Security.Cryptography.SHA256]::Create()
    $chunkHash = [System.Security.Cryptography.SHA256]::Create()
    try {
        $buffer = New-Object byte[] $ChunkSize
        [long]$offset = 0
        do {
            $count = 0
            while ($count -lt $ChunkSize) {
                $read = $stream.Read($buffer, $count, $ChunkSize - $count)
                if ($read -eq 0) { break }
                $count += $read
            }
            if ($count -gt 0) {
                [void]$wholeHash.TransformBlock($buffer, 0, $count, $buffer, 0)
                $chunks.Add(@{
                    index = $chunks.Count
                    offset = $offset
                    size = $count
                    hash = ConvertTo-Sha256Hex ($chunkHash.ComputeHash($buffer, 0, $count))
                })
                $offset += $count
            }
        } while ($count -eq $ChunkSize)
        [void]$wholeHash.TransformFinalBlock($buffer, 0, 0)
        return @{
            path = $RelativePath
            size = $offset
            hash = ConvertTo-Sha256Hex $wholeHash.Hash
            chunks = $chunks.ToArray()
        }
    }
    finally {
        $chunkHash.Dispose()
        $wholeHash.Dispose()
        $stream.Dispose()
    }
}

$files = [System.Collections.Generic.List[object]]::new()
[long]$totalSize = 0
$rootPath = (Get-Item -LiteralPath $GameFolder -ErrorAction Stop).FullName.TrimEnd('\', '/') + '\'
$exclusionContext = New-ClientFileExclusionContext -GameFolder $rootPath
$defaultSourcePath = $null
if ($DefaultConfigDatSource -and [System.IO.File]::Exists($DefaultConfigDatSource)) {
    $defaultSourcePath = (Get-Item -LiteralPath $DefaultConfigDatSource).FullName
}

foreach ($file in Get-ChildItem -LiteralPath $rootPath -Recurse -File) {
    $relativePath = $file.FullName.Substring($rootPath.Length).Replace('\', '/')
    if ($file.FullName -eq $defaultSourcePath -or
        (Test-ExcludedClientFile -File $file -RelativePath $relativePath -Context $exclusionContext)) {
        Write-Host "  Skipping: $relativePath" -ForegroundColor DarkGray
        continue
    }

    $record = New-ManifestFileRecord -Path $file.FullName -RelativePath $relativePath -ChunkSize $ChunkSizeBytes
    $totalSize += $record.size
    $files.Add($record)
}

if (-not [string]::IsNullOrWhiteSpace($DefaultConfigDatSource)) {
    $defaultConfigPath = $null
    $downloadedDefaultConfigPath = $null

    try {
        if ($defaultSourcePath) {
            $defaultConfigPath = $defaultSourcePath
        }
        else {
            $downloadedDefaultConfigPath = Join-Path ([System.IO.Path]::GetTempPath()) ("arcane-default-config-" + [Guid]::NewGuid().ToString("N") + ".dat")
            Write-Host "  Fetching default Config.dat: $DefaultConfigDatSource"
            Invoke-WebRequest -Uri $DefaultConfigDatSource -OutFile $downloadedDefaultConfigPath -UseBasicParsing
            $defaultConfigPath = $downloadedDefaultConfigPath
        }

        $record = New-ManifestFileRecord -Path $defaultConfigPath -RelativePath "Config.dat" -ChunkSize $ChunkSizeBytes
        $totalSize += $record.Size
        $files.Add($record)
    }
    finally {
        if ($downloadedDefaultConfigPath -and (Test-Path -LiteralPath $downloadedDefaultConfigPath)) {
            Remove-Item -LiteralPath $downloadedDefaultConfigPath -Force
        }
    }
}

$manifest = @{
    version = $Version
    releaseDate = (Get-Date).ToString("o")
    patchNotes = $PatchNotes
    totalSize = $totalSize
    files = $files.ToArray()
}

$outputPath = Join-Path $GameFolder "manifest.json"
$manifest | ConvertTo-Json -Depth 10 | Out-File $outputPath -Encoding UTF8

Write-Host ""
Write-Host "========================================" -ForegroundColor Green
Write-Host "Manifest generated: $outputPath" -ForegroundColor Green
Write-Host "Total files: $($files.Count)"
Write-Host "Total size: $([math]::Round($totalSize / 1MB, 2)) MB ($([math]::Round($totalSize / 1GB, 2)) GB)"
Write-Host "========================================" -ForegroundColor Green
