<#
.SYNOPSIS
    Publish changed client files to Backblaze B2 and purge Cloudflare.

.DESCRIPTION
    Uploads only the files you name, then patches and uploads the manifest.

    This script deliberately does NOT use `aws s3 sync`. The bucket holds a
    770-file client under client/NostaleData/...; syncing from any local folder
    produced a plan to delete 788 objects, because no folder on this machine
    mirrors the bucket. Targeted uploads cannot delete anything.

    Steps:
      1. Preflight   the CDN must answer 200. While the Cloudflare Worker held
                     a stale B2 key it answered 403 InvalidAccessKeyId, and
                     publishing onto that means shipping undownloadable files.
      2. Manifest    fetch the LIVE manifest and patch just the changed entries
                     (size, sha256, 1 MiB chunk hashes). Never regenerated from
                     a folder - that is what loses the other 700 files.
      3. Upload      aws s3 cp per file, then the manifest last, so clients
                     never see a manifest pointing at bytes that are not there.
      4. Purge       purge the changed URLs plus manifest.json, then verify by
                     HEADing each uploaded file until the edge reports the new
                     byte count. A successful purge response only means
                     Cloudflare accepted the request, not that anything was
                     evicted, and a per-URL purge cannot reach entries the
                     Worker cached under its own key - so if the files are still
                     stale this escalates to purge_everything by itself.

                     Checking manifest.json is not enough: it is served BYPASS
                     and flips instantly, while the payload files are cached
                     immutable for a year. Verifying the manifest alone once
                     reported success while the archives stayed 36 hours stale,
                     leaving the manifest advertising hashes the edge could not
                     serve.

    Credentials are read from environment variables only; this script never
    prompts for or stores them:

        $env:ARCANE_B2_ENDPOINT_URL      = "https://s3.<cluster>.backblazeb2.com"
        $env:ARCANE_B2_BUCKET_NAME       = "<bucket>"
        $env:ARCANE_B2_ACCESS_KEY_ID     = "<keyId>"
        $env:ARCANE_B2_SECRET_ACCESS_KEY = "<applicationKey>"
        $env:CLOUDFLARE_API_TOKEN        = "<token>"   # optional; purge skipped without it
        $env:CLOUDFLARE_ZONE_ID          = "<zone ID>" # required when purging

.PARAMETER Upload
    Files to publish, as RemotePath=LocalFile. RemotePath is relative to
    client/ in the bucket and must match the manifest exactly.

.PARAMETER Yes
    Skip the confirmation prompt.

.PARAMETER SkipPurge
    Upload without purging. manifest.json is served immutable/max-age=1y, so
    clients stay on the old build until it is purged.

.EXAMPLE
    .\deploy-client.ps1 -Upload `
        "NostaleData/NSgtdData.NOS=C:\Users\hugom\Documents\client-files\NSgtdData.NOS", `
        "NostaleData/NSlangData_UK.NOS=C:\Users\hugom\Documents\client-files\NSlangData_UK.NOS"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string[]]$Upload,
    [switch]$Yes,
    [switch]$SkipPurge
)

$ErrorActionPreference = "Stop"

$CdnBase = "https://cdn.arcanegn.com/client"
$ZoneId = $env:CLOUDFLARE_ZONE_ID
$PatchScript = Join-Path $PSScriptRoot "patch-manifest.py"
$ManifestOut = Join-Path $env:TEMP "arcane-manifest-$(Get-Date -Format yyyyMMddHHmmss).json"

function Write-Step([int]$N, [string]$Text) {
    Write-Host ""
    Write-Host "[$N/4] $Text" -ForegroundColor Cyan
}

function Fail([string]$Message) {
    Write-Host ""
    Write-Host "FAILED: $Message" -ForegroundColor Red
    exit 1
}

function Invoke-Purge {
    <#
        Purge by URL, or the whole zone with -Everything. Note that a successful
        response only means Cloudflare accepted the request - it is not proof
        anything was evicted. Callers must verify against the edge.
    #>
    param([string[]]$Urls, [switch]$Everything)

    $body = if ($Everything) { '{"purge_everything":true}' }
            else { @{ files = $Urls } | ConvertTo-Json -Compress }

    $result = Invoke-RestMethod -Method Post `
        -Uri "https://api.cloudflare.com/client/v4/zones/$ZoneId/purge_cache" `
        -Headers @{ Authorization = "Bearer $($env:CLOUDFLARE_API_TOKEN)" } `
        -ContentType "application/json" -Body $body
    if (-not $result.success) { Fail ("Purge rejected: " + ($result.errors | ConvertTo-Json -Compress)) }
}

function Get-EdgeSize([string]$Uri) {
    # HEAD only: a full GET of an 18 MB archive is slow enough to trip timeouts,
    # which is how a genuinely stale file once got reported as "unreachable".
    try {
        $response = Invoke-WebRequest -Uri $Uri -Method Head -UseBasicParsing -TimeoutSec 30
        return [int64]$response.Headers['Content-Length']
    }
    catch { return -1 }
}

function Wait-ForEdge {
    <# Poll until every file serves its expected byte count. Returns the stale ones. #>
    param([hashtable]$Expected, [int]$Attempts = 6)

    $stale = @()
    foreach ($attempt in 1..$Attempts) {
        Start-Sleep -Seconds 5
        $stale = @()
        foreach ($remote in $Expected.Keys) {
            $size = Get-EdgeSize "$CdnBase/$remote"
            if ($size -ne $Expected[$remote]) {
                $stale += $remote
                Write-Host ("      attempt {0}: {1} serves {2}, expected {3}" -f `
                    $attempt, $remote, $(if ($size -lt 0) { "no response" } else { $size }), $Expected[$remote])
            }
        }
        if ($stale.Count -eq 0) {
            Write-Host "      all $($Expected.Count) file(s) serving the new bytes" -ForegroundColor Green
            return @()
        }
    }
    return $stale
}

function Get-RemoteJson([string]$Uri) {
    # Download to a file and decode the bytes ourselves. Reading .Content
    # directly depends on the response's content type in two ways that have both
    # already broken this script: Invoke-RestMethod leaves octet-stream
    # unparsed, and Invoke-WebRequest hands back a byte[] for octet-stream but a
    # pre-decoded string for json - decoded with an encoding that turns the
    # UTF-8 BOM into a literal "i>>?" that ConvertFrom-Json then rejects.
    # Going via disk makes this independent of whatever the CDN advertises.
    $temporary = [System.IO.Path]::GetTempFileName()
    try {
        Invoke-WebRequest -Uri $Uri -UseBasicParsing -TimeoutSec 120 -OutFile $temporary
        $bytes = [System.IO.File]::ReadAllBytes($temporary)
        $start = if ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF) { 3 } else { 0 }
        $text = [System.Text.Encoding]::UTF8.GetString($bytes, $start, $bytes.Length - $start)
        return $text | ConvertFrom-Json
    }
    finally {
        Remove-Item -LiteralPath $temporary -Force -ErrorAction SilentlyContinue
    }
}

try {
    if (-not (Get-Command aws -ErrorAction SilentlyContinue)) {
        Fail "AWS CLI is not installed. Install it with: winget install Amazon.AWSCLI"
    }
    if (-not (Get-Command python -ErrorAction SilentlyContinue)) { Fail "python is not on PATH." }
    if (-not (Test-Path -LiteralPath $PatchScript)) { Fail "patch-manifest.py not found next to this script." }

    $missing = @("ARCANE_B2_ENDPOINT_URL", "ARCANE_B2_BUCKET_NAME",
                 "ARCANE_B2_ACCESS_KEY_ID", "ARCANE_B2_SECRET_ACCESS_KEY") |
               Where-Object { [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($_)) }
    if ($missing) { Fail ("Missing environment variables: " + ($missing -join ", ")) }
    if (-not $SkipPurge -and $env:CLOUDFLARE_API_TOKEN -and $ZoneId -notmatch '^[0-9a-fA-F]{32}$') {
        Fail "Set CLOUDFLARE_ZONE_ID to the 32-character zone ID before requesting a cache purge."
    }

    $pairs = @{}
    foreach ($item in $Upload) {
        $split = $item.IndexOf("=")
        if ($split -lt 1) { Fail "Malformed -Upload entry (expected RemotePath=LocalFile): $item" }
        $remote = $item.Substring(0, $split)
        $local = $item.Substring($split + 1)
        if (-not (Test-Path -LiteralPath $local)) { Fail "Local file not found: $local" }
        $pairs[$remote] = (Resolve-Path -LiteralPath $local).Path
    }

    $bucket = $env:ARCANE_B2_BUCKET_NAME
    $endpoint = $env:ARCANE_B2_ENDPOINT_URL

    # --- 1. preflight -------------------------------------------------------
    Write-Step 1 "Preflight"
    try {
        $live = Get-RemoteJson "$CdnBase/manifest.json"
        if (-not $live.files) { Fail "Fetched manifest.json but it has no 'files' array - refusing to continue." }
        Write-Host "      CDN OK, serving version $($live.version) ($(@($live.files).Count) files)" -ForegroundColor Green
    }
    catch {
        $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
        if ($code -eq 403) {
            Fail ("CDN returns 403 - the Cloudflare Worker fronting B2 is rejecting requests.`n" +
                  "Check its B2 key binding under Workers & Pages > Settings > Variables and Secrets, then rerun.")
        }
        Fail "CDN preflight failed: $($_.Exception.Message)"
    }

    $livePaths = [System.Collections.Generic.HashSet[string]]::new(
        [string[]]@($live.files | ForEach-Object { $_.path }), [System.StringComparer]::OrdinalIgnoreCase)
    foreach ($remote in $pairs.Keys) {
        if (-not $livePaths.Contains($remote)) {
            Fail ("'$remote' is not in the live manifest ($($livePaths.Count) paths). " +
                  "Check the prefix - the archives live under NostaleData/.")
        }
    }
    Write-Host "      all $($pairs.Count) target path(s) found in the manifest" -ForegroundColor Green

    # --- 2. manifest --------------------------------------------------------
    Write-Step 2 "Patching the live manifest"
    $patchArgs = @($PatchScript, "--out", $ManifestOut, "--patch-notes", "Client update")
    foreach ($remote in $pairs.Keys) { $patchArgs += "$remote=$($pairs[$remote])" }
    & python @patchArgs
    if ($LASTEXITCODE -ne 0) { Fail "patch-manifest.py failed." }

    $patched = (Get-Content -LiteralPath $ManifestOut -Raw).TrimStart([char]0xFEFF) | ConvertFrom-Json
    if (@($patched.files).Count -ne @($live.files).Count) {
        Fail "Patched manifest has $(@($patched.files).Count) files, live has $(@($live.files).Count). Refusing to publish."
    }

    # --- 3. upload ----------------------------------------------------------
    Write-Host ""
    Write-Host "About to upload:" -ForegroundColor Yellow
    foreach ($remote in $pairs.Keys) {
        Write-Host ("  {0,-34} {1,12:N0} bytes" -f $remote, (Get-Item $pairs[$remote]).Length)
    }
    Write-Host ("  {0,-34} {1,12:N0} bytes" -f "manifest.json", (Get-Item $ManifestOut).Length)
    Write-Host "  target: s3://$bucket/client/" -ForegroundColor Yellow

    if (-not $Yes) {
        if ((Read-Host "Proceed? (y/n)") -ne "y") { Write-Host "Stopped."; exit 0 }
    }

    $env:AWS_ACCESS_KEY_ID = $env:ARCANE_B2_ACCESS_KEY_ID
    $env:AWS_SECRET_ACCESS_KEY = $env:ARCANE_B2_SECRET_ACCESS_KEY
    if (-not $env:AWS_DEFAULT_REGION) { $env:AWS_DEFAULT_REGION = "us-east-1" }  # ignored by B2, required by the CLI

    Write-Step 3 "Uploading"
    foreach ($remote in $pairs.Keys) {
        Write-Host "      $remote"
        & aws s3 cp $pairs[$remote] "s3://$bucket/client/$remote" --endpoint-url $endpoint
        if ($LASTEXITCODE -ne 0) { Fail "Upload failed for $remote." }
    }
    # Manifest last: never advertise bytes that are not in the bucket yet.
    Write-Host "      manifest.json"
    & aws s3 cp $ManifestOut "s3://$bucket/client/manifest.json" --endpoint-url $endpoint --content-type "application/json"
    if ($LASTEXITCODE -ne 0) { Fail "Manifest upload failed." }
    Write-Host "      done" -ForegroundColor Green

    # --- 4. purge -----------------------------------------------------------
    Write-Step 4 "Cloudflare purge"
    if ($SkipPurge) {
        Write-Host "      skipped (-SkipPurge). Clients stay on the old build until manifest.json is purged." -ForegroundColor Yellow
        exit 0
    }
    if ([string]::IsNullOrWhiteSpace($env:CLOUDFLARE_API_TOKEN)) {
        Write-Host "      CLOUDFLARE_API_TOKEN not set, purge skipped." -ForegroundColor Yellow
        Write-Host "      Clients stay on the old build until manifest.json is purged." -ForegroundColor Yellow
        exit 0
    }

    $urls = @("$CdnBase/manifest.json") + @($pairs.Keys | ForEach-Object { "$CdnBase/$_" })
    Invoke-Purge -Urls $urls
    Write-Host "      purge accepted for $($urls.Count) URL(s)" -ForegroundColor Green

    # Expected sizes for the payload files. manifest.json is served BYPASS and
    # updates instantly, so it proves nothing - the payload files are what get
    # cached immutable for a year, and they are what must be checked.
    $expected = @{}
    foreach ($remote in $pairs.Keys) { $expected[$remote] = (Get-Item $pairs[$remote]).Length }

    Write-Host "      verifying the edge actually serves the new bytes" -ForegroundColor Cyan
    $stale = Wait-ForEdge -Expected $expected -Attempts 6

    if ($stale.Count -gt 0) {
        # A per-URL purge cannot evict entries the Worker stored under its own
        # cache key (X-Arcane-Cache), and these files are immutable/max-age=1y,
        # so they would never expire on their own. Escalate.
        Write-Host ""
        Write-Host "      still stale after the targeted purge: $($stale -join ', ')" -ForegroundColor Yellow
        Write-Host "      escalating to purge_everything (the Worker caches under its own key)" -ForegroundColor Yellow
        Invoke-Purge -Everything
        Start-Sleep -Seconds 5
        $stale = Wait-ForEdge -Expected $expected -Attempts 6
    }

    $served = try { (Get-RemoteJson "$CdnBase/manifest.json").version } catch { "unreachable" }

    Write-Host ""
    if ($stale.Count -eq 0 -and $served -eq $patched.version) {
        Write-Host "Deployed and verified. CDN serves manifest $($patched.version) and the new bytes." -ForegroundColor Green
    }
    elseif ($stale.Count -eq 0) {
        Write-Host "Payload files verified, but manifest.json reads '$served' (expected $($patched.version))." -ForegroundColor Yellow
    }
    else {
        Fail ("The CDN still serves stale bytes for: $($stale -join ', ')`n" +
              "The manifest advertises new hashes while the edge returns old files, so client updates will`n" +
              "fail their hash check. Purge everything from the dashboard (Caching > Configuration), then rerun`n" +
              "this script - the uploads are already in the bucket, so it will be a no-op apart from verifying.")
    }
}
finally {
    $env:AWS_ACCESS_KEY_ID = $null
    $env:AWS_SECRET_ACCESS_KEY = $null
}
