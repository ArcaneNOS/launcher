param(
    [Parameter(Mandatory=$true)]
    [string]$GameFolder,

    [Parameter(Mandatory=$true)]
    [string]$Version,

    [string]$PatchNotes = "Version $Version"
)

Write-Host "Generating manifest for version $Version..." -ForegroundColor Cyan
Write-Host "Scanning folder: $GameFolder"
Write-Host ""

. "$PSScriptRoot\client-file-exclusions.ps1"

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

    $files += @{
        path = $relativePath
        size = $size
        hash = $hash
        chunks = @()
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
