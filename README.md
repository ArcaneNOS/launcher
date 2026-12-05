# Arcane Launcher

Arcane Launcher is a Windows desktop app for installing, updating, and starting the game.

## How it works

- The launcher signs in through your backend and keeps the session alive while you play. If you choose **Remember me**, Windows protects the saved credentials for your user account.
- It compares the installed game with the CDN manifest, downloads missing or changed files, and resumes interrupted downloads. **Repair** checks installed files against their SHA-256 hashes.
- A separate updater verifies launcher update packages, replaces the launcher files, and restarts the app.

## Run and test

Use Windows and the .NET 8 SDK. Run these commands from the repository root with your backend address. Use HTTPS except for local development on loopback.

```powershell
$env:ARCANE_API_BASE_URL = "http://127.0.0.1:6000"
dotnet run --project src/Launcher.App
dotnet test Launcher.sln
```

You can also place `launcher.config.json` beside `Arcane.App.exe`. To include it in a build, place it in `src/Launcher.App/`.

```json
{ "apiBaseUrl": "https://launcher.example.invalid/" }
```

`ARCANE_API_BASE_URL` overrides the file. Set `ARCANE_CDN_BASE_URL` to use a different game download origin.

## Repository

`src/` contains the launcher and updater. Tests are grouped by feature in `tests/`. Build and publish scripts live in `tools/`, and installer and CDN files live in `deploy/`.

Build the Windows installer with `.\tools\build-installer.ps1` (Inno Setup 6) or the portable ZIP with `.\tools\publish-portable-launcher.ps1`.

Proprietary. All rights reserved.
