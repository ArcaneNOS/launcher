function New-ClientFileExclusionContext {
    param(
        [Parameter(Mandatory=$true)]
        [string]$GameFolder
    )

    $dependencyFiles = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $nostaleDataArchives = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $depsFiles = Get-ChildItem -LiteralPath $GameFolder -Filter "*.deps.json" -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^(Arcane|Launcher)\.' }

    $nostaleDataPath = Join-Path $GameFolder "NostaleData"
    if (Test-Path -LiteralPath $nostaleDataPath -PathType Container) {
        foreach ($archive in Get-ChildItem -LiteralPath $nostaleDataPath -Filter "*.NOS" -File -ErrorAction SilentlyContinue) {
            [void]$nostaleDataArchives.Add($archive.Name)
        }
    }

    foreach ($depsFile in $depsFiles) {
        try {
            $deps = Get-Content -LiteralPath $depsFile.FullName -Raw | ConvertFrom-Json
        } catch {
            Write-Host "  Warning: could not read launcher deps file $($depsFile.Name): $($_.Exception.Message)" -ForegroundColor Yellow
            continue
        }

        if ($null -eq $deps.targets) {
            continue
        }

        foreach ($target in $deps.targets.PSObject.Properties.Value) {
            foreach ($library in $target.PSObject.Properties.Value) {
                foreach ($assetGroupName in @("runtime", "native")) {
                    $assetGroup = $library.$assetGroupName
                    if ($null -eq $assetGroup) {
                        continue
                    }

                    foreach ($asset in $assetGroup.PSObject.Properties.Name) {
                        $fileName = [System.IO.Path]::GetFileName($asset.Replace('/', '\'))
                        if ($fileName -match '(?i)\.(dll|exe)$') {
                            [void]$dependencyFiles.Add($fileName)
                        }
                    }
                }
            }
        }
    }

    [pscustomobject]@{
        LauncherDependencyFiles = $dependencyFiles
        NostaleDataArchives = $nostaleDataArchives
    }
}

function Test-ExcludedClientFile {
    param(
        [Parameter(Mandatory=$true)]
        [System.IO.FileInfo]$File,

        [Parameter(Mandatory=$true)]
        [string]$RelativePath,

        [Parameter(Mandatory=$true)]
        $Context,

        [bool]$ExcludeManifest = $true
    )

    $name = $File.Name
    $relative = $RelativePath.Replace('\', '/')

    if ($relative -match '(?i)(^|/)\.git($|/)') { return $true }
    if ($relative -match '(?i)^\.git(ignore|attributes)$') { return $true }
    if ($relative -match '(?i)(^|/)\.(github|idea|claude|worktrees)($|/)') { return $true }
    if ($name -match '(?i)\.chunks-[^.]+\.tmp$') { return $true }
    if ($name -match '(?i)\.arcane-[0-9a-f]+\.part$') { return $true }
    if ($name -match '(?i)^ArcaneSetup\.exe$') { return $true }
    if ($name -match '(?i)^unins\d{3}\.(dat|exe)$') { return $true }
    if ($relative -match '(?i)^(dat|lang|maps)/') { return $true }
    if ($relative -match '(?i)^manifests($|/)') { return $true }
    if ($relative -notmatch '/' -and $name -match '(?i)\.NOS$' -and $name -notmatch '(?i)^NSipData\.NOS$' -and $Context.NostaleDataArchives.Contains($name)) { return $true }
    if ($ExcludeManifest -and $relative -ieq "manifest.json") { return $true }
    if ($ExcludeManifest -and $relative -ieq "Config.dat") { return $true }
    if ($relative -ieq "NostaleEU.ini") { return $true }
    if ($relative -match '(?i)^runtimes/') { return $true }
    if ($relative -match '(?i)^CrashDumps/') { return $true }
    if ($name -match '(?i)\.dmp$') { return $true }
    if ($name -match '(?i)_nofammissions\.exe$') { return $true }
    if ($name -match '(?i)\.bak($|[._-])') { return $true }
    if ($name -match '(?i)\.before($|[._-])') { return $true }
    if ($name -match '(?i)\.log($|[._-])') { return $true }
    if ($name -match '(?i)\.prev($|[._-]|\d)') { return $true }
    if ($name -match '(?i)\.lnk$') { return $true }
    if ($name -match '(?i)^Unblock-Launcher\.cmd$') { return $true }
    if ($name -match '(?i)\.pdb$') { return $true }
    if ($name -match '(?i)\.resources\.dll$') { return $true }
    if ($name -match '(?i)^Launcher\.') { return $true }
    if ($name -match '(?i)^Arcane\.(App|Application|Domain|Infrastructure|Presentation)(\.|$)') { return $true }
    if ($name -match '(?i)^Arcane\.Updater\.exe$') { return $true }
    if ($name -match '(?i)^ArcaneLauncher') { return $true }
    if ($name -match '(?i)^NostaleLauncher\.exe$') { return $true }

    if ($Context.LauncherDependencyFiles.Contains($name)) { return $true }

    if ($name -match '(?i)^AWSSDK\.') { return $true }
    if ($name -match '(?i)^CommunityToolkit\.Mvvm\.dll$') { return $true }
    if ($name -match '(?i)^Microsoft\.Extensions\.') { return $true }
    if ($name -match '(?i)^NuGet\.Versioning\.dll$') { return $true }
    if ($name -match '(?i)^Velopack\.dll$') { return $true }
    if ($name -match '(?i)^Wpf\.Ui') { return $true }

    if ($name -match '(?i)^Accessibility\.dll$') { return $true }
    if ($name -match '(?i)^(clretwrc|clrgc|clrjit|coreclr|hostfxr|hostpolicy|mscordaccore.*|mscordbi|mscorlib|mscorrc|msquic|netstandard)\.dll$') { return $true }
    if ($name -match '(?i)^createdump\.exe$') { return $true }
    if ($name -match '(?i)^(D3DCompiler_47|PenImc|PresentationNative|vcruntime140|wpfgfx)_cor3\.dll$') { return $true }
    if ($name -match '(?i)^DirectWriteForwarder\.dll$') { return $true }
    if ($name -match '(?i)^Microsoft\.(CSharp|VisualBasic|Win32)\.') { return $true }
    if ($name -match '(?i)^Presentation') { return $true }
    if ($name -match '(?i)^ReachFramework\.dll$') { return $true }
    if ($name -match '(?i)^System\.') { return $true }
    if ($name -match '(?i)^UIAutomation') { return $true }
    if ($name -match '(?i)^Windows(Base|FormsIntegration)\.dll$') { return $true }

    return $false
}
