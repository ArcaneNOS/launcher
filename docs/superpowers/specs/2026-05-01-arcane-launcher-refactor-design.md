# Arcane Launcher Full C# Restructure Design

## Goal

Refactor the current launcher into a multi-project C# solution while preserving the current WPF visual design and replacing every tracked MythicTale brand reference with Arcane.

The visual design is not part of this refactor. The existing window sizes, XAML layout, image assets, control placement, screen flow, and user-facing launcher appearance must remain visually equivalent to the current launcher.

## Current Context

The project is currently a single tracked WPF executable project, `Launcher`, inside `Launcher.sln`. It targets .NET 8 Windows, uses WPF and WPF-UI, CommunityToolkit.Mvvm, Microsoft dependency injection, Velopack, AWS S3-compatible Backblaze access, and Windows DPAPI credential storage.

Important existing responsibilities:

- `Launcher/App.xaml.cs` builds the dependency injection container and controls startup.
- `Launcher/Program.cs` initializes Velopack, high DPI behavior, and the single-instance mutex.
- `Launcher/MainWindow.xaml` and `Launcher/MainWindow.xaml.cs` contain the main launcher chrome, account menu, tray integration, settings overlay, localization updates, and settings save/load coordination.
- `Launcher/Views/Windows/LoginWindow.xaml` and `.xaml.cs` contain the login screen and password box bridge.
- `Launcher/Views/Pages/HomePage.xaml` and `.xaml.cs` contain the home/news/play screen and social link click handlers.
- `Launcher/ViewModels` contains MVVM state, commands, and several business workflows.
- `Launcher/Services` contains authentication, download, game install/update/launch, settings, localization, news, launcher update, Backblaze, heartbeat, HWID, Config.dat, and Gameforge named-pipe emulation logic.
- `Launcher/Models` contains state and data transfer models.

The current tracked solution has no tracked test project. `dotnet build Launcher.sln` succeeds at the reverted `feat: add i18N` commit.

## Selected Approach

Use a full C# solution restructure while preserving WPF for the executable UI.

The refactor should produce these projects:

- `Launcher.App`: WPF executable, XAML windows/pages, image resources, startup, tray integration, WPF-specific controls, and DI composition.
- `Launcher.Presentation`: view models, UI state, localization binding helpers, and UI-facing abstractions for dialogs, navigation, social links, and window coordination.
- `Launcher.Application`: use cases for login, logout, initialization, game status checks, install, update, repair, launch, settings save/load, localization selection, and launcher update checks.
- `Launcher.Domain`: pure models, enums, value objects, settings contracts, manifest structures, game state rules, supported language definitions, and result types.
- `Launcher.Infrastructure`: file system, HTTP auth/news clients, Backblaze cloud storage, Velopack update integration, DPAPI credential storage, localization JSON loading, Config.dat persistence, process launching, HWID detection, heartbeat, and Gameforge emulator.
- `Launcher.Tests`: unit tests for domain, application, and infrastructure behavior that can run without opening WPF windows.

## Branding Requirement

Every tracked reference to `MythicTale` must be replaced with `Arcane`.

This includes:

- app title defaults
- README and project documentation
- settings folder names
- credential storage folder names
- default install paths
- comments and user-facing strings
- configuration examples
- project or namespace references if any are added during the restructure

Existing user data must still be migrated. For compatibility, infrastructure may contain explicitly named legacy migration constants for the old `%LOCALAPPDATA%\MythicTale\Launcher` location. Those constants must be private implementation details and must not leak into user-facing UI, docs, or new settings.

## Visual Parity Requirement

The WPF design must remain visually equivalent to the current launcher.

Preserve:

- current login and main launcher window dimensions and resize behavior
- current WPF screens and flow
- current image assets and resource paths unless moving them is required by project structure
- current account dropdown, settings overlay, news area, social buttons, download/progress display, and play button appearance
- current localization behavior from the user's point of view

Allowed changes:

- move XAML files from `Launcher` to `Launcher.App`
- split reusable WPF styles/resources from very large XAML files
- move code-behind business logic into view models, presentation services, or application use cases
- add small WPF adapters for password box, folder picker, dialogs, tray icon, and external links

Not allowed:

- redesign screens
- replace the WPF UI with a different visible layout
- remove existing user flows
- change image artwork as part of this refactor

## Architecture

### Launcher.App

Owns WPF-specific startup and UI composition.

Responsibilities:

- `Program` initializes Velopack, high DPI behavior, and single-instance guard.
- `App` builds DI, loads settings/localization, shows login, then shows main window.
- WPF windows/pages stay here.
- XAML resources and image resources stay accessible from XAML with stable pack URIs.
- Code-behind handles only WPF-specific interaction that cannot bind cleanly, such as `PasswordBox.Password`, `Window.DragMove`, `FolderBrowserDialog`, tray icon events, and direct visual effects.

`Launcher.App` references `Launcher.Presentation`, `Launcher.Application`, `Launcher.Domain`, and `Launcher.Infrastructure`.

### Launcher.Presentation

Owns UI-facing state and commands.

Responsibilities:

- view models for login, main window, home page, settings overlay, and settings pages
- presentation models such as settings page tabs and display-only language labels
- presentation abstractions for dialogs, navigation, tray/window coordination, external links, and UI dispatching
- conversion between application result objects and localized UI messages

View models should not know about `HttpClient`, file paths, Backblaze, Velopack, process launch details, DPAPI, or Config.dat internals.

### Launcher.Application

Owns use cases and orchestration.

Responsibilities:

- `InitializeLauncherUseCase`
- `SignInUseCase`
- `AutoSignInUseCase`
- `SignOutUseCase`
- `InitializeHomeUseCase`
- `CheckGameStatusUseCase`
- `InstallGameUseCase`
- `UpdateGameUseCase`
- `RepairGameUseCase`
- `LaunchGameUseCase`
- `CancelDownloadUseCase`
- `LoadSettingsUseCase`
- `SaveSettingsUseCase`
- `ResetSettingsUseCase`
- `ChangeLauncherLanguageUseCase`
- `CheckLauncherUpdateUseCase`

Use cases return typed result objects for expected failures. They should not show WPF dialogs or mutate controls directly.

### Launcher.Domain

Owns framework-independent launcher concepts.

Responsibilities:

- `GameState`
- `GameInfo`
- `GameManifest`, `FileEntry`, and `ChunkInfo`
- `DownloadProgress`
- `LauncherSettings`
- `LauncherTheme`
- `GameLanguageInfo`
- `LauncherLanguageInfo` or a pure replacement for it
- `LatestNewsInfo`
- `SocialLinksSettings`
- auth result models
- application result/error types
- constants for Arcane product names and supported language codes

Domain code must stay free of WPF, HTTP, file system, registry, DPAPI, and process APIs.

### Launcher.Infrastructure

Owns adapters to the outside world.

Responsibilities:

- HTTP auth client and JWT expiry parsing support
- DPAPI credential store
- settings JSON repository with MythicTale-to-Arcane migration
- Backblaze/S3 manifest and file download client
- file hash provider and file system abstraction
- Config.dat load/save implementation
- Gameforge launcher emulator and factory
- process launcher for `NostaleClientX.exe`
- heartbeat client
- news API client
- Velopack launcher update adapter
- embedded localization JSON loader
- social links loader
- HWID and virtual machine detection

Infrastructure implements interfaces defined in `Launcher.Application` or `Launcher.Domain`, depending on whether the contract represents use-case dependencies or pure domain behavior.

### Launcher.Tests

Owns automated coverage for refactored logic.

Tests should avoid opening WPF windows. WPF-only visual parity remains a manual verification step for this refactor.

## Data Flow

### Startup

`Program` starts Velopack and the single-instance guard, then starts WPF. `App` builds the service provider, loads settings, applies saved language, shows login, and opens the main launcher after successful authentication.

### Authentication

`LoginViewModel` exposes username, password, remember-me, auto-login, loading state, error state, and login commands. It calls application sign-in use cases. The application layer depends on auth and credential interfaces. Infrastructure implements those interfaces with `HttpClient`, HWID detection, JWT parsing, DPAPI, and settings persistence.

### Home And Game Lifecycle

`HomeViewModel` calls home/game use cases. Use cases coordinate settings, manifests, local files, downloads, game state transitions, token validation, process launch, heartbeat, and Gameforge emulation through interfaces.

The view model presents state only: play button label, whether play is enabled, download progress text, selected news, login state, and errors.

### Settings

Settings models live in domain. Settings loading/saving and migration live in infrastructure. Applying settings and coordinating Config.dat save/load live in application use cases. The settings overlay keeps its current visual design in WPF, while code-behind stops owning business rules.

### Localization

Infrastructure loads embedded JSON resources. Presentation exposes localized strings to XAML and raises change notifications. Application and domain use stable error codes or result types; presentation translates those into localized strings.

## Error Handling

Expected failures should use typed result objects instead of exceptions flowing into view models.

Expected failures include:

- invalid credentials
- auth server unavailable
- auth server timeout
- invalid JWT or expired token
- missing manifest
- manifest parse failure
- missing local game executable
- game already running
- failed file hash verification
- download cancellation
- download failure
- Config.dat load failure
- Config.dat save failure
- settings migration failure
- launcher update check failure
- news API failure

Unexpected exceptions should be logged by infrastructure or application boundaries and converted into localized presentation errors.

## Migration

The refactor must preserve current user settings and saved credentials.

Rules:

- Read existing settings from `%LOCALAPPDATA%\MythicTale\Launcher\settings.json` if the new Arcane settings file does not exist.
- Save all future settings to `%LOCALAPPDATA%\Arcane\Launcher\settings.json`.
- If legacy credentials exist under `%LOCALAPPDATA%\MythicTale\Launcher\.credentials`, read them with DPAPI and write them to `%LOCALAPPDATA%\Arcane\Launcher\.credentials`.
- Do not delete legacy files during migration.
- If migration fails, continue with Arcane defaults and surface a non-fatal localized warning where appropriate.
- All new defaults must use Arcane names and paths.

## Testing Strategy

Add `Launcher.Tests` to `Launcher.sln`.

Cover:

- settings load/save with new Arcane path
- fallback read from legacy MythicTale settings path
- credential migration from legacy path to new Arcane path
- JWT expiry parsing
- localization fallback to English and key placeholder behavior
- manifest comparison and files-to-download selection
- SHA256 hash verification behavior through a file/hash abstraction
- game state transitions for not installed, update available, ready, downloading, repairing, running, and error
- Config.dat mapping for graphics mode, full screen, resolution, bit depth, audio flags, FPS limit, and game language
- login view-model state transitions for empty credentials, failed login, successful login, remember-me, and auto-login
- home view-model state transitions for initialization, play button labels, progress display, selected news, and session invalidation

Each implementation phase must run:

- `dotnet build Launcher.sln`
- `dotnet test Launcher.sln`

Manual verification after major UI-moving phases:

- login window opens and matches current design
- auto-login behavior still works
- main launcher opens and matches current design
- account dropdown works
- settings overlay works
- language switching updates visible strings
- install/update/repair/play button state still maps to the same visible behavior
- tray minimize and close behavior still work

## Implementation Boundaries

Do not combine the architecture restructure with visual redesign. Do not change the game protocol, backend endpoints, Backblaze layout, manifest format, Gameforge named-pipe protocol, or update packaging strategy unless a compile-time dependency requires a small adapter.

Keep commits phase-based:

- solution/project scaffold
- domain extraction
- application use cases
- infrastructure adapters
- presentation extraction
- WPF app relocation and DI composition
- branding migration
- tests and verification cleanup

## Open Decisions Resolved

- Technology rewrite is allowed, but the selected approach is a full C# solution restructure.
- WPF remains the UI technology because it best preserves visual parity and Windows-specific launcher behavior.
- `MythicTale` is replaced with `Arcane` everywhere tracked, except private legacy migration constants needed to preserve existing user data.
