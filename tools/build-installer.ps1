[CmdletBinding()]
param(
    [string]$ArcaneRoot = "C:\Arcane",
    [string]$Configuration = "Release",
    [string]$Version,
    [string]$InnoSetupCompilerPath,
    [switch]$SkipLauncherBuild,
    [switch]$SkipCompile,
    [switch]$ObfuscateLauncher,
    [string]$SignToolPath,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$artifactRoot = Join-Path $repoRoot "artifacts\installer"
$launcherPublishDir = Join-Path $artifactRoot "launcher-publish"
$updaterPublishDir = Join-Path $artifactRoot "updater-publish"
$payloadDir = Join-Path $artifactRoot "payload"
$outputDir = Join-Path $artifactRoot "output"
$installerScript = Join-Path $repoRoot "deploy\installer\ArcaneInstaller.iss"
$launcherProject = Join-Path $repoRoot "src\Launcher.App\Launcher.App.csproj"
$updaterProject = Join-Path $repoRoot "src\Launcher.Updater\Launcher.Updater.csproj"

[xml]$launcherProjectXml = Get-Content -LiteralPath $launcherProject -Raw
$versionNode = $launcherProjectXml.SelectSingleNode('/Project/PropertyGroup/Version')
$projectVersion = if ($versionNode) { $versionNode.InnerText } else { $null }
if ([string]::IsNullOrWhiteSpace($Version)) { $Version = $projectVersion }
if ([string]::IsNullOrWhiteSpace($Version) -or $Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Launcher version must be a numeric semantic version such as 1.2.0."
}
if ($Version -ne $projectVersion) {
    throw "Requested launcher version $Version does not match Launcher.App project version $projectVersion. Update the project version first."
}
[xml]$updaterProjectXml = Get-Content -LiteralPath $updaterProject -Raw
$updaterVersionNode = $updaterProjectXml.SelectSingleNode('/Project/PropertyGroup/Version')
$updaterVersion = if ($updaterVersionNode) { $updaterVersionNode.InnerText } else { $null }
if ($Version -ne $updaterVersion) {
    throw "Launcher.Updater project version $updaterVersion does not match launcher version $Version."
}

function Resolve-InnoSetupCompiler {
    param([string]$RequestedPath)

    if ($RequestedPath) {
        if (Test-Path -LiteralPath $RequestedPath -PathType Leaf) {
            return (Resolve-Path -LiteralPath $RequestedPath).Path
        }

        throw "Inno Setup compiler not found at: $RequestedPath"
    }

    $command = Get-Command iscc -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    $commonPaths = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )

    foreach ($path in $commonPaths) {
        if ($path -and (Test-Path -LiteralPath $path -PathType Leaf)) {
            return $path
        }
    }

    return $null
}

function Invoke-CodeSign {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not $SignToolPath -or -not $CertificateThumbprint) {
        return
    }

    if (-not (Test-Path -LiteralPath $SignToolPath -PathType Leaf)) {
        throw "signtool.exe not found at: $SignToolPath"
    }

    & $SignToolPath sign /fd SHA256 /tr $TimestampUrl /td SHA256 /sha1 $CertificateThumbprint $Path
    if ($LASTEXITCODE -ne 0) {
        throw "Code signing failed for: $Path"
    }
}

function Write-UnsignedPackageWarning {
    if ($SignToolPath -and $CertificateThumbprint) {
        return
    }

    Write-Warning "No code-signing certificate was supplied. SmartScreen may show 'Unknown publisher' until the installer is signed with a trusted code-signing certificate and gains reputation."
}

function Reset-Directory {
    param([Parameter(Mandatory = $true)][string]$Path)

    $resolvedPath = [System.IO.Path]::GetFullPath($Path)
    if ([System.IO.Path]::GetPathRoot($resolvedPath) -eq $resolvedPath) {
        throw "Refusing to reset a drive root: $resolvedPath"
    }

    if (Test-Path -LiteralPath $resolvedPath) {
        Remove-Item -LiteralPath $resolvedPath -Recurse -Force
    }

    New-Item -ItemType Directory -Path $resolvedPath -Force | Out-Null
}

New-Item -ItemType Directory -Path $artifactRoot, $outputDir -Force | Out-Null

if (-not $SkipLauncherBuild) {
    Reset-Directory -Path $launcherPublishDir
    Reset-Directory -Path $updaterPublishDir
    $publishArgs = @(
        "publish",
        $launcherProject,
        "-c",
        $Configuration,
        "-r",
        "win-x64",
        "--self-contained",
        "true",
        "-o",
        $launcherPublishDir,
        "-v",
        "minimal",
        "-p:SelfContained=true",
        "-p:PublishSingleFile=false",
        "-p:EnableCompressionInSingleFile=false",
        "-p:UseAppHost=true",
        "-p:IncludeNativeLibrariesForSelfExtract=false",
        "-p:PublishTrimmed=false",
        "-p:PublishReadyToRun=false",
        "-p:DebugType=none",
        "-p:DebugSymbols=false"
    )

    if (-not $ObfuscateLauncher) {
        $publishArgs += "-p:SkipObfuscation=true"
        $publishArgs += "-p:SkipIntegrityCheck=true"
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Launcher publish failed."
    }

    $updaterPublishArgs = @(
        "publish",
        $updaterProject,
        "-c",
        $Configuration,
        "-r",
        "win-x64",
        "--self-contained",
        "true",
        "-o",
        $updaterPublishDir,
        "-v",
        "minimal",
        "-p:PublishSingleFile=true",
        "-p:SelfContained=true",
        "-p:PublishTrimmed=true",
        "-p:DebugType=none",
        "-p:DebugSymbols=false"
    )
    & dotnet @updaterPublishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Launcher updater publish failed."
    }

    $updaterPath = Join-Path $updaterPublishDir "Arcane.Updater.exe"
    if (-not (Test-Path -LiteralPath $updaterPath -PathType Leaf)) {
        throw "Published launcher updater was not found: $updaterPath"
    }
    Copy-Item -LiteralPath $updaterPath -Destination $launcherPublishDir -Force
}

if (-not (Test-Path -LiteralPath (Join-Path $launcherPublishDir "Arcane.App.exe") -PathType Leaf)) {
    throw "Published launcher was not found: $(Join-Path $launcherPublishDir "Arcane.App.exe")"
}
if (-not (Test-Path -LiteralPath (Join-Path $launcherPublishDir "Arcane.Updater.exe") -PathType Leaf)) {
    throw "Published launcher updater was not found in the launcher payload."
}

$requiredSelfContainedFiles = @(
    "Arcane.App.dll",
    "Arcane.App.runtimeconfig.json",
    "coreclr.dll",
    "hostfxr.dll",
    "hostpolicy.dll",
    "System.Private.CoreLib.dll",
    "WindowsBase.dll",
    "PresentationFramework.dll"
)

foreach ($requiredFile in $requiredSelfContainedFiles) {
    $requiredPath = Join-Path $launcherPublishDir $requiredFile
    if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
        throw "Self-contained launcher publish is missing required runtime file: $requiredPath"
    }
}

Reset-Directory -Path $payloadDir
Get-ChildItem -LiteralPath $launcherPublishDir -Force | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $payloadDir -Recurse -Force
}

Invoke-CodeSign -Path (Join-Path $payloadDir "Arcane.App.exe")
Invoke-CodeSign -Path (Join-Path $payloadDir "Arcane.Updater.exe")

if ($SkipCompile) {
    Write-Host "Installer payload prepared. Skipping Inno Setup compilation."
    return
}

Reset-Directory -Path $outputDir

$iscc = Resolve-InnoSetupCompiler -RequestedPath $InnoSetupCompilerPath
if (-not $iscc) {
    throw "Inno Setup compiler (iscc.exe) was not found. Install Inno Setup 6 or pass -InnoSetupCompilerPath."
}

& $iscc `
    "/DPayloadDir=$payloadDir" `
    "/DOutputDir=$outputDir" `
    "/DAppVersion=$Version" `
    $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed."
}

$installerPath = Join-Path $outputDir "ArcaneSetup.exe"
Invoke-CodeSign -Path $installerPath
Write-UnsignedPackageWarning
Write-Host "Built installer: $installerPath"
