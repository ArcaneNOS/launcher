# Arcane Launcher

A modern game launcher built with WPF and .NET 8 for downloading, updating, and launching game clients with Gameforge-style authentication.

## Features

- **Gameforge Authentication** - NoS0577 authentication via named pipe JSON-RPC emulation
- **Auto-Login** - Secure credential storage with optional auto-login
- **Game Downloads** - Download game files from Backblaze B2 cloud storage
- **Auto-Updates** - Automatic game patching with SHA256 integrity verification
- **Launcher Updates** - Self-updating launcher via Velopack
- **Modern UI** - Fluent Design with WPF-UI
- **Multi-language** - i18n support (EN, FR, DE, ES, and more)
- **Themes** - Light/Dark/System theme support

## Tech Stack

| Component | Technology |
|-----------|------------|
| Framework | .NET 8, WPF |
| UI | WPF-UI (Fluent Design) |
| MVVM | CommunityToolkit.Mvvm |
| Cloud Storage | Backblaze B2 (AWS S3-compatible) |
| Auto-Update | Velopack |
| DI | Microsoft.Extensions.DependencyInjection |
| Authentication | JWT + Named Pipe JSON-RPC |

## Project Structure

```
Launcher.App/             # WPF application entry point, windows, pages, and image resources
Launcher.Presentation/    # MVVM view models and UI-facing abstractions
Launcher.Application/     # Use cases and application service contracts
Launcher.Domain/          # Core product constants, settings, game, and manifest models
Launcher.Infrastructure/  # Auth, storage, updates, localization, settings, and system adapters
Launcher.Tests/           # Automated tests
tools/                    # PowerShell scripts for manifest generation and deployment
installer/                # Inno Setup script for the end-user installer
```

## Quick Start

1. Clone the repository.
2. The launcher downloads game files through the Cloudflare CDN at `https://cdn.arcanegn.com`.
   No Backblaze keys are required in the launcher runtime. Set `ARCANE_CDN_BASE_URL` only if you need to override the CDN base URL for testing.
3. Configure local launcher settings as needed under `%LOCALAPPDATA%\Arcane\Launcher\settings.json`.
4. Build and run: `dotnet run --project Launcher.App\Launcher.App.csproj`
5. Configure production API endpoints and social links before shipping.

## Deployment

```powershell
cd tools

# Generate manifest for game files
.\generate-manifest.ps1 -GameFolder "C:\GameBuild" -Version "1.0.0"

# Upload to Backblaze B2
.\upload-to-b2.ps1 -GameFolder "C:\GameBuild"
```

The manifest and upload scripts exclude local-only artifacts such as launcher binaries, launcher dependency DLLs, `.bak`, `.log*`, `NostaleEU.ini`, debug symbols, and `runtimes/`. Deployment credentials are only needed for upload tooling and should not be shipped with the launcher.

## Installer

The installer build flow packages a cleaned copy of `C:\Arcane`, bundles the Microsoft .NET 8 Desktop Runtime x64 prerequisite, and configures the launcher install path to the folder selected by the user during setup.

```powershell
.\tools\build-installer.ps1
```

Build outputs are written under `artifacts\installer\`. Because the full game payload is larger than the Windows single-setup executable limit, the compiler emits `ArcaneSetup.exe` plus `.bin` payload parts that must stay beside it. The script requires Inno Setup 6 (`iscc.exe`) to compile the setup package; pass `-InnoSetupCompilerPath` if it is not on `PATH`. Use `-SignToolPath` and `-CertificateThumbprint` to sign `Arcane.App.exe` in the payload and the final installer. Unsigned builds can still show Microsoft Defender SmartScreen as `Unknown publisher`; the legitimate fix is a trusted code-signing certificate and reputation, not packing or hiding the executable. Installer builds skip the Release obfuscation step by default to reduce false positives; pass `-ObfuscateLauncher` only when you explicitly want that tradeoff.

## Portable Launcher

The portable launcher build publishes `Arcane.App.exe` as a self-contained .NET 8 Windows x64 app, so users do not need to install the .NET Desktop Runtime separately.

```powershell
.\tools\publish-portable-launcher.ps1
```

The output zip is written to `artifacts\portable\ArcaneLauncherPortable-win-x64.zip`. Users extract it and run `Arcane.App.exe`; the launcher then downloads or updates game files from the CDN. Portable builds are intentionally published as uncompressed single-file bundles to avoid packed-executable false positives where possible. This does not remove SmartScreen `Unknown publisher` warnings for unsigned builds, but it avoids an installer. The launcher intentionally requests administrator rights, so users will see a UAC prompt.

## Requirements

- Windows 10/11
- .NET 8 Desktop Runtime for framework-dependent local runs; portable published builds include the required runtime
- AWS CLI (for uploads only)
- Inno Setup 6 (for installer builds only)

## Delivery Status

### Completed

- Launcher visual design is implemented for the login window, main home screen, and custom settings overlay.
- Authentication is connected to the backend login endpoint and passes launcher-specific device data such as HWID and VM detection.
- Remember me and optional auto-login are implemented with Windows DPAPI-protected local credential storage.
- Game install, update, repair, and launch flows are implemented through the remote manifest and game client launcher integration.
- Downloaded files are integrity-checked after transfer, and local manifest state is cached for faster startup.
- Latest news is connected to an API endpoint and rendered inside the launcher with thumbnail-based article switching.
- Launcher settings are persisted locally, including install path, language, theme, minimize-to-tray, and game preferences.
- `Config.dat` integration is implemented for fullscreen mode, graphics mode, resolution, bit depth, sound, and FPS settings.
- Multi-language support, single-instance protection, tray behavior, logout/relogin flow, and external website/social link handling are implemented.

### Not Completed / Requires Follow-Up

- `Forgot password` and `Registration` are present in the login UI but are not wired to any action yet.
- Launcher self-update service exists, but there is no completed user-facing flow to download and apply launcher updates.
- Social links still default to generic platform homepages; the website link points to `https://arcanegn.com`.
- Default backend endpoints still point to localhost values until production configuration is supplied.
- Backblaze B2 credentials must be supplied through environment or CI secrets and are no longer intended to live in source.
- `AutoUpdate` and `ParallelDownloads` are exposed in settings, but runtime behavior does not fully honor those settings yet.
- News content can be displayed and switched, but there is no `read more`, article-open, or `view all news` action yet.
- The repository still contains legacy or unused code paths such as the old `SettingsPage` / `DownloadViewModel` flow that are not part of the current main launcher UX.

### Recommended Next Priorities

- Move storage credentials, production endpoints, and social URLs out of source code and into secure deployment configuration.
- Finish the login-side actions for registration and password recovery.
- Complete the launcher self-update UX and make it respect the saved auto-update preference.
- Standardize product naming and default paths so the launcher ships under one final brand only.
- Either implement real parallel/throttled downloads or remove those settings from the UI until they are truly supported.
- Add direct article actions for news so launcher content can open the full post or website article.

## License

Proprietary - All rights reserved.
