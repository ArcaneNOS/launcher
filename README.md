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
Launcher.App/             # WPF application entry point, windows, pages, and resources
Launcher.Presentation/    # MVVM view models and UI-facing abstractions
Launcher.Application/     # Use cases and application service contracts
Launcher.Domain/          # Core product constants, settings, game, and manifest models
Launcher.Infrastructure/  # Auth, storage, updates, localization, settings, and system adapters
Launcher.Tests/           # Automated tests
images/                   # Launcher artwork and static image assets
tools/                    # PowerShell scripts for manifest generation and deployment
```

## Quick Start

1. Clone the repository.
2. Configure service endpoints and storage constants in the relevant `Launcher.Infrastructure` adapters.
3. Configure local launcher settings as needed under `%LOCALAPPDATA%\Arcane\Launcher\settings.json`.
4. Build and run: `dotnet run --project Launcher.App\Launcher.App.csproj`

## Deployment

```powershell
cd tools

# Generate manifest for game files
.\generate-manifest.ps1 -GameFolder "C:\GameBuild" -Version "1.0.0"

# Upload to Backblaze B2
.\upload-to-b2.ps1 -GameFolder "C:\GameBuild"
```

## Requirements

- Windows 10/11
- .NET 8 Runtime
- AWS CLI (for uploads only)

## License

Proprietary - All rights reserved.
