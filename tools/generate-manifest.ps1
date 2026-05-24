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

$files = @()
$totalSize = 0

function Test-ExcludedClientFile {
    param(
        [Parameter(Mandatory=$true)]
        [System.IO.FileInfo]$File,

        [Parameter(Mandatory=$true)]
        [string]$RelativePath
    )

    $name = $File.Name
    $relative = $RelativePath.Replace('\', '/')

    if ($relative -ieq "manifest.json") { return $true }
    if ($relative -ieq "NostaleEU.ini") { return $true }
    if ($relative -match '(?i)^runtimes/') { return $true }
    if ($name -match '(?i)\.bak($|[._-])') { return $true }
    if ($name -match '(?i)\.before-') { return $true }
    if ($name -match '(?i)\.log($|[._-])') { return $true }
    if ($name -match '(?i)\.prev($|[._-]|\d)') { return $true }
    if ($name -match '(?i)\.pdb$') { return $true }
    if ($name -match '(?i)^Launcher\.') { return $true }
    if ($name -match '(?i)^Arcane\.(App|Application|Domain|Infrastructure|Presentation)(\.|$)') { return $true }
    if ($name -match '(?i)^ArcaneLauncher') { return $true }
    if ($name -match '(?i)^NostaleLauncher\.exe$') { return $true }
    if ($name -match '(?i)^AWSSDK\.') { return $true }
    if ($name -match '(?i)^CommunityToolkit\.Mvvm\.dll$') { return $true }
    if ($name -match '(?i)^Microsoft\.Extensions\.') { return $true }
    if ($name -match '(?i)^NuGet\.Versioning\.dll$') { return $true }
    if ($name -match '(?i)^System\.(CodeDom|Diagnostics\.|IO\.Pipelines|Management|Text\.)') { return $true }
    if ($name -match '(?i)^Velopack\.dll$') { return $true }
    if ($name -match '(?i)^Wpf\.Ui') { return $true }

    return $false
}

Get-ChildItem -Path $GameFolder -Recurse -File | ForEach-Object {
    $relativePath = $_.FullName.Substring($GameFolder.Length + 1).Replace('\', '/')
    if (Test-ExcludedClientFile -File $_ -RelativePath $relativePath) {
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
