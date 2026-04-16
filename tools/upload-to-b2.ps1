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

# Build the sync command
$syncArgs = @(
    "s3", "sync",
    $GameFolder,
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

# Execute the sync
& aws @syncArgs

if ($LASTEXITCODE -eq 0) {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Green
    if ($DryRun) {
        Write-Host "Dry run completed!" -ForegroundColor Green
        Write-Host "Remove -DryRun to actually upload." -ForegroundColor Yellow
    } else {
        Write-Host "Upload completed successfully!" -ForegroundColor Green
        Write-Host ""
        Write-Host "Your files are now available at:" -ForegroundColor Cyan
        Write-Host "  https://f003.backblazeb2.com/file/$BucketName/client/"
    }
    Write-Host "========================================" -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "========================================" -ForegroundColor Red
    Write-Host "Upload failed! Check the errors above." -ForegroundColor Red
    Write-Host "========================================" -ForegroundColor Red
    exit 1
}

# Clear credentials from environment
$env:AWS_ACCESS_KEY_ID = $null
$env:AWS_SECRET_ACCESS_KEY = $null
