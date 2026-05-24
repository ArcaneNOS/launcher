[CmdletBinding()]
param(
    [string]$ArcaneRoot = "C:\Arcane",
    [string]$Configuration = "Release",
    [string]$InnoSetupCompilerPath,
    [switch]$SkipLauncherBuild,
    [switch]$SkipRuntimeDownload,
    [switch]$SkipCompile,
    [switch]$ObfuscateLauncher,
    [string]$SignToolPath,
    [string]$CertificateThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

$runtimeVersion = "8.0.27"
$runtimeInstallerName = "windowsdesktop-runtime-8.0.27-win-x64.exe"
$runtimeDownloadUrl = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/8.0.27/windowsdesktop-runtime-8.0.27-win-x64.exe"

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$releaseDir = Join-Path $repoRoot "Launcher.App\bin\$Configuration\net8.0-windows"
$artifactRoot = Join-Path $repoRoot "artifacts\installer"
$payloadDir = Join-Path $artifactRoot "payload"
$redistDir = Join-Path $artifactRoot "redist"
$outputDir = Join-Path $artifactRoot "output"
$installerScript = Join-Path $repoRoot "installer\ArcaneInstaller.iss"
$runtimeInstallerPath = Join-Path $redistDir $runtimeInstallerName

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

New-Item -ItemType Directory -Path $artifactRoot, $redistDir, $outputDir -Force | Out-Null

if (-not $SkipLauncherBuild) {
    $buildArgs = @(
        "build",
        (Join-Path $repoRoot "Launcher.App\Launcher.App.csproj"),
        "-c",
        $Configuration,
        "-v",
        "minimal"
    )

    if (-not $ObfuscateLauncher) {
        $buildArgs += "-p:SkipObfuscation=true"
        $buildArgs += "-p:SkipIntegrityCheck=true"
    }

    & dotnet @buildArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Launcher build failed."
    }

    $resolvedArcaneRoot = (Resolve-Path -LiteralPath $ArcaneRoot).Path
    Get-ChildItem -LiteralPath $releaseDir -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $resolvedArcaneRoot -Recurse -Force
    }
}

& (Join-Path $PSScriptRoot "prepare-installer-payload.ps1") `
    -SourceRoot $ArcaneRoot `
    -OutputDir $payloadDir

if (-not $SkipRuntimeDownload -and -not (Test-Path -LiteralPath $runtimeInstallerPath -PathType Leaf)) {
    Write-Host "Downloading Microsoft .NET Desktop Runtime $runtimeVersion x64..."
    Invoke-WebRequest -Uri $runtimeDownloadUrl -OutFile $runtimeInstallerPath
}

if (-not (Test-Path -LiteralPath $runtimeInstallerPath -PathType Leaf)) {
    throw "Missing runtime prerequisite: $runtimeInstallerPath"
}

Invoke-CodeSign -Path (Join-Path $payloadDir "Arcane.App.exe")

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
    "/DRedistDir=$redistDir" `
    "/DOutputDir=$outputDir" `
    $installerScript
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed."
}

$installerPath = Join-Path $outputDir "ArcaneSetup.exe"
Invoke-CodeSign -Path $installerPath
Write-UnsignedPackageWarning
Write-Host "Built installer: $installerPath"
