# Arcane Launcher

A modern game launcher built with WPF and .NET 8 for downloading, updating, and launching game clients with Gameforge-style authentication.

## Features

- **Gameforge Authentication** - NoS0577 authentication via named pipe JSON-RPC emulation
- **Auto-Login** - Secure credential storage with optional auto-login
- **Game Downloads** - Download game files from Backblaze B2 cloud storage
- **Fast Auto-Updates** - Metadata-based planning, resumable full streams, and delta patching without automatic disk-wide hashing
- **Launcher Updates** - Hash-verified self-updates through the external Arcane updater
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
| Auto-Update | External Arcane updater with a legacy Velopack bridge |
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
2. Set `ARCANE_API_BASE_URL` to your backend's HTTPS base URL. Alternatively, place `launcher.config.json` beside `Arcane.App.exe`. The environment variable takes precedence. Login, linked accounts, session heartbeats, and the news API use this address. A base path is supported.
3. During development, place the configuration file in `Launcher.App\launcher.config.json`. Build and publish copy it beside the executable. Replace the example hostname with your deployment's hostname.

   ```json
   { "apiBaseUrl": "https://launcher-api.example.invalid/" }
   ```

4. Run `dotnet run --project Launcher.App\Launcher.App.csproj`. Local development supports loopback HTTP. A build with `-p:Localhost=true` defaults to the local game stack on port 6000.
5. Game files use the existing Cloudflare CDN. Set `ARCANE_CDN_BASE_URL` to override the game download origin. Player preferences remain in `%LOCALAPPDATA%\Arcane\Launcher\settings.json`. Saved passwords are stored in the user's DPAPI-protected `.accounts` file. The launcher imports legacy credential files before retiring them.

## Deployment

```powershell
cd tools

# Generate manifest for game files
.\generate-manifest.ps1 -GameFolder "C:\GameBuild" -Version "1.0.0"

# Upload to Backblaze B2
.\upload-to-b2.ps1 -GameFolder "C:\GameBuild"
```

The manifest and upload scripts exclude local-only artifacts such as launcher binaries, launcher dependency DLLs, `.bak`, `.log*`, `NostaleEU.ini`, debug symbols, and `runtimes/`. Deployment credentials are only needed for upload tooling and should not be shipped with the launcher.

Supply Backblaze upload credentials through `ARCANE_B2_ACCESS_KEY_ID` and `ARCANE_B2_SECRET_ACCESS_KEY` in the publishing environment. For Cloudflare cache purges, `deploy-client.ps1` also reads `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ZONE_ID`.

## Installer

The installer build flow publishes a clean self-contained Windows x64 launcher payload under `artifacts\installer\launcher-publish` and configures the launcher install path to the folder selected by the user during setup. It does not package a copied `C:\Arcane` tree, and users do not need to install the Microsoft .NET Desktop Runtime separately.

```powershell
.\tools\build-installer.ps1
```

Build outputs are written under `artifacts\installer\`. The installer is a base launcher package with the required .NET runtime DLLs included beside `Arcane.App.exe`; the launcher downloads game files from the CDN on first run. The setup script removes stale launcher/runtime sidecars (`Arcane.*.dll*`, `System.*.dll`, `Microsoft.*.dll`, satellite resource folders, `runtimes\`, `coreclr.dll`, and related runtime files) from existing installs before copying the clean self-contained payload. The script requires Inno Setup 6 (`iscc.exe`) to compile the setup package; pass `-InnoSetupCompilerPath` if it is not on `PATH`. Use `-SignToolPath` and `-CertificateThumbprint` to sign `Arcane.App.exe` in the payload and the final installer. Unsigned builds can still show Microsoft Defender SmartScreen as `Unknown publisher`; the legitimate fix is a trusted code-signing certificate and reputation, not packing or hiding the executable. Installer builds skip the Release obfuscation step by default to reduce false positives; pass `-ObfuscateLauncher` only when you explicitly want that tradeoff.

## Portable Launcher

The portable launcher build publishes a framework-dependent .NET 8 Windows x64 single-file launcher: `Arcane.App.exe` only. Users need the Microsoft .NET 8 Desktop Runtime; the installer flow bundles that prerequisite for normal installs.

```powershell
.\tools\publish-portable-launcher.ps1
```

The output zip is written to `artifacts\portable\ArcaneLauncherPortable-win-x64.zip`. Users extract the folder and run `Arcane.App.exe`; the launcher then downloads or updates game files from the CDN. The build is intentionally **not self-contained**, not compressed, and not obfuscated by default. That avoids the high-entropy 100+ MB bundle shape that generic antivirus heuristics often dislike while still removing launcher DLL sidecars from the install folder.

Obfuscation is **off by default** for portable builds because obfuscation, virtualization, encrypted strings, and junk control flow are common false-positive triggers on unsigned launchers. Pass `-ObfuscateLauncher` only when you explicitly want the protection tradeoff.

- `-ObfuscatorExtraArgs "--no-virtualize --no-junk --no-strings"` tunes which passes run. String encryption, control-flow flattening, junk code, and virtualization are the passes most likely to raise AV heuristics, so dialing them back is the main lever for balancing protection against false positives.

This does **not** remove SmartScreen `Unknown publisher` warnings for unsigned builds; the only honest fix for that is a trusted code-signing certificate plus reputation. The launcher runs as the current user; the installer grants the install directory write permissions so routine updates do not require a UAC prompt.

## SmartScreen ("Windows protected your PC")

Microsoft Defender SmartScreen shows the "Windows protected your PC / unrecognized app" dialog when an **unsigned** executable that has no reputation is launched **and** the file carries a *Mark-of-the-Web* (the "downloaded from the internet" flag). There is no legitimate code-level trick that suppresses this for files other people download — anything that hides the binary's origin or fakes a signature is malware behaviour. The legitimate ways to get past it, in order of durability:

1. **Distribute via the installer (recommended, free).** Files written by the installer (`ArcaneSetup.exe`) do **not** receive the Mark-of-the-Web, so the installed `Arcane.App.exe` launches with **no** SmartScreen prompt. Only the downloaded `ArcaneSetup.exe` itself prompts once (and that prompt also disappears once the installer is signed). This is the most reliable free path.
2. **Unblock the portable build.** The portable zip re-stamps the Mark-of-the-Web on every extracted file, so the launcher prompts on each machine until unblocked. The package ships `Unblock-Launcher.cmd`, which clears that flag on the extracted folder only (the scripted equivalent of *file → Properties → Unblock* / *More info → Run anyway*). It does not disable SmartScreen or change any system setting.
3. **Code signing (the only durable fix).** Pass `-SignToolPath` and `-CertificateThumbprint` to either `build-installer.ps1` or `publish-portable-launcher.ps1` to sign the launcher (and, for the installer, `ArcaneSetup.exe`). An **EV** code-signing certificate grants SmartScreen reputation immediately; a standard **OV** certificate or **Azure Trusted Signing** (low monthly cost, chains to a Microsoft-trusted root) accrues reputation as downloads accumulate. For open-source distribution, **SignPath.io** offers free signing. When a signing certificate is supplied, the portable build omits the unblock helper because a signed build does not raise the prompt.

Do **not** work around SmartScreen by disabling it system-wide via Group Policy or the registry — that weakens protection for everything on the machine and does nothing for end users.

## Requirements

- Windows 10/11
- .NET 8 SDK/Desktop Runtime for local development and portable runs; installer-based installs include the runtime files in the payload
- AWS CLI (for uploads only)
- Inno Setup 6 (for installer builds only)

## Delivery Status

### Completed

- Launcher visual design is implemented for the login window, main home screen, and custom settings overlay.
- Authentication is connected to the backend login endpoint and passes launcher-specific device data such as HWID and VM detection.
- Remember me and optional auto-login are implemented with Windows DPAPI-protected local credential storage.
- Game install, update, repair, and launch flows are implemented through the remote manifest and game client launcher integration.
- Normal updates compare the cached manifest and file sizes without reading every installed file. Full downloads use revision-keyed partial files, exact byte counts, and an atomic replace; the explicit Repair action performs the exhaustive SHA-256 integrity sweep.
- The legacy `manifest.json` and `/client/*` CDN layout remain the publishing contract, so older launcher builds continue to install and update normally.
- Latest news is loaded from a static CDN manifest, cached locally, and rendered inside the launcher with thumbnail-based article switching.
- CDN news source files live under `cdn/launcher/news/` and should be uploaded to the same path on the public CDN.
- Launcher settings are persisted locally, including install path, language, theme, minimize-to-tray, and game preferences.
- `Config.dat` integration is implemented for fullscreen mode, graphics mode, resolution, bit depth, sound, and FPS settings.
- Multi-language support, single-instance protection, tray behavior, logout/relogin flow, and external website/social link handling are implemented.

### Not Completed / Requires Follow-Up

- `Forgot password` and `Registration` are present in the login UI but are not wired to any action yet.
- Launcher self-updates use an external helper with resumable, hash-verified packages and rollback; a legacy Velopack feed bridges compatible 1.1.x installations.
- Social links still default to generic platform homepages; the website link points to `https://arcanegn.com`.
- `AutoUpdate` and `ParallelDownloads` are exposed in settings, but runtime behavior does not fully honor those settings yet.
- News content can be displayed and switched, but there is no `read more`, article-open, or `view all news` action yet.
- The repository still contains legacy or unused code paths such as the old `SettingsPage` / `DownloadViewModel` flow that are not part of the current main launcher UX.

### Recommended Next Priorities

- Finish the login-side actions for registration and password recovery.
- Make launcher self-updates respect the saved auto-update preference.
- Standardize product naming and default paths so the launcher ships under one final brand only.
- Either implement real parallel/throttled downloads or remove those settings from the UI until they are truly supported.
- Add direct article actions for news so launcher content can open the full post or website article.

## License

Proprietary - All rights reserved.
