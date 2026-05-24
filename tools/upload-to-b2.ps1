param(
    [Parameter(Mandatory=$true)]
    [string]$GameFolder,

    [switch]$DryRun
)

# Backblaze B2 Configuration
$Endpoint = $env:ARCANE_B2_ENDPOINT_URL
$BucketName = $env:ARCANE_B2_BUCKET_NAME
$AccessKeyId = $env:ARCANE_B2_ACCESS_KEY_ID
$SecretAccessKey = $env:ARCANE_B2_SECRET_ACCESS_KEY

if ([string]::IsNullOrWhiteSpace($Endpoint) -or
    [string]::IsNullOrWhiteSpace($BucketName) -or
    [string]::IsNullOrWhiteSpace($AccessKeyId) -or
    [string]::IsNullOrWhiteSpace($SecretAccessKey)) {
    Write-Host "ERROR: Missing one or more required environment variables." -ForegroundColor Red
    Write-Host "Required: ARCANE_B2_ENDPOINT_URL, ARCANE_B2_BUCKET_NAME, ARCANE_B2_ACCESS_KEY_ID, ARCANE_B2_SECRET_ACCESS_KEY" -ForegroundColor Yellow
    exit 1
}

# Set AWS environment variables for this session
$env:AWS_ACCESS_KEY_ID = $AccessKeyId
$env:AWS_SECRET_ACCESS_KEY = $SecretAccessKey

function Test-ExcludedClientFile {
    param(
        [Parameter(Mandatory=$true)]
        [System.IO.FileInfo]$File,

        [Parameter(Mandatory=$true)]
        [string]$RelativePath
    )

    $name = $File.Name
    $relative = $RelativePath.Replace('\', '/')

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

function New-CleanUploadStage {
    param(
        [Parameter(Mandatory=$true)]
        [string]$SourceFolder
    )

    $stageRoot = Join-Path $env:TEMP ("arcane-client-upload-stage-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $stageRoot | Out-Null

    $linked = 0
    $excluded = 0
    Get-ChildItem -LiteralPath $SourceFolder -Recurse -File -Force | ForEach-Object {
        $relativePath = $_.FullName.Substring($SourceFolder.Length + 1)
        if (Test-ExcludedClientFile -File $_ -RelativePath $relativePath) {
            $excluded++
            return
        }

        $target = Join-Path $stageRoot $relativePath
        $targetDir = Split-Path -Parent $target
        if (-not (Test-Path -LiteralPath $targetDir)) {
            New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
        }

        New-Item -ItemType HardLink -Path $target -Target $_.FullName | Out-Null
        $linked++
    }

    [pscustomobject]@{
        Path = $stageRoot
        Linked = $linked
        Excluded = $excluded
    }
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "Backblaze B2 Upload Script" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "Source: $GameFolder"
Write-Host "Destination: s3://$BucketName/client/"
Write-Host "Endpoint: $Endpoint"
Write-Host ""

# Check if AWS CLI is installed
if (-not (Get-Command aws -ErrorAction SilentlyContinue)) {
    Write-Host "ERROR: AWS CLI is not installed!" -ForegroundColor Red
    Write-Host ""
    Write-Host "Install it with:" -ForegroundColor Yellow
    Write-Host "  winget install Amazon.AWSCLI"
    Write-Host "  # or download from: https://aws.amazon.com/cli/"
    Write-Host ""
    exit 1
}

# Check if manifest.json exists
$manifestPath = Join-Path $GameFolder "manifest.json"
if (-not (Test-Path $manifestPath)) {
    Write-Host "WARNING: manifest.json not found in $GameFolder" -ForegroundColor Yellow
    Write-Host "Run generate-manifest.ps1 first!" -ForegroundColor Yellow
    Write-Host ""
    $continue = Read-Host "Continue anyway? (y/n)"
    if ($continue -ne "y") {
        exit 0
    }
}

$stage = New-CleanUploadStage -SourceFolder $GameFolder
Write-Host "Staged clean client payload: $($stage.Path)"
Write-Host "Staged files: $($stage.Linked)"
Write-Host "Excluded local-only/launcher files: $($stage.Excluded)"
Write-Host ""

# Build the sync command
$syncArgs = @(
    "s3", "sync",
    $stage.Path,
    "s3://$BucketName/client/",
    "--endpoint-url", $Endpoint,
    "--delete"
)

if ($DryRun) {
    $syncArgs += "--dryrun"
    Write-Host "DRY RUN MODE - No files will be uploaded" -ForegroundColor Yellow
    Write-Host ""
}

Write-Host "Starting upload..." -ForegroundColor Green
Write-Host ""

$exitCode = 0
try {
    # Execute the sync
    & aws @syncArgs
    $exitCode = $LASTEXITCODE
} finally {
    if ($stage -and (Test-Path -LiteralPath $stage.Path)) {
        Remove-Item -LiteralPath $stage.Path -Recurse -Force
    }
}

if ($exitCode -eq 0) {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Green
    if ($DryRun) {
        Write-Host "Dry run completed!" -ForegroundColor Green
        Write-Host "Remove -DryRun to actually upload." -ForegroundColor Yellow
    } else {
        Write-Host "Upload completed successfully!" -ForegroundColor Green
        Write-Host ""
        Write-Host "Your files are now available at:" -ForegroundColor Cyan
        Write-Host "  https://cdn.arcanegn.com/"
    }
    Write-Host "========================================" -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Red
    Write-Host "Upload failed! Check the errors above." -ForegroundColor Red
    Write-Host "========================================" -ForegroundColor Red
    exit $exitCode
}

# Clear credentials from environment
$env:AWS_ACCESS_KEY_ID = $null
$env:AWS_SECRET_ACCESS_KEY = $null
