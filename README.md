# MythicTale Launcher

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
Launcher/
├── Core/               # Extensions, converters, utilities
├── Models/             # Data models (GameManifest, Settings, etc.)
├── Services/           # Business logic (Download, Game, Settings)
├── ViewModels/         # MVVM ViewModels
├── Views/Pages/        # WPF Pages
├── Assets/             # Images, icons
└── tools/              # PowerShell scripts for deployment
```

## Quick Start

1. Clone the repository
2. Configure Backblaze B2 credentials in `Services/BackblazeService.cs`
3. Build and run: `dotnet run`

See [SETUP.md](SETUP.md) for detailed configuration instructions.

See [AUTHENTICATION.md](AUTHENTICATION.md) for the authentication flow documentation.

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
