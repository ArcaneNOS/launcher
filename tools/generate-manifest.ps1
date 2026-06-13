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

function Get-FileChunks {
    param(
        [Parameter(Mandatory=$true)]
        [string]$Path,

        [Parameter(Mandatory=$true)]
        [int]$ChunkSize
    )

    $chunks = @()
    $buffer = New-Object byte[] $ChunkSize
    $stream = [System.IO.File]::OpenRead($Path)
    $sha256 = [System.Security.Cryptography.SHA256]::Create()

    try {
        [int]$index = 0
        [long]$offset = 0

        while ($true) {
            $read = $stream.Read($buffer, 0, $buffer.Length)
            if ($read -le 0) {
                break
            }

            $hash = $sha256.ComputeHash($buffer, 0, $read)
            $chunks += @{
                index = $index
                offset = $offset
                size = $read
                hash = ConvertTo-Sha256Hex -HashBytes $hash
            }

            $index++
            $offset += $read
        }
    }
    finally {
        $sha256.Dispose()
        $stream.Dispose()
    }

    return $chunks
}

function New-ManifestFileRecord {
    param(
        [Parameter(Mandatory=$true)]
        [string]$Path,

        [Parameter(Mandatory=$true)]
        [string]$RelativePath,

        [Parameter(Mandatory=$true)]
        [int]$ChunkSize
    )

    Write-Host "  Processing: $RelativePath"

    $file = Get-Item -LiteralPath $Path
    $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLower()
    $size = $file.Length
    $chunks = @(Get-FileChunks -Path $file.FullName -ChunkSize $ChunkSize)

    return [pscustomobject]@{
        Size = $size
        Entry = @{
            path = $RelativePath
            size = $size
            hash = $hash
            chunks = @($chunks)
        }
    }
}

$files = @()
$totalSize = 0
$exclusionContext = New-ClientFileExclusionContext -GameFolder $GameFolder

Get-ChildItem -Path $GameFolder -Recurse -File | ForEach-Object {
    $relativePath = $_.FullName.Substring($GameFolder.Length + 1).Replace('\', '/')
    if (Test-ExcludedClientFile -File $_ -RelativePath $relativePath -Context $exclusionContext) {
        Write-Host "  Skipping: $relativePath" -ForegroundColor DarkGray
        return
    }

    $record = New-ManifestFileRecord -Path $_.FullName -RelativePath $relativePath -ChunkSize $ChunkSizeBytes
    $totalSize += $record.Size
    $files += $record.Entry
}

$hasConfigDat = @($files | Where-Object { $_.path -ieq "Config.dat" }).Count -gt 0
if (-not $hasConfigDat -and -not [string]::IsNullOrWhiteSpace($DefaultConfigDatSource)) {
    $defaultConfigPath = $null
    $downloadedDefaultConfigPath = $null

    try {
        if (Test-Path -LiteralPath $DefaultConfigDatSource -PathType Leaf) {
            $defaultConfigPath = (Resolve-Path -LiteralPath $DefaultConfigDatSource).Path
        }
        else {
            $downloadedDefaultConfigPath = Join-Path ([System.IO.Path]::GetTempPath()) ("arcane-default-config-" + [Guid]::NewGuid().ToString("N") + ".dat")
            Write-Host "  Fetching default Config.dat: $DefaultConfigDatSource"
            Invoke-WebRequest -Uri $DefaultConfigDatSource -OutFile $downloadedDefaultConfigPath -UseBasicParsing
            $defaultConfigPath = $downloadedDefaultConfigPath
        }

        $record = New-ManifestFileRecord -Path $defaultConfigPath -RelativePath "Config.dat" -ChunkSize $ChunkSizeBytes
        $totalSize += $record.Size
        $files += $record.Entry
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
    files = $files
}

$outputPath = Join-Path $GameFolder "manifest.json"
$manifest | ConvertTo-Json -Depth 10 | Out-File $outputPath -Encoding UTF8

Write-Host ""
Write-Host "========================================" -ForegroundColor Green
Write-Host "Manifest generated: $outputPath" -ForegroundColor Green
Write-Host "Total files: $($files.Count)"
Write-Host "Total size: $([math]::Round($totalSize / 1MB, 2)) MB ($([math]::Round($totalSize / 1GB, 2)) GB)"
Write-Host "========================================" -ForegroundColor Green
