param(
    [Parameter(Mandatory=$true)]
    [string]$GameFolder,

    [Parameter(Mandatory=$true)]
    [string]$Version,

    [string]$PatchNotes = "Version $Version",

    [ValidateRange(1, 2147483647)]
    [int]$ChunkSizeBytes = 1048576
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

$files = @()
$totalSize = 0
$exclusionContext = New-ClientFileExclusionContext -GameFolder $GameFolder

Get-ChildItem -Path $GameFolder -Recurse -File | ForEach-Object {
    $relativePath = $_.FullName.Substring($GameFolder.Length + 1).Replace('\', '/')
    if (Test-ExcludedClientFile -File $_ -RelativePath $relativePath -Context $exclusionContext) {
        Write-Host "  Skipping: $relativePath" -ForegroundColor DarkGray
        return
    }

    Write-Host "  Processing: $relativePath"

    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower()
    $size = $_.Length
    $totalSize += $size
    $chunks = @(Get-FileChunks -Path $_.FullName -ChunkSize $ChunkSizeBytes)

    $files += @{
        path = $relativePath
        size = $size
        hash = $hash
        chunks = @($chunks)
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
