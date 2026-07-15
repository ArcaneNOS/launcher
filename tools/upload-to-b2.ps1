param(
    [Parameter(Mandatory=$true)]
    [string]$GameFolder,

    [switch]$DryRun,
    [switch]$IncludeConfigDat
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

. "$PSScriptRoot\client-file-exclusions.ps1"

function New-CleanUploadStage {
    param(
        [Parameter(Mandatory=$true)]
        [string]$SourceFolder,

        [switch]$IncludeConfigDat
    )

    $stageRoot = Join-Path $env:TEMP ("arcane-client-upload-stage-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $stageRoot | Out-Null

    $exclusionContext = New-ClientFileExclusionContext -GameFolder $SourceFolder
    $linked = 0
    $excluded = 0
    Get-ChildItem -LiteralPath $SourceFolder -Recurse -File -Force | ForEach-Object {
        $relativePath = $_.FullName.Substring($SourceFolder.Length + 1)
        if (-not $IncludeConfigDat -and $relativePath.Replace('\', '/') -ieq 'Config.dat') {
            $excluded++
            return
        }

        if (Test-ExcludedClientFile -File $_ -RelativePath $relativePath -Context $exclusionContext -ExcludeManifest:$false) {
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

function Assert-ManifestFilesAreStaged {
    param(
        [Parameter(Mandatory=$true)]
        [string]$ManifestPath,

        [Parameter(Mandatory=$true)]
        [string]$StagePath,

        [switch]$IncludeConfigDat
    )

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        return
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $missing = @()
    foreach ($file in @($manifest.files)) {
        $relative = ([string]$file.path).Replace('\', '/').TrimStart('/')
        if ([string]::IsNullOrWhiteSpace($relative)) {
            continue
        }

        if (-not $IncludeConfigDat -and $relative -ieq 'Config.dat') {
            continue
        }

        $stageRelative = $relative.Replace('/', [System.IO.Path]::DirectorySeparatorChar)
        $stageFile = Join-Path $StagePath $stageRelative
        if (-not (Test-Path -LiteralPath $stageFile -PathType Leaf)) {
            $missing += $relative
        }
    }

    if ($missing.Count -gt 0) {
        throw "Manifest references files that are not present in the clean upload stage: $($missing -join ', ')"
    }
}

function Assert-ExcludedConfigMatchesB2Origin {
    param(
        [Parameter(Mandatory=$true)]
        [string]$ManifestPath,

        [Parameter(Mandatory=$true)]
        [string]$BucketName,

        [Parameter(Mandatory=$true)]
        [string]$Endpoint,

        [switch]$IncludeConfigDat
    )

    if ($IncludeConfigDat -or -not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        return
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $configEntry = @($manifest.files | Where-Object { ([string]$_.path).Replace('\', '/') -ieq 'Config.dat' }) | Select-Object -First 1
    if ($null -eq $configEntry) {
        return
    }

    $originConfig = Join-Path $env:TEMP ("arcane-origin-config-" + [Guid]::NewGuid().ToString("N") + ".dat")
    try {
        & aws s3 cp `
            "s3://$BucketName/client/Config.dat" `
            $originConfig `
            --endpoint-url $Endpoint `
            --only-show-errors | Out-Host
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $originConfig -PathType Leaf)) {
            throw "Could not download the current B2 client/Config.dat for manifest consistency validation."
        }

        $originFile = Get-Item -LiteralPath $originConfig
        $originHash = (Get-FileHash -LiteralPath $originConfig -Algorithm SHA256).Hash.ToLowerInvariant()
        $manifestHash = ([string]$configEntry.hash).ToLowerInvariant()
        $manifestSize = [int64]$configEntry.size
        if ($originFile.Length -ne $manifestSize -or $originHash -ne $manifestHash) {
            throw "manifest.json references Config.dat size=$manifestSize hash=$manifestHash, but the excluded B2 object is size=$($originFile.Length) hash=$originHash. Refusing to publish a manifest/CDN mismatch. Rerun with -IncludeConfigDat only if the local Config.dat is the intended public default."
        }

        Write-Host "Verified excluded Config.dat matches the manifest and current B2 origin."
    }
    finally {
        Remove-Item -LiteralPath $originConfig -Force -ErrorAction SilentlyContinue
    }
}

function Assert-FullClientManifest {
    param(
        [Parameter(Mandatory=$true)]
        [string]$ManifestPath
    )

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        return
    }

    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $files = @($manifest.files)
    $paths = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($file in $files) {
        $relative = ([string]$file.path).Replace('\', '/').TrimStart('/')
        if (-not [string]::IsNullOrWhiteSpace($relative)) {
            [void]$paths.Add($relative)
        }
    }

    $requiredPaths = @(
        'Arcane.exe',
        'libcef.dll',
        'NostaleData/NSipData.NOS'
    )
    $missingRequired = @($requiredPaths | Where-Object { -not $paths.Contains($_) })

    if ($files.Count -lt 100 -or $missingRequired.Count -gt 0) {
        throw "Manifest does not look like the full Arcane client. Refusing to publish a partial data-folder manifest. File count: $($files.Count). Missing required paths: $($missingRequired -join ', '). Use -GameFolder C:\Arcane, not C:\Arcane\NostaleData or client-files."
    }
}

function Write-Utf8NoBomFile {
    param(
        [Parameter(Mandatory=$true)]
        [string]$Path,

        [Parameter(Mandatory=$true)]
        [string]$Content
    )

    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($Path, $Content, $utf8NoBom)
}

function New-B2DeleteTarget {
    param(
        $ObjectVersion
    )

    if ($null -eq $ObjectVersion) {
        return $null
    }

    $key = [string]$ObjectVersion.Key
    $versionId = [string]$ObjectVersion.VersionId
    if ([string]::IsNullOrWhiteSpace($key) -or [string]::IsNullOrWhiteSpace($versionId)) {
        return $null
    }

    return [pscustomobject]@{
        Key = $key
        VersionId = $versionId
    }
}

function Publish-ManifestObjects {
    param(
        [Parameter(Mandatory=$true)]
        [string]$ManifestPath,

        [Parameter(Mandatory=$true)]
        [string]$BucketName,

        [Parameter(Mandatory=$true)]
        [string]$Endpoint
    )

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        Write-Warning "manifest.json not found at $ManifestPath; skipping explicit manifest publish."
        return
    }

    Write-Host ""
    Write-Host "Publishing manifest objects..." -ForegroundColor Green
    foreach ($manifestKey in @("manifest.json", "client/manifest.json")) {
        & aws s3 cp `
            $ManifestPath `
            "s3://$BucketName/$manifestKey" `
            --endpoint-url $Endpoint `
            --content-type "application/json" `
            --cache-control "no-cache, no-store, must-revalidate" | Out-Host

        if ($LASTEXITCODE -ne 0) {
            throw "Failed to publish $manifestKey."
        }
    }
}

function Publish-IntegrityCriticalObjects {
    param(
        [Parameter(Mandatory=$true)]
        [string]$StagePath,

        [Parameter(Mandatory=$true)]
        [string]$BucketName,

        [Parameter(Mandatory=$true)]
        [string]$Endpoint,

        [switch]$IncludeConfigDat,
        [switch]$DryRun
    )

    $criticalFiles = @(
        'Arcane.exe',
        'EWSF.EWS',
        'arcane_sdk_dll.dll',
        'arcane-sdk-host.exe',
        'arcane-crash-reporter.exe'
    )
    if ($IncludeConfigDat) {
        $criticalFiles += 'Config.dat'
    }

    Write-Host ""
    Write-Host "Publishing integrity-critical objects explicitly..." -ForegroundColor Green
    foreach ($relativePath in $criticalFiles) {
        $localPath = Join-Path $StagePath $relativePath
        if (-not (Test-Path -LiteralPath $localPath -PathType Leaf)) {
            throw "Integrity-critical staged file is missing: $relativePath"
        }

        $arguments = @(
            's3', 'cp',
            $localPath,
            "s3://$BucketName/client/$relativePath",
            '--endpoint-url', $Endpoint,
            '--cache-control', 'public, max-age=31536000, immutable'
        )
        if ($DryRun) {
            $arguments += '--dryrun'
        }

        & aws @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to publish integrity-critical object client/$relativePath."
        }
    }
}

function Remove-OldB2FileVersions {
    param(
        [Parameter(Mandatory=$true)]
        [string]$BucketName,

        [Parameter(Mandatory=$true)]
        [string]$Endpoint
    )

    Write-Host ""
    Write-Host "Cleaning old B2 object versions..." -ForegroundColor Green

    $deleted = 0
    $cleanupPass = 0
    while ($true) {
        $cleanupPass++
        if ($cleanupPass -gt 10) {
            throw "Old B2 version cleanup did not converge after 10 passes."
        }

        $versionsJson = & aws s3api list-object-versions `
            --bucket $BucketName `
            --endpoint-url $Endpoint `
            --output json
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to list B2 object versions."
        }

        $versions = $versionsJson | ConvertFrom-Json
        $deleteTargets = @()

        foreach ($version in @($versions.Versions | Where-Object { $null -ne $_ -and -not $_.IsLatest })) {
            $target = New-B2DeleteTarget -ObjectVersion $version
            if ($null -ne $target) {
                $deleteTargets += $target
            }
        }

        foreach ($marker in @($versions.DeleteMarkers | Where-Object { $null -ne $_ -and -not $_.IsLatest })) {
            $target = New-B2DeleteTarget -ObjectVersion $marker
            if ($null -ne $target) {
                $deleteTargets += $target
            }
        }

        if ($deleteTargets.Count -eq 0) {
            Write-Host "Deleted old B2 versions: $deleted"
            return
        }

        $tempFiles = @()
        try {
            for ($i = 0; $i -lt $deleteTargets.Count; $i += 1000) {
                $end = [Math]::Min($i + 999, $deleteTargets.Count - 1)
                $batch = @($deleteTargets[$i..$end])
                $deletePayload = [pscustomobject]@{
                    Objects = $batch
                    Quiet = $true
                }

                $tempFile = Join-Path $env:TEMP ("arcane-b2-delete-versions-" + [Guid]::NewGuid().ToString("N") + ".json")
                $tempFiles += $tempFile
                Write-Utf8NoBomFile -Path $tempFile -Content ($deletePayload | ConvertTo-Json -Depth 5 -Compress)
                $deleteFileUri = "file://" + ($tempFile -replace "\\", "/")

                $deleteResultJson = & aws s3api delete-objects `
                    --bucket $BucketName `
                    --endpoint-url $Endpoint `
                    --delete $deleteFileUri `
                    --output json
                if ($LASTEXITCODE -ne 0) {
                    throw "Failed to delete old B2 versions for batch starting at index $i."
                }

                $deleteResult = $deleteResultJson | ConvertFrom-Json
                $deleteErrors = @($deleteResult.Errors | Where-Object { $null -ne $_ })
                if ($deleteErrors.Count -gt 0) {
                    $firstError = $deleteErrors[0]
                    Write-Warning "B2 reported a delete response error; re-listing versions before deciding whether cleanup failed. First error: $($firstError.Key) / $($firstError.VersionId): $($firstError.Code) $($firstError.Message)"
                    break
                }

                $deleted += $batch.Count
                Write-Host "  Deleted old versions this pass: $deleted"
            }
        }
        finally {
            foreach ($tempFile in $tempFiles) {
                Remove-Item -LiteralPath $tempFile -Force -ErrorAction SilentlyContinue
            }
        }
    }
}

function Remove-B2DeleteMarkers {
    param(
        [Parameter(Mandatory=$true)]
        [string]$BucketName,

        [Parameter(Mandatory=$true)]
        [string]$Endpoint
    )

    Write-Host ""
    Write-Host "Cleaning B2 delete markers..." -ForegroundColor Green

    $deleted = 0
    $cleanupPass = 0
    while ($true) {
        $cleanupPass++
        if ($cleanupPass -gt 10) {
            throw "Delete marker cleanup did not converge after 10 passes."
        }

        $versionsJson = & aws s3api list-object-versions `
            --bucket $BucketName `
            --endpoint-url $Endpoint `
            --output json
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to list B2 delete markers."
        }

        $versions = $versionsJson | ConvertFrom-Json
        $deleteTargets = @()
        foreach ($marker in @($versions.DeleteMarkers | Where-Object { $null -ne $_ -and $_.IsLatest })) {
            $target = New-B2DeleteTarget -ObjectVersion $marker
            if ($null -ne $target) {
                $deleteTargets += $target
            }
        }

        if ($deleteTargets.Count -eq 0) {
            Write-Host "Deleted B2 delete markers: $deleted"
            return
        }

        $tempFiles = @()
        try {
            for ($i = 0; $i -lt $deleteTargets.Count; $i += 1000) {
                $end = [Math]::Min($i + 999, $deleteTargets.Count - 1)
                $batch = @($deleteTargets[$i..$end])
                $deletePayload = [pscustomobject]@{
                    Objects = $batch
                    Quiet = $true
                }

                $tempFile = Join-Path $env:TEMP ("arcane-b2-delete-markers-" + [Guid]::NewGuid().ToString("N") + ".json")
                $tempFiles += $tempFile
                Write-Utf8NoBomFile -Path $tempFile -Content ($deletePayload | ConvertTo-Json -Depth 5 -Compress)
                $deleteFileUri = "file://" + ($tempFile -replace "\\", "/")

                $deleteResultJson = & aws s3api delete-objects `
                    --bucket $BucketName `
                    --endpoint-url $Endpoint `
                    --delete $deleteFileUri `
                    --output json
                if ($LASTEXITCODE -ne 0) {
                    throw "Failed to delete B2 delete markers for batch starting at index $i."
                }

                $deleteResult = $deleteResultJson | ConvertFrom-Json
                $deleteErrors = @($deleteResult.Errors | Where-Object { $null -ne $_ })
                if ($deleteErrors.Count -gt 0) {
                    $firstError = $deleteErrors[0]
                    Write-Warning "B2 reported a delete-marker response error; re-listing markers before deciding whether cleanup failed. First error: $($firstError.Key) / $($firstError.VersionId): $($firstError.Code) $($firstError.Message)"
                    break
                }

                $deleted += $batch.Count
                Write-Host "  Deleted B2 delete markers this pass: $deleted"
            }
        }
        finally {
            foreach ($tempFile in $tempFiles) {
                Remove-Item -LiteralPath $tempFile -Force -ErrorAction SilentlyContinue
            }
        }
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
Assert-FullClientManifest -ManifestPath $manifestPath
Assert-ExcludedConfigMatchesB2Origin `
    -ManifestPath $manifestPath `
    -BucketName $BucketName `
    -Endpoint $Endpoint `
    -IncludeConfigDat:$IncludeConfigDat

$stage = New-CleanUploadStage -SourceFolder $GameFolder -IncludeConfigDat:$IncludeConfigDat
Write-Host "Staged clean client payload: $($stage.Path)"
Write-Host "Staged files: $($stage.Linked)"
Write-Host "Excluded local-only/launcher files: $($stage.Excluded)"
if ($IncludeConfigDat) {
    Write-Host "Config.dat upload: included"
} else {
    Write-Host "Config.dat upload: left untouched on CDN"
}
Assert-ManifestFilesAreStaged -ManifestPath $manifestPath -StagePath $stage.Path -IncludeConfigDat:$IncludeConfigDat
Write-Host ""

# Build the sync command
$syncArgs = @(
    "s3", "sync",
    $stage.Path,
    "s3://$BucketName/client/",
    "--endpoint-url", $Endpoint,
    "--delete",
    # Stored as B2 object metadata and echoed back on every download. Cloudflare refuses to
    # edge-cache responses to Authorization-signed requests unless the origin marks them
    # public (RFC 7234), so without this the CDN worker cannot cache game files and every
    # chunk request falls through to B2. Game content is content-addressed via the ?v=
    # launcher param, so an immutable year-long TTL is safe. manifest.json is excluded:
    # Publish-ManifestObjects re-uploads it with no-cache + must-revalidate.
    "--cache-control", "public, max-age=31536000, immutable"
)

if (-not $IncludeConfigDat) {
    $syncArgs += @("--exclude", "Config.dat")
}

# The public installer URL is served by the CDN worker from client/ArcaneSetup.exe,
# but the installer must remain CDN-only and outside manifest-driven game updates.
$syncArgs += @("--exclude", "ArcaneSetup.exe")

# Launcher-owned CDN assets, such as launcher/news, are published separately.
# Preserve them when the game-client sync runs with --delete.
$syncArgs += @("--exclude", "launcher/*")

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

    if ($exitCode -eq 0) {
        Publish-IntegrityCriticalObjects `
            -StagePath $stage.Path `
            -BucketName $BucketName `
            -Endpoint $Endpoint `
            -IncludeConfigDat:$IncludeConfigDat `
            -DryRun:$DryRun

        if (-not $DryRun) {
            Publish-ManifestObjects -ManifestPath $manifestPath -BucketName $BucketName -Endpoint $Endpoint
            Remove-OldB2FileVersions -BucketName $BucketName -Endpoint $Endpoint
            Remove-B2DeleteMarkers -BucketName $BucketName -Endpoint $Endpoint
        }
    }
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
