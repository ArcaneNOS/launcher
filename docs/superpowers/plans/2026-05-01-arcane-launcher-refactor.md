# Arcane Launcher Refactor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Restructure the current single-project WPF launcher into a multi-project Arcane launcher solution while preserving the current visual design.

**Architecture:** Keep WPF as the executable UI and split responsibilities into `Launcher.App`, `Launcher.Presentation`, `Launcher.Application`, `Launcher.Domain`, `Launcher.Infrastructure`, and `Launcher.Tests`. Move business logic out of code-behind and view models into application use cases and infrastructure adapters. Preserve legacy user data by migrating from old local app data paths to Arcane paths.

**Tech Stack:** .NET 8, WPF, WPF-UI, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, Microsoft.Extensions.Http, Velopack, AWS S3-compatible Backblaze, xUnit.

---

## Source Spec

Use `docs/superpowers/specs/2026-05-01-arcane-launcher-refactor-design.md` as the controlling design document.

## Target File Structure

- Modify: `global.json` - valid .NET 8 SDK feature-band pin.
- Create: `Directory.Build.props` - shared nullable, implicit using, and language version settings.
- Modify: `Launcher.sln` - include all projects.
- Rename: `Launcher/Launcher.csproj` to `Launcher.App/Launcher.App.csproj`.
- Move: `Launcher/App.xaml`, `Launcher/App.xaml.cs`, `Launcher/Program.cs`, `Launcher/MainWindow.xaml`, `Launcher/MainWindow.xaml.cs`, `Launcher/app.manifest`, `Launcher/social_links.json`, `Launcher/Views/**`, and WPF-specific `Launcher/Core/**` into `Launcher.App`.
- Create: `Launcher.Domain/Launcher.Domain.csproj` - pure models, constants, and framework-independent rules.
- Create: `Launcher.Application/Launcher.Application.csproj` - use cases and dependency interfaces.
- Create: `Launcher.Infrastructure/Launcher.Infrastructure.csproj` - filesystem, HTTP, DPAPI, Backblaze, Velopack, localization JSON, Config.dat, process launch, HWID, heartbeat, Gameforge emulator.
- Create: `Launcher.Presentation/Launcher.Presentation.csproj` - view models and UI-facing abstractions.
- Create: `Launcher.Tests/Launcher.Tests.csproj` - xUnit tests for domain, application, infrastructure, and presentation logic.

Final dependency direction:

```text
Launcher.App -> Launcher.Presentation -> Launcher.Application -> Launcher.Domain
Launcher.App -> Launcher.Infrastructure -> Launcher.Application -> Launcher.Domain
Launcher.Tests -> Launcher.Domain
Launcher.Tests -> Launcher.Application
Launcher.Tests -> Launcher.Infrastructure
Launcher.Tests -> Launcher.Presentation
```

`Launcher.Domain` must not reference WPF, HTTP, file system, process, registry, DPAPI, Velopack, or WPF-UI.

## Task 1: Scaffold The Multi-Project Solution

**Files:**
- Modify: `global.json`
- Create: `Directory.Build.props`
- Create: `Launcher.Domain/Launcher.Domain.csproj`
- Create: `Launcher.Application/Launcher.Application.csproj`
- Create: `Launcher.Infrastructure/Launcher.Infrastructure.csproj`
- Create: `Launcher.Presentation/Launcher.Presentation.csproj`
- Create: `Launcher.Tests/Launcher.Tests.csproj`
- Modify: `Launcher.sln`

- [ ] **Step 1: Replace `global.json` with a valid .NET 8 SDK feature-band pin**

```json
{
  "sdk": {
    "version": "8.0.100",
    "rollForward": "latestFeature",
    "allowPrerelease": false
  }
}
```

- [ ] **Step 2: Create `Directory.Build.props`**

```xml
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
</Project>
```

- [ ] **Step 3: Create `Launcher.Domain/Launcher.Domain.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
</Project>
```

- [ ] **Step 4: Create `Launcher.Application/Launcher.Application.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Launcher.Domain\Launcher.Domain.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 5: Create `Launcher.Infrastructure/Launcher.Infrastructure.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWindowsForms>true</UseWindowsForms>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Launcher.Application\Launcher.Application.csproj" />
    <ProjectReference Include="..\Launcher.Domain\Launcher.Domain.csproj" />
  </ItemGroup>

  <ItemGroup>
    <EmbeddedResource Include="Resources\Localization\*.json" />
    <Content Include="social_links.json">
      <CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory>
    </Content>
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="AWSSDK.Core" Version="4.0.3.3" />
    <PackageReference Include="AWSSDK.S3" Version="4.0.13.1" />
    <PackageReference Include="Microsoft.Extensions.Http" Version="10.0.0" />
    <PackageReference Include="Microsoft.Extensions.Logging.Abstractions" Version="10.0.0" />
    <PackageReference Include="System.Management" Version="9.0.0" />
    <PackageReference Include="Velopack" Version="0.0.1298" />
  </ItemGroup>
</Project>
```

- [ ] **Step 6: Create `Launcher.Presentation/Launcher.Presentation.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Launcher.Application\Launcher.Application.csproj" />
    <ProjectReference Include="..\Launcher.Domain\Launcher.Domain.csproj" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
  </ItemGroup>
</Project>
```

- [ ] **Step 7: Create `Launcher.Tests/Launcher.Tests.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows</TargetFramework>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="coverlet.collector" Version="6.0.2" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.8.0" />
    <PackageReference Include="xunit" Version="2.9.2" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.8.2" />
  </ItemGroup>

  <ItemGroup>
    <Using Include="Xunit" />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\Launcher.Domain\Launcher.Domain.csproj" />
    <ProjectReference Include="..\Launcher.Application\Launcher.Application.csproj" />
    <ProjectReference Include="..\Launcher.Infrastructure\Launcher.Infrastructure.csproj" />
    <ProjectReference Include="..\Launcher.Presentation\Launcher.Presentation.csproj" />
  </ItemGroup>
</Project>
```

- [ ] **Step 8: Add the projects to `Launcher.sln`**

Run:

```powershell
dotnet sln Launcher.sln add Launcher.Domain\Launcher.Domain.csproj
dotnet sln Launcher.sln add Launcher.Application\Launcher.Application.csproj
dotnet sln Launcher.sln add Launcher.Infrastructure\Launcher.Infrastructure.csproj
dotnet sln Launcher.sln add Launcher.Presentation\Launcher.Presentation.csproj
dotnet sln Launcher.sln add Launcher.Tests\Launcher.Tests.csproj
```

Expected: each command exits `0` and reports that the project was added.

- [ ] **Step 9: Build the scaffold**

Run:

```powershell
dotnet build Launcher.sln
```

Expected: exit code `0` and a localized success line such as `La génération a réussi.` or `Build succeeded.`

- [ ] **Step 10: Commit the scaffold**

```powershell
git add global.json Directory.Build.props Launcher.sln Launcher.Domain Launcher.Application Launcher.Infrastructure Launcher.Presentation Launcher.Tests
git commit -m "chore: scaffold layered launcher solution"
```

## Task 2: Extract Pure Domain Models And Rules

**Files:**
- Create: `Launcher.Tests/Domain/ArcaneProductTests.cs`
- Create: `Launcher.Tests/Domain/DownloadProgressTests.cs`
- Create: `Launcher.Tests/Domain/ManifestDifferTests.cs`
- Create: `Launcher.Domain/ArcaneProduct.cs`
- Create: `Launcher.Domain/Game/GameState.cs`
- Create: `Launcher.Domain/Game/GameInfo.cs`
- Create: `Launcher.Domain/Game/GameLanguageInfo.cs`
- Create: `Launcher.Domain/Downloads/DownloadProgress.cs`
- Create: `Launcher.Domain/Manifests/GameManifest.cs`
- Create: `Launcher.Domain/Manifests/ManifestDiffer.cs`
- Create: `Launcher.Domain/News/LatestNewsInfo.cs`
- Create: `Launcher.Domain/Settings/LauncherSettings.cs`
- Create: `Launcher.Domain/Settings/LauncherTheme.cs`
- Create: `Launcher.Domain/Social/SocialLinksSettings.cs`

- [ ] **Step 1: Write failing domain tests**

```csharp
using Launcher.Domain;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;
using Launcher.Domain.Manifests;
using Launcher.Domain.Social;

namespace Launcher.Tests.Domain;

public sealed class ArcaneProductTests
{
    [Fact]
    public void ProductNamesUseArcaneBrand()
    {
        Assert.Equal("Arcane", ArcaneProduct.GameName);
        Assert.Equal("Arcane launcher", ArcaneProduct.LauncherTitle);
        Assert.Equal("ArcaneLauncher", ArcaneProduct.SingleInstanceMutexName);
    }
}

public sealed class DownloadProgressTests
{
    [Fact]
    public void ProgressPercentageUsesDownloadedBytesOverTotalBytes()
    {
        var progress = new DownloadProgress
        {
            BytesDownloaded = 25,
            TotalBytes = 100
        };

        Assert.Equal(25d, progress.ProgressPercentage);
    }

    [Fact]
    public void FormattedTotalUsesBinaryUnits()
    {
        var progress = new DownloadProgress { TotalBytes = 1536 };

        Assert.Equal("1.5 KB", progress.FormattedTotal);
    }
}

public sealed class ManifestDifferTests
{
    [Fact]
    public void SelectFilesToDownloadReturnsMissingAndChangedFilesOnly()
    {
        var manifest = new GameManifest
        {
            Files =
            [
                new FileEntry { Path = "same.bin", Hash = "aaa", Size = 10 },
                new FileEntry { Path = "changed.bin", Hash = "bbb", Size = 20 },
                new FileEntry { Path = "missing.bin", Hash = "ccc", Size = 30 }
            ]
        };

        var localHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["same.bin"] = "aaa",
            ["changed.bin"] = "old"
        };

        var files = ManifestDiffer.SelectFilesToDownload(
            manifest,
            path => localHashes.TryGetValue(path, out var hash) ? hash : null);

        Assert.Collection(
            files,
            file => Assert.Equal("changed.bin", file.Path),
            file => Assert.Equal("missing.bin", file.Path));
    }
}

public sealed class SocialLinksSettingsTests
{
    [Fact]
    public void DefaultWebsiteUsesArcaneDomain()
    {
        var settings = new SocialLinksSettings();

        Assert.Equal("https://arcane.to/", settings.Website);
    }
}
```

Save the four classes in the listed test files or split them exactly by class name. Splitting is preferred.

- [ ] **Step 2: Run domain tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Domain"
```

Expected: exit code non-zero because `Launcher.Domain` files do not exist yet.

- [ ] **Step 3: Create `Launcher.Domain/ArcaneProduct.cs`**

```csharp
namespace Launcher.Domain;

public static class ArcaneProduct
{
    public const string GameName = "Arcane";
    public const string LauncherTitle = "Arcane launcher";
    public const string SingleInstanceMutexName = "ArcaneLauncher";
    public const string CompanyFolderName = "Arcane";
    public const string LauncherFolderName = "Launcher";
    public const string DefaultGameExecutableName = "NostaleClientX.exe";
    public const string DefaultGameLaunchArgument = "EntwellNostaleClient";
}
```

- [ ] **Step 4: Create domain game models**

Create `Launcher.Domain/Game/GameState.cs`:

```csharp
namespace Launcher.Domain.Game;

public enum GameState
{
    NotInstalled,
    UpdateAvailable,
    Downloading,
    Installing,
    Ready,
    Running,
    Repairing,
    Error
}
```

Create `Launcher.Domain/Game/GameInfo.cs`:

```csharp
namespace Launcher.Domain.Game;

public sealed class GameInfo
{
    public long InstalledSize { get; set; }
    public string InstalledVersion { get; set; } = string.Empty;
    public string InstallPath { get; set; } = string.Empty;
    public DateTime? LastPlayed { get; set; }
    public string LatestVersion { get; set; } = string.Empty;
    public string Name { get; set; } = ArcaneProduct.GameName;
    public GameState State { get; set; } = GameState.NotInstalled;
}
```

Create `Launcher.Domain/Game/GameLanguageInfo.cs`:

```csharp
namespace Launcher.Domain.Game;

public sealed record GameLanguageInfo(int Code, string Name, string NativeName)
{
    public static readonly GameLanguageInfo[] AvailableLanguages =
    [
        new(0, "English", "English"),
        new(1, "German", "Deutsch"),
        new(2, "French", "Français"),
        new(3, "Polish", "Polski"),
        new(4, "Spanish", "Español"),
        new(5, "Czech", "Čeština"),
        new(6, "Italian", "Italiano"),
        new(7, "Turkish", "Türkçe")
    ];

    public override string ToString()
    {
        return NativeName;
    }
}
```

- [ ] **Step 5: Create manifest and download domain models**

Create `Launcher.Domain/Downloads/DownloadProgress.cs`:

```csharp
namespace Launcher.Domain.Downloads;

public sealed class DownloadProgress
{
    public string FileName { get; set; } = string.Empty;
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSecond { get; set; }
    public TimeSpan EstimatedTimeRemaining { get; set; }

    public double ProgressPercentage => TotalBytes > 0
        ? (double)BytesDownloaded / TotalBytes * 100
        : 0;

    public string FormattedSpeed => FormatBytes(SpeedBytesPerSecond) + "/s";
    public string FormattedDownloaded => FormatBytes(BytesDownloaded);
    public string FormattedTotal => FormatBytes(TotalBytes);

    private static string FormatBytes(double bytes)
    {
        string[] sizes = ["B", "KB", "MB", "GB", "TB"];
        var order = 0;
        while (bytes >= 1024 && order < sizes.Length - 1)
        {
            order++;
            bytes /= 1024;
        }

        return $"{bytes:0.##} {sizes[order]}";
    }
}
```

Create `Launcher.Domain/Manifests/GameManifest.cs`:

```csharp
using System.Text.Json.Serialization;

namespace Launcher.Domain.Manifests;

public sealed class GameManifest
{
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("files")] public List<FileEntry> Files { get; set; } = [];
    [JsonPropertyName("totalSize")] public long TotalSize { get; set; }
    [JsonPropertyName("releaseDate")] public DateTime ReleaseDate { get; set; }
    [JsonPropertyName("patchNotes")] public string PatchNotes { get; set; } = string.Empty;
}

public sealed class FileEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("chunks")] public List<ChunkInfo> Chunks { get; set; } = [];
}

public sealed class ChunkInfo
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("offset")] public long Offset { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;
}
```

Create `Launcher.Domain/Manifests/ManifestDiffer.cs`:

```csharp
namespace Launcher.Domain.Manifests;

public static class ManifestDiffer
{
    public static IReadOnlyList<FileEntry> SelectFilesToDownload(
        GameManifest manifest,
        Func<string, string?> localHashByRelativePath)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(localHashByRelativePath);

        var filesToDownload = new List<FileEntry>();
        foreach (var file in manifest.Files)
        {
            var localHash = localHashByRelativePath(file.Path);
            if (localHash == null ||
                !localHash.Equals(file.Hash, StringComparison.OrdinalIgnoreCase))
            {
                filesToDownload.Add(file);
            }
        }

        return filesToDownload;
    }
}
```

- [ ] **Step 6: Create news, settings, and social domain models**

Create `Launcher.Domain/News/LatestNewsInfo.cs`:

```csharp
namespace Launcher.Domain.News;

public sealed class LatestNewsInfo
{
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public string Image { get; init; } = string.Empty;
}
```

Create `Launcher.Domain/Settings/LauncherTheme.cs`:

```csharp
namespace Launcher.Domain.Settings;

public enum LauncherTheme
{
    Light,
    Dark,
    System
}
```

Create `Launcher.Domain/Settings/LauncherSettings.cs`:

```csharp
using System.Text.Json.Serialization;
using Launcher.Domain.Game;

namespace Launcher.Domain.Settings;

public sealed class LauncherSettings
{
    [JsonPropertyName("installPath")] public string InstallPath { get; set; } = string.Empty;
    [JsonPropertyName("theme")] public LauncherTheme Theme { get; set; } = LauncherTheme.Dark;
    [JsonPropertyName("language")] public string Language { get; set; } = string.Empty;
    [JsonPropertyName("autoUpdate")] public bool AutoUpdate { get; set; } = true;
    [JsonPropertyName("minimizeToTray")] public bool MinimizeToTray { get; set; } = true;
    [JsonPropertyName("maxDownloadSpeed")] public long MaxDownloadSpeedBytesPerSecond { get; set; }
    [JsonPropertyName("parallelDownloads")] public int ParallelDownloads { get; set; } = 4;
    [JsonPropertyName("cachedGameState")] public GameState CachedGameState { get; set; } = GameState.NotInstalled;
    [JsonPropertyName("cachedInstalledVersion")] public string CachedInstalledVersion { get; set; } = string.Empty;
    [JsonPropertyName("autoLoginEnabled")] public bool AutoLoginEnabled { get; set; }
    [JsonPropertyName("lastUsername")] public string? LastUsername { get; set; }
    [JsonPropertyName("authServerUrl")] public string AuthServerUrl { get; set; } = "http://localhost:6000";
    [JsonPropertyName("newsApiUrl")] public string NewsApiUrl { get; set; } = "http://localhost:5000";
    [JsonPropertyName("gameLanguage")] public int GameLanguage { get; set; }
    [JsonPropertyName("fullScreen")] public bool FullScreen { get; set; }
    [JsonPropertyName("graphicsMode")] public string GraphicsMode { get; set; } = "DirectX";
    [JsonPropertyName("screenSize")] public string ScreenSize { get; set; } = "1024x768";
    [JsonPropertyName("screenBitDepth")] public int ScreenBitDepth { get; set; } = 32;
    [JsonPropertyName("soundFxEnabled")] public bool SoundFxEnabled { get; set; } = true;
    [JsonPropertyName("soundBgmEnabled")] public bool SoundBgmEnabled { get; set; } = true;
    [JsonPropertyName("sound3DEnabled")] public bool Sound3DEnabled { get; set; } = true;
    [JsonPropertyName("fpsLimit")] public int FpsLimit { get; set; } = 90;
}
```

Create `Launcher.Domain/Social/SocialLinksSettings.cs`:

```csharp
using System.Text.Json.Serialization;

namespace Launcher.Domain.Social;

public sealed class SocialLinksSettings
{
    [JsonPropertyName("facebook")] public string Facebook { get; set; } = "https://www.facebook.com/";
    [JsonPropertyName("twitch")] public string Twitch { get; set; } = "https://www.twitch.tv/";
    [JsonPropertyName("discord")] public string Discord { get; set; } = "https://discord.com/";
    [JsonPropertyName("website")] public string Website { get; set; } = "https://arcane.to/";
}
```

- [ ] **Step 7: Run domain tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Domain"
```

Expected: exit code `0`; all domain tests pass.

- [ ] **Step 8: Commit domain extraction**

```powershell
git add Launcher.Domain Launcher.Tests
git commit -m "feat: extract launcher domain models"
```

## Task 3: Add Application Result Types, Contracts, And Auth Use Cases

**Files:**
- Create: `Launcher.Tests/Application/SignInUseCaseTests.cs`
- Create: `Launcher.Tests/Application/AutoSignInUseCaseTests.cs`
- Create: `Launcher.Application/Common/ApplicationError.cs`
- Create: `Launcher.Application/Common/ApplicationResult.cs`
- Create: `Launcher.Application/Auth/AuthResult.cs`
- Create: `Launcher.Application/Auth/SavedCredentials.cs`
- Create: `Launcher.Application/Auth/SignInRequest.cs`
- Create: `Launcher.Application/Auth/ISignInUseCase.cs`
- Create: `Launcher.Application/Auth/IAutoSignInUseCase.cs`
- Create: `Launcher.Application/Auth/ISignOutUseCase.cs`
- Create: `Launcher.Application/Auth/SignInUseCase.cs`
- Create: `Launcher.Application/Auth/AutoSignInUseCase.cs`
- Create: `Launcher.Application/Auth/SignOutUseCase.cs`
- Create: `Launcher.Application/Abstractions/IAuthGateway.cs`
- Create: `Launcher.Application/Abstractions/ICredentialStore.cs`
- Create: `Launcher.Application/Abstractions/ISettingsRepository.cs`
- Create: `Launcher.Application/Abstractions/IHeartbeatClient.cs`

- [ ] **Step 1: Write failing application auth tests**

Create `Launcher.Tests/Application/SignInUseCaseTests.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class SignInUseCaseTests
{
    [Fact]
    public async Task SignInRejectsBlankUsername()
    {
        var useCase = new SignInUseCase(
            new FakeAuthGateway(),
            new FakeCredentialStore(),
            new FakeSettingsRepository());

        var result = await useCase.ExecuteAsync(new SignInRequest("", "secret", false, false));

        Assert.False(result.Success);
        Assert.Equal("Auth.InvalidCredentials", result.Error?.Code);
    }

    [Fact]
    public async Task SignInSavesCredentialsWhenRememberMeIsEnabled()
    {
        var credentials = new FakeCredentialStore();
        var settings = new FakeSettingsRepository();
        var useCase = new SignInUseCase(
            new FakeAuthGateway { Result = AuthResult.Successful("token", "Erwann", 42) },
            credentials,
            settings);

        var result = await useCase.ExecuteAsync(new SignInRequest("erwann", "secret", true, true));

        Assert.True(result.Success);
        Assert.Equal("Erwann", result.Value.AccountName);
        Assert.Equal(("erwann", "secret", true), credentials.Saved);
        Assert.Equal("Erwann", settings.Settings.LastUsername);
        Assert.True(settings.Settings.AutoLoginEnabled);
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        public AuthResult Result { get; set; } = AuthResult.Failed("Auth.Failed", "failed");
        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public (string Username, string Password, bool AutoLogin)? Saved { get; private set; }
        public bool HasSavedCredentials => Saved != null;
        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken) => Task.FromResult<SavedCredentials?>(null);
        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken)
        {
            Saved = (username, password, enableAutoLogin);
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public LauncherSettings Settings { get; private set; } = new();
        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Settings);
        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            Settings = settings;
            return Task.CompletedTask;
        }
    }
}
```

Create `Launcher.Tests/Application/AutoSignInUseCaseTests.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Domain.Settings;

namespace Launcher.Tests.Application;

public sealed class AutoSignInUseCaseTests
{
    [Fact]
    public async Task AutoSignInReturnsSkippedWhenAutoLoginDisabled()
    {
        var settings = new FakeSettingsRepository();
        settings.Settings.AutoLoginEnabled = false;
        var useCase = new AutoSignInUseCase(new FakeCredentialStore(), new FakeAuthGateway(), settings);

        var result = await useCase.ExecuteAsync(CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("Auth.AutoLoginDisabled", result.Error?.Code);
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        public bool HasSavedCredentials => true;
        public Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<SavedCredentials?>(new SavedCredentials("erwann", "secret"));
        }
        public Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ClearAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeAuthGateway : IAuthGateway
    {
        public Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
        {
            return Task.FromResult(AuthResult.Successful("token", username, 1));
        }
    }

    private sealed class FakeSettingsRepository : ISettingsRepository
    {
        public LauncherSettings Settings { get; set; } = new();
        public Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Settings);
        public Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
        {
            Settings = settings;
            return Task.CompletedTask;
        }
    }
}
```

- [ ] **Step 2: Run auth use-case tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Application"
```

Expected: exit code non-zero because application contracts and use cases do not exist.

- [ ] **Step 3: Create common application result types**

Create `Launcher.Application/Common/ApplicationError.cs`:

```csharp
namespace Launcher.Application.Common;

public sealed record ApplicationError(string Code, string Message);
```

Create `Launcher.Application/Common/ApplicationResult.cs`:

```csharp
namespace Launcher.Application.Common;

public sealed class ApplicationResult<T>
{
    private ApplicationResult(bool success, T value, ApplicationError? error)
    {
        Success = success;
        Value = value;
        Error = error;
    }

    public bool Success { get; }
    public T Value { get; }
    public ApplicationError? Error { get; }

    public static ApplicationResult<T> Ok(T value)
    {
        return new ApplicationResult<T>(true, value, null);
    }

    public static ApplicationResult<T> Fail(string code, string message)
    {
        return new ApplicationResult<T>(false, default!, new ApplicationError(code, message));
    }
}
```

- [ ] **Step 4: Create auth models and contracts**

Create `Launcher.Application/Auth/AuthResult.cs`:

```csharp
namespace Launcher.Application.Auth;

public sealed class AuthResult
{
    public bool Success { get; init; }
    public string? Token { get; init; }
    public string? AccountName { get; init; }
    public long? AccountId { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorMessage { get; init; }

    public static AuthResult Successful(string token, string accountName, long? accountId)
    {
        return new AuthResult
        {
            Success = true,
            Token = token,
            AccountName = accountName,
            AccountId = accountId
        };
    }

    public static AuthResult Failed(string code, string message)
    {
        return new AuthResult
        {
            Success = false,
            ErrorCode = code,
            ErrorMessage = message
        };
    }
}
```

Create `Launcher.Application/Auth/SavedCredentials.cs`:

```csharp
namespace Launcher.Application.Auth;

public sealed record SavedCredentials(string Username, string Password);
```

Create `Launcher.Application/Auth/SignInRequest.cs`:

```csharp
namespace Launcher.Application.Auth;

public sealed record SignInRequest(
    string Username,
    string Password,
    bool RememberMe,
    bool AutoLogin);
```

Create `Launcher.Application/Auth/ISignInUseCase.cs`:

```csharp
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface ISignInUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(
        SignInRequest request,
        CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Auth/IAutoSignInUseCase.cs`:

```csharp
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public interface IAutoSignInUseCase
{
    Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Auth/ISignOutUseCase.cs`:

```csharp
namespace Launcher.Application.Auth;

public interface ISignOutUseCase
{
    void Execute();
}
```

Create `Launcher.Application/Abstractions/IAuthGateway.cs`:

```csharp
using Launcher.Application.Auth;

namespace Launcher.Application.Abstractions;

public interface IAuthGateway
{
    Task<AuthResult> AuthenticateAsync(string username, string password, CancellationToken cancellationToken);
}
```

Create `Launcher.Application/Abstractions/ICredentialStore.cs`:

```csharp
using Launcher.Application.Auth;

namespace Launcher.Application.Abstractions;

public interface ICredentialStore
{
    bool HasSavedCredentials { get; }
    Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(string username, string password, bool enableAutoLogin, CancellationToken cancellationToken);
    Task ClearAsync(CancellationToken cancellationToken);
}
```

Create `Launcher.Application/Abstractions/ISettingsRepository.cs`:

```csharp
using Launcher.Domain.Settings;

namespace Launcher.Application.Abstractions;

public interface ISettingsRepository
{
    Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken);
}
```

Create `Launcher.Application/Abstractions/IHeartbeatClient.cs`:

```csharp
namespace Launcher.Application.Abstractions;

public interface IHeartbeatClient
{
    bool IsRunning { get; }
    event EventHandler<string>? SessionInvalidated;
    void Start(string token);
    void Stop();
}
```

- [ ] **Step 5: Create sign-in use cases**

Create `Launcher.Application/Auth/SignInUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public sealed class SignInUseCase : ISignInUseCase
{
    private readonly IAuthGateway _authGateway;
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsRepository _settingsRepository;

    public SignInUseCase(
        IAuthGateway authGateway,
        ICredentialStore credentialStore,
        ISettingsRepository settingsRepository)
    {
        _authGateway = authGateway;
        _credentialStore = credentialStore;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(
        SignInRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Username) ||
            string.IsNullOrWhiteSpace(request.Password))
        {
            return ApplicationResult<AuthResult>.Fail("Auth.InvalidCredentials", "Username and password are required.");
        }

        var authResult = await _authGateway.AuthenticateAsync(
            request.Username.Trim(),
            request.Password,
            cancellationToken);

        if (!authResult.Success)
        {
            return ApplicationResult<AuthResult>.Fail(
                authResult.ErrorCode ?? "Auth.Failed",
                authResult.ErrorMessage ?? "Authentication failed.");
        }

        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        settings.LastUsername = authResult.AccountName ?? request.Username.Trim();
        settings.AutoLoginEnabled = request.RememberMe && request.AutoLogin;

        if (request.RememberMe)
        {
            await _credentialStore.SaveAsync(
                request.Username.Trim(),
                request.Password,
                request.AutoLogin,
                cancellationToken);
        }
        else
        {
            await _credentialStore.ClearAsync(cancellationToken);
        }

        await _settingsRepository.SaveAsync(settings, cancellationToken);
        return ApplicationResult<AuthResult>.Ok(authResult);
    }
}
```

Create `Launcher.Application/Auth/AutoSignInUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Auth;

public sealed class AutoSignInUseCase : IAutoSignInUseCase
{
    private readonly ICredentialStore _credentialStore;
    private readonly IAuthGateway _authGateway;
    private readonly ISettingsRepository _settingsRepository;

    public AutoSignInUseCase(
        ICredentialStore credentialStore,
        IAuthGateway authGateway,
        ISettingsRepository settingsRepository)
    {
        _credentialStore = credentialStore;
        _authGateway = authGateway;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        if (!settings.AutoLoginEnabled)
        {
            return ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Auto-login is disabled.");
        }

        var credentials = await _credentialStore.LoadAsync(cancellationToken);
        if (credentials == null)
        {
            return ApplicationResult<AuthResult>.Fail("Auth.NoSavedCredentials", "No saved credentials were found.");
        }

        var authResult = await _authGateway.AuthenticateAsync(
            credentials.Username,
            credentials.Password,
            cancellationToken);

        if (!authResult.Success)
        {
            return ApplicationResult<AuthResult>.Fail(
                authResult.ErrorCode ?? "Auth.Failed",
                authResult.ErrorMessage ?? "Authentication failed.");
        }

        settings.LastUsername = authResult.AccountName ?? credentials.Username;
        await _settingsRepository.SaveAsync(settings, cancellationToken);
        return ApplicationResult<AuthResult>.Ok(authResult);
    }
}
```

Create `Launcher.Application/Auth/SignOutUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;

namespace Launcher.Application.Auth;

public sealed class SignOutUseCase : ISignOutUseCase
{
    private readonly IHeartbeatClient _heartbeatClient;

    public SignOutUseCase(IHeartbeatClient heartbeatClient)
    {
        _heartbeatClient = heartbeatClient;
    }

    public void Execute()
    {
        _heartbeatClient.Stop();
    }
}
```

- [ ] **Step 6: Run application auth tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Application"
```

Expected: exit code `0`.

- [ ] **Step 7: Commit application auth layer**

```powershell
git add Launcher.Application Launcher.Tests
git commit -m "feat: add authentication use cases"
```

## Task 4: Implement Settings Repository With Arcane Migration

**Files:**
- Create: `Launcher.Tests/Infrastructure/SettingsRepositoryTests.cs`
- Create: `Launcher.Infrastructure/Settings/IAppDataPathProvider.cs`
- Create: `Launcher.Infrastructure/Settings/AppDataPathProvider.cs`
- Create: `Launcher.Infrastructure/Settings/SettingsRepository.cs`
- Modify: `Launcher.Infrastructure/Launcher.Infrastructure.csproj`

- [ ] **Step 1: Write failing settings migration tests**

```csharp
using System.Text.Json;
using Launcher.Domain.Game;
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class SettingsRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ArcaneSettingsTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LoadReadsLegacySettingsWhenArcaneSettingsDoNotExist()
    {
        var paths = new FakeAppDataPathProvider(_root);
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        await File.WriteAllTextAsync(
            Path.Combine(paths.LegacyLauncherFolder, "settings.json"),
            JsonSerializer.Serialize(new LauncherSettings
            {
                LastUsername = "legacy-user",
                CachedGameState = GameState.Ready
            }));

        var repository = new SettingsRepository(paths);

        var settings = await repository.LoadAsync(CancellationToken.None);

        Assert.Equal("legacy-user", settings.LastUsername);
        Assert.Equal(GameState.Ready, settings.CachedGameState);
    }

    [Fact]
    public async Task SaveWritesArcaneSettingsPath()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var repository = new SettingsRepository(paths);

        await repository.SaveAsync(new LauncherSettings { LastUsername = "arcane-user" }, CancellationToken.None);

        var settingsPath = Path.Combine(paths.ArcaneLauncherFolder, "settings.json");
        Assert.True(File.Exists(settingsPath));
        Assert.Contains("arcane-user", await File.ReadAllTextAsync(settingsPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class FakeAppDataPathProvider : IAppDataPathProvider
    {
        public FakeAppDataPathProvider(string root)
        {
            ArcaneLauncherFolder = Path.Combine(root, "Arcane", "Launcher");
            LegacyLauncherFolder = Path.Combine(root, "MythicTale", "Launcher");
        }

        public string ArcaneLauncherFolder { get; }
        public string LegacyLauncherFolder { get; }
    }
}
```

- [ ] **Step 2: Run settings repository tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~SettingsRepositoryTests"
```

Expected: exit code non-zero because `SettingsRepository` does not exist.

- [ ] **Step 3: Create app data path provider**

Create `Launcher.Infrastructure/Settings/IAppDataPathProvider.cs`:

```csharp
namespace Launcher.Infrastructure.Settings;

public interface IAppDataPathProvider
{
    string ArcaneLauncherFolder { get; }
    string LegacyLauncherFolder { get; }
}
```

Create `Launcher.Infrastructure/Settings/AppDataPathProvider.cs`:

```csharp
using Launcher.Domain;

namespace Launcher.Infrastructure.Settings;

public sealed class AppDataPathProvider : IAppDataPathProvider
{
    private const string LegacyCompanyFolderName = "MythicTale";

    public string ArcaneLauncherFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ArcaneProduct.CompanyFolderName,
        ArcaneProduct.LauncherFolderName);

    public string LegacyLauncherFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        LegacyCompanyFolderName,
        ArcaneProduct.LauncherFolderName);
}
```

- [ ] **Step 4: Create `SettingsRepository`**

```csharp
using System.Diagnostics;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.Settings;

namespace Launcher.Infrastructure.Settings;

public sealed class SettingsRepository : ISettingsRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly IAppDataPathProvider _paths;

    public SettingsRepository(IAppDataPathProvider paths)
    {
        _paths = paths;
    }

    public async Task<LauncherSettings> LoadAsync(CancellationToken cancellationToken)
    {
        var arcanePath = GetArcaneSettingsPath();
        var legacyPath = GetLegacySettingsPath();

        if (File.Exists(arcanePath))
        {
            return await ReadSettingsOrDefaultAsync(arcanePath, cancellationToken);
        }

        if (File.Exists(legacyPath))
        {
            return await ReadSettingsOrDefaultAsync(legacyPath, cancellationToken);
        }

        return new LauncherSettings();
    }

    public async Task SaveAsync(LauncherSettings settings, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        await File.WriteAllTextAsync(GetArcaneSettingsPath(), json, cancellationToken);
    }

    private async Task<LauncherSettings> ReadSettingsOrDefaultAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<LauncherSettings>(json) ?? new LauncherSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"[SettingsRepository] Failed to read settings: {ex.Message}");
            return new LauncherSettings();
        }
    }

    private string GetArcaneSettingsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, "settings.json");
    }

    private string GetLegacySettingsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, "settings.json");
    }
}
```

- [ ] **Step 5: Run settings repository tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~SettingsRepositoryTests"
```

Expected: exit code `0`.

- [ ] **Step 6: Commit settings migration infrastructure**

```powershell
git add Launcher.Infrastructure Launcher.Tests
git commit -m "feat: migrate launcher settings to arcane paths"
```

## Task 5: Implement Credential Store And JWT Token Parser

**Files:**
- Create: `Launcher.Tests/Infrastructure/JwtTokenParserTests.cs`
- Create: `Launcher.Tests/Infrastructure/CredentialStoreTests.cs`
- Create: `Launcher.Infrastructure/Auth/JwtTokenParser.cs`
- Create: `Launcher.Infrastructure/Auth/IProtectedDataProtector.cs`
- Create: `Launcher.Infrastructure/Auth/WindowsProtectedDataProtector.cs`
- Create: `Launcher.Infrastructure/Auth/CredentialStore.cs`

- [ ] **Step 1: Write failing JWT parser tests**

```csharp
using System.Text;
using System.Text.Json;
using Launcher.Infrastructure.Auth;

namespace Launcher.Tests.Infrastructure;

public sealed class JwtTokenParserTests
{
    [Fact]
    public void IsExpiredReturnsFalseWhenTokenExpiresAfterBuffer()
    {
        var token = CreateToken(DateTimeOffset.UtcNow.AddMinutes(5));

        Assert.False(JwtTokenParser.IsExpired(token, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void IsExpiredReturnsTrueWhenTokenExpiresWithinThirtySeconds()
    {
        var token = CreateToken(DateTimeOffset.UtcNow.AddSeconds(20));

        Assert.True(JwtTokenParser.IsExpired(token, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void IsExpiredReturnsTrueForInvalidToken()
    {
        Assert.True(JwtTokenParser.IsExpired("not-a-jwt", DateTimeOffset.UtcNow));
    }

    private static string CreateToken(DateTimeOffset expiration)
    {
        var payload = JsonSerializer.Serialize(new { exp = expiration.ToUnixTimeSeconds() });
        return $"header.{Base64Url(payload)}.signature";
    }

    private static string Base64Url(string value)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
```

- [ ] **Step 2: Write failing credential migration tests**

```csharp
using Launcher.Infrastructure.Auth;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class CredentialStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ArcaneCredentialTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task LoadMigratesLegacyCredentialsToArcanePath()
    {
        var paths = new FakeAppDataPathProvider(_root);
        var protector = new FakeProtector();
        Directory.CreateDirectory(paths.LegacyLauncherFolder);
        await File.WriteAllBytesAsync(
            Path.Combine(paths.LegacyLauncherFolder, ".credentials"),
            protector.Protect("""{"Username":"erwann","Password":"secret"}"""u8.ToArray()));

        var store = new CredentialStore(paths, protector);

        var credentials = await store.LoadAsync(CancellationToken.None);

        Assert.NotNull(credentials);
        Assert.Equal("erwann", credentials.Username);
        Assert.True(File.Exists(Path.Combine(paths.ArcaneLauncherFolder, ".credentials")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private sealed class FakeProtector : IProtectedDataProtector
    {
        public byte[] Protect(byte[] plainBytes) => plainBytes;
        public byte[] Unprotect(byte[] protectedBytes) => protectedBytes;
    }

    private sealed class FakeAppDataPathProvider : IAppDataPathProvider
    {
        public FakeAppDataPathProvider(string root)
        {
            ArcaneLauncherFolder = Path.Combine(root, "Arcane", "Launcher");
            LegacyLauncherFolder = Path.Combine(root, "MythicTale", "Launcher");
        }

        public string ArcaneLauncherFolder { get; }
        public string LegacyLauncherFolder { get; }
    }
}
```

- [ ] **Step 3: Run credential and JWT tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~JwtTokenParserTests|FullyQualifiedName~CredentialStoreTests"
```

Expected: exit code non-zero because auth infrastructure files do not exist.

- [ ] **Step 4: Create `JwtTokenParser`**

```csharp
using System.Text;
using System.Text.Json;

namespace Launcher.Infrastructure.Auth;

public static class JwtTokenParser
{
    public static bool IsExpired(string? token, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return true;
        }

        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return true;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.Length % 4 switch
            {
                2 => payload + "==",
                3 => payload + "=",
                _ => payload
            };

            var jsonBytes = Convert.FromBase64String(payload);
            var json = Encoding.UTF8.GetString(jsonBytes);
            var claims = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
            if (claims == null || !claims.TryGetValue("exp", out var expElement))
            {
                return true;
            }

            var expirationTime = DateTimeOffset.FromUnixTimeSeconds(expElement.GetInt64());
            return now.AddSeconds(30) >= expirationTime;
        }
        catch
        {
            return true;
        }
    }
}
```

- [ ] **Step 5: Create protected-data adapter and credential store**

Create `Launcher.Infrastructure/Auth/IProtectedDataProtector.cs`:

```csharp
namespace Launcher.Infrastructure.Auth;

public interface IProtectedDataProtector
{
    byte[] Protect(byte[] plainBytes);
    byte[] Unprotect(byte[] protectedBytes);
}
```

Create `Launcher.Infrastructure/Auth/WindowsProtectedDataProtector.cs`:

```csharp
using System.Security.Cryptography;

namespace Launcher.Infrastructure.Auth;

public sealed class WindowsProtectedDataProtector : IProtectedDataProtector
{
    public byte[] Protect(byte[] plainBytes)
    {
        return ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] protectedBytes)
    {
        return ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
    }
}
```

Create `Launcher.Infrastructure/Auth/CredentialStore.cs`:

```csharp
using System.Text;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Infrastructure.Settings;

namespace Launcher.Infrastructure.Auth;

public sealed class CredentialStore : ICredentialStore
{
    private readonly IAppDataPathProvider _paths;
    private readonly IProtectedDataProtector _protector;

    public CredentialStore(IAppDataPathProvider paths, IProtectedDataProtector protector)
    {
        _paths = paths;
        _protector = protector;
    }

    public bool HasSavedCredentials =>
        File.Exists(GetArcaneCredentialsPath()) ||
        File.Exists(GetLegacyCredentialsPath());

    public async Task<SavedCredentials?> LoadAsync(CancellationToken cancellationToken)
    {
        var arcanePath = GetArcaneCredentialsPath();
        var legacyPath = GetLegacyCredentialsPath();
        var path = File.Exists(arcanePath) ? arcanePath : legacyPath;

        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var encryptedBytes = await File.ReadAllBytesAsync(path, cancellationToken);
            var plainBytes = _protector.Unprotect(encryptedBytes);
            var json = Encoding.UTF8.GetString(plainBytes);
            var credentials = JsonSerializer.Deserialize<StoredCredentials>(json);
            if (credentials == null)
            {
                return null;
            }

            if (path == legacyPath && !File.Exists(arcanePath))
            {
                await SaveAsync(credentials.Username, credentials.Password, true, cancellationToken);
            }

            return new SavedCredentials(credentials.Username, credentials.Password);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException)
        {
            await ClearAsync(cancellationToken);
            return null;
        }
    }

    public async Task SaveAsync(
        string username,
        string password,
        bool enableAutoLogin,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.ArcaneLauncherFolder);
        var json = JsonSerializer.Serialize(new StoredCredentials
        {
            Username = username,
            Password = password
        });
        var plainBytes = Encoding.UTF8.GetBytes(json);
        var encryptedBytes = _protector.Protect(plainBytes);
        await File.WriteAllBytesAsync(GetArcaneCredentialsPath(), encryptedBytes, cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        var arcanePath = GetArcaneCredentialsPath();
        if (File.Exists(arcanePath))
        {
            File.Delete(arcanePath);
        }

        return Task.CompletedTask;
    }

    private string GetArcaneCredentialsPath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, ".credentials");
    }

    private string GetLegacyCredentialsPath()
    {
        return Path.Combine(_paths.LegacyLauncherFolder, ".credentials");
    }

    private sealed class StoredCredentials
    {
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}
```

- [ ] **Step 6: Run credential and JWT tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~JwtTokenParserTests|FullyQualifiedName~CredentialStoreTests"
```

Expected: exit code `0`.

- [ ] **Step 7: Commit credential infrastructure**

```powershell
git add Launcher.Infrastructure Launcher.Tests
git commit -m "feat: add credential migration infrastructure"
```

## Task 6: Move Localization, Social Links, Config.dat, And External Services Into Infrastructure

**Files:**
- Create: `Launcher.Tests/Infrastructure/LocalizationRepositoryTests.cs`
- Create: `Launcher.Tests/Infrastructure/ConfigDatSettingsServiceTests.cs`
- Move: `Launcher/Resources/Localization/*.json` to `Launcher.Infrastructure/Resources/Localization/*.json`
- Move: `Launcher/social_links.json` to `Launcher.Infrastructure/social_links.json`
- Move: `Launcher/Services/LocalizationService.cs` to `Launcher.Infrastructure/Localization/LocalizationService.cs`
- Move: `Launcher/Services/SocialLinksService.cs` to `Launcher.Infrastructure/Social/SocialLinksService.cs`
- Move: `Launcher/Services/ConfigDatSettingsService.cs` to `Launcher.Infrastructure/Settings/ConfigDatSettingsService.cs`
- Move: `Launcher/Services/AuthService.cs` to `Launcher.Infrastructure/Auth/AuthGateway.cs`
- Move: `Launcher/Services/NewsService.cs` to `Launcher.Infrastructure/News/NewsService.cs`
- Move: `Launcher/Services/HeartbeatService.cs` to `Launcher.Infrastructure/Auth/HeartbeatClient.cs`
- Move: `Launcher/Services/HwidService.cs` to `Launcher.Infrastructure/SystemInfo/HwidService.cs`
- Move: `Launcher/Services/BackblazeService.cs` to `Launcher.Infrastructure/Storage/BackblazeCloudStorage.cs`
- Move: `Launcher/Services/LauncherUpdateService.cs` to `Launcher.Infrastructure/Updates/LauncherUpdateService.cs`
- Move: `Launcher/Services/Gameforge/**` to `Launcher.Infrastructure/Gameforge/**`

- [ ] **Step 1: Write localization fallback test**

```csharp
using Launcher.Infrastructure.Localization;

namespace Launcher.Tests.Infrastructure;

public sealed class LocalizationRepositoryTests
{
    [Fact]
    public void MissingCurrentLanguageKeyFallsBackToEnglish()
    {
        var service = LocalizationService.FromDictionaries(
            new Dictionary<string, Dictionary<string, string>>
            {
                ["en"] = new() { ["AppTitle"] = "Arcane launcher" },
                ["fr"] = new()
            },
            "fr");

        Assert.Equal("Arcane launcher", service.GetString("AppTitle"));
    }

    [Fact]
    public void MissingAllLanguagesReturnsBracketedKey()
    {
        var service = LocalizationService.FromDictionaries(
            new Dictionary<string, Dictionary<string, string>>
            {
                ["en"] = new()
            },
            "en");

        Assert.Equal("[Missing.Key]", service.GetString("Missing.Key"));
    }
}
```

- [ ] **Step 2: Write Config.dat mapping test**

```csharp
using Launcher.Domain.Settings;
using Launcher.Infrastructure.Settings;

namespace Launcher.Tests.Infrastructure;

public sealed class ConfigDatSettingsServiceTests : IDisposable
{
    private readonly string _installPath = Path.Combine(Path.GetTempPath(), "ArcaneConfigDatTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void TrySaveAndTryLoadRoundTripsLauncherSettings()
    {
        Directory.CreateDirectory(_installPath);
        var service = new ConfigDatSettingsService();
        var settings = new LauncherSettings
        {
            FullScreen = true,
            GraphicsMode = "OpenGL",
            ScreenSize = "1280x1024",
            ScreenBitDepth = 16,
            SoundFxEnabled = false,
            SoundBgmEnabled = true,
            Sound3DEnabled = false,
            FpsLimit = 120,
            GameLanguage = 2
        };

        Assert.True(service.TrySave(_installPath, settings, out var saveError), saveError);

        var loaded = new LauncherSettings();
        Assert.True(service.TryLoad(_installPath, loaded, out var loadError), loadError);
        Assert.True(loaded.FullScreen);
        Assert.Equal("OpenGL", loaded.GraphicsMode);
        Assert.Equal("1280x1024", loaded.ScreenSize);
        Assert.Equal(16, loaded.ScreenBitDepth);
        Assert.False(loaded.SoundFxEnabled);
        Assert.True(loaded.SoundBgmEnabled);
        Assert.False(loaded.Sound3DEnabled);
        Assert.Equal(120, loaded.FpsLimit);
        Assert.Equal(2, loaded.GameLanguage);
    }

    public void Dispose()
    {
        if (Directory.Exists(_installPath))
        {
            Directory.Delete(_installPath, true);
        }
    }
}
```

- [ ] **Step 3: Run infrastructure tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~LocalizationRepositoryTests|FullyQualifiedName~ConfigDatSettingsServiceTests"
```

Expected: exit code non-zero until the moved services compile in `Launcher.Infrastructure`.

- [ ] **Step 4: Move files with `git mv`**

Run:

```powershell
New-Item -ItemType Directory -Force Launcher.Infrastructure\Resources\Localization, Launcher.Infrastructure\Localization, Launcher.Infrastructure\Social, Launcher.Infrastructure\Settings, Launcher.Infrastructure\Auth, Launcher.Infrastructure\News, Launcher.Infrastructure\SystemInfo, Launcher.Infrastructure\Storage, Launcher.Infrastructure\Updates, Launcher.Infrastructure\Gameforge
git mv Launcher\Resources\Localization\*.json Launcher.Infrastructure\Resources\Localization\
git mv Launcher\social_links.json Launcher.Infrastructure\social_links.json
git mv Launcher\Services\LocalizationService.cs Launcher.Infrastructure\Localization\LocalizationService.cs
git mv Launcher\Services\SocialLinksService.cs Launcher.Infrastructure\Social\SocialLinksService.cs
git mv Launcher\Services\ConfigDatSettingsService.cs Launcher.Infrastructure\Settings\ConfigDatSettingsService.cs
git mv Launcher\Services\AuthService.cs Launcher.Infrastructure\Auth\AuthGateway.cs
git mv Launcher\Services\NewsService.cs Launcher.Infrastructure\News\NewsService.cs
git mv Launcher\Services\HeartbeatService.cs Launcher.Infrastructure\Auth\HeartbeatClient.cs
git mv Launcher\Services\HwidService.cs Launcher.Infrastructure\SystemInfo\HwidService.cs
git mv Launcher\Services\BackblazeService.cs Launcher.Infrastructure\Storage\BackblazeCloudStorage.cs
git mv Launcher\Services\LauncherUpdateService.cs Launcher.Infrastructure\Updates\LauncherUpdateService.cs
git mv Launcher\Services\Gameforge\* Launcher.Infrastructure\Gameforge\
```

Expected: all moves exit `0`.

- [ ] **Step 5: Update namespaces and model references in moved infrastructure files**

Apply these namespace mappings in the moved files:

```text
Launcher.Infrastructure/Localization/LocalizationService.cs: namespace Launcher.Infrastructure.Localization;
Launcher.Infrastructure/Social/SocialLinksService.cs: namespace Launcher.Infrastructure.Social;
Launcher.Infrastructure/Settings/ConfigDatSettingsService.cs: namespace Launcher.Infrastructure.Settings;
Launcher.Infrastructure/Auth/AuthGateway.cs: namespace Launcher.Infrastructure.Auth;
Launcher.Infrastructure/Auth/HeartbeatClient.cs: namespace Launcher.Infrastructure.Auth;
Launcher.Infrastructure/News/NewsService.cs: namespace Launcher.Infrastructure.News;
Launcher.Infrastructure/SystemInfo/HwidService.cs: namespace Launcher.Infrastructure.SystemInfo;
Launcher.Infrastructure/Storage/BackblazeCloudStorage.cs: namespace Launcher.Infrastructure.Storage;
Launcher.Infrastructure/Updates/LauncherUpdateService.cs: namespace Launcher.Infrastructure.Updates;
namespace Launcher.Services.Gameforge; -> namespace Launcher.Infrastructure.Gameforge;
using Launcher.Services.Interfaces; -> using Launcher.Application.Abstractions;
```

Use exact domain namespaces:

```text
GameInfo, GameState, GameLanguageInfo -> Launcher.Domain.Game
DownloadProgress -> Launcher.Domain.Downloads
GameManifest, FileEntry, ChunkInfo -> Launcher.Domain.Manifests
LauncherSettings, LauncherTheme -> Launcher.Domain.Settings
LatestNewsInfo -> Launcher.Domain.News
SocialLinksSettings -> Launcher.Domain.Social
```

- [ ] **Step 6: Add a test-only dictionary factory to `LocalizationService`**

Add this static factory to `Launcher.Infrastructure/Localization/LocalizationService.cs`:

```csharp
public static LocalizationService FromDictionaries(
    Dictionary<string, Dictionary<string, string>> translations,
    string cultureCode)
{
    return new LocalizationService(translations, cultureCode);
}
```

Add this private constructor to the same class:

```csharp
private LocalizationService(
    Dictionary<string, Dictionary<string, string>> translations,
    string cultureCode)
{
    _translations = translations;
    CurrentCulture = new CultureInfo(cultureCode);
}
```

Change `_translations` from a field initializer to constructor-owned state:

```csharp
private readonly Dictionary<string, Dictionary<string, string>> _translations;
```

Update the public constructor to assign `_translations = new();` before loading embedded resources.

- [ ] **Step 7: Run moved infrastructure tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~LocalizationRepositoryTests|FullyQualifiedName~ConfigDatSettingsServiceTests"
```

Expected: exit code `0`.

- [ ] **Step 8: Run full build**

Run:

```powershell
dotnet build Launcher.sln
```

Expected: exit code `0`.

- [ ] **Step 9: Commit infrastructure move**

```powershell
git add Launcher.Infrastructure Launcher.Tests Launcher
git commit -m "refactor: move infrastructure services"
```

## Task 7: Add Game And Launcher Application Use Cases

**Files:**
- Create: `Launcher.Tests/Application/GameUseCaseTests.cs`
- Create: `Launcher.Application/Abstractions/IGameService.cs`
- Create: `Launcher.Application/Abstractions/IDownloadService.cs`
- Create: `Launcher.Application/Abstractions/ICloudStorageService.cs`
- Create: `Launcher.Application/Abstractions/IConfigDatSettingsService.cs`
- Create: `Launcher.Application/Abstractions/ILocalizationService.cs`
- Create: `Launcher.Application/Abstractions/ILauncherUpdateService.cs`
- Create: `Launcher.Application/Abstractions/INewsService.cs`
- Create: `Launcher.Application/Abstractions/ISocialLinksService.cs`
- Create: `Launcher.Application/Game/IInitializeHomeUseCase.cs`
- Create: `Launcher.Application/Game/IPlayGameUseCase.cs`
- Create: `Launcher.Application/Game/InitializeHomeUseCase.cs`
- Create: `Launcher.Application/Game/PlayGameUseCase.cs`
- Create: `Launcher.Application/Settings/ISaveSettingsUseCase.cs`
- Create: `Launcher.Application/Settings/SaveSettingsUseCase.cs`
- Create: `Launcher.Application/Updates/ICheckLauncherUpdateUseCase.cs`
- Create: `Launcher.Application/Updates/CheckLauncherUpdateUseCase.cs`
- Move: `Launcher/Services/GameService.cs` to `Launcher.Infrastructure/Game/GameService.cs`
- Move: `Launcher/Services/DownloadService.cs` to `Launcher.Infrastructure/Downloads/DownloadService.cs`

- [ ] **Step 1: Write failing game use-case test**

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Game;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

namespace Launcher.Tests.Application;

public sealed class GameUseCaseTests
{
    [Fact]
    public async Task PlayGameInstallsWhenGameIsNotInstalled()
    {
        var gameService = new FakeGameService(GameState.NotInstalled);
        var useCase = new PlayGameUseCase(gameService);

        var result = await useCase.ExecuteAsync(null, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.True(gameService.InstallCalled);
    }

    private sealed class FakeGameService : IGameService
    {
        public FakeGameService(GameState state)
        {
            GameInfo.State = state;
        }

        public GameInfo GameInfo { get; } = new();
        public bool InstallCalled { get; private set; }
        public event EventHandler<GameState>? GameStateChanged;
        public Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            InstallCalled = true;
            return Task.CompletedTask;
        }
        public Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LaunchGameAsync(string? token = null, string? accountName = null) => Task.CompletedTask;
        public Task UninstallGameAsync() => Task.CompletedTask;
    }
}
```

- [ ] **Step 2: Run game use-case test to verify it fails**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~GameUseCaseTests"
```

Expected: exit code non-zero because game use cases and contracts do not exist.

- [ ] **Step 3: Create application service contracts**

Create `Launcher.Application/Abstractions/IGameService.cs`:

```csharp
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

namespace Launcher.Application.Abstractions;

public interface IGameService
{
    GameInfo GameInfo { get; }
    event EventHandler<GameState>? GameStateChanged;
    Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task InstallGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task UpdateGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<bool> VerifyIntegrityAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    Task RepairGameAsync(IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default);
    Task LaunchGameAsync(string? token = null, string? accountName = null);
    Task UninstallGameAsync();
}
```

Create `Launcher.Application/Abstractions/IDownloadService.cs`:

```csharp
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

public interface IDownloadService
{
    bool IsDownloading { get; }
    DownloadProgress? CurrentProgress { get; }
    event EventHandler<DownloadProgress>? ProgressChanged;
    event EventHandler<string>? DownloadCompleted;
    event EventHandler<Exception>? DownloadFailed;

    Task StartDownloadAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken = default);

    Task PauseDownloadAsync();
    Task ResumeDownloadAsync();
    Task CancelDownloadAsync();
}
```

Create `Launcher.Application/Abstractions/ICloudStorageService.cs`:

```csharp
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Application.Abstractions;

public interface ICloudStorageService
{
    Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default);

    Task DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default);

    Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default);
    Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Abstractions/IConfigDatSettingsService.cs`:

```csharp
using Launcher.Domain.Settings;

namespace Launcher.Application.Abstractions;

public interface IConfigDatSettingsService
{
    bool TryLoad(string installPath, LauncherSettings settings, out string errorMessage);
    bool TrySave(string installPath, LauncherSettings settings, out string errorMessage);
}
```

Create `Launcher.Application/Abstractions/ILocalizationService.cs`:

```csharp
using System.Globalization;

namespace Launcher.Application.Abstractions;

public interface ILocalizationService
{
    CultureInfo CurrentCulture { get; }
    IReadOnlyList<CultureInfo> AvailableLanguages { get; }
    string this[string key] { get; }
    event EventHandler? LanguageChanged;
    void SetLanguage(string cultureCode);
    string GetString(string key);
    string GetString(string key, params object[] args);
}
```

Create `Launcher.Application/Abstractions/ILauncherUpdateService.cs`:

```csharp
namespace Launcher.Application.Abstractions;

public interface ILauncherUpdateService
{
    string? CurrentVersion { get; }
    string? LatestVersion { get; }
    bool IsUpdateAvailable { get; }
    event EventHandler<string>? UpdateAvailable;
    event EventHandler? UpdateDownloaded;
    Task<bool> CheckForUpdatesAsync(CancellationToken cancellationToken = default);
    Task DownloadUpdateAsync(IProgress<double>? progress = null, CancellationToken cancellationToken = default);
    void ApplyUpdateAndRestart();
}
```

Create `Launcher.Application/Abstractions/INewsService.cs`:

```csharp
using Launcher.Domain.News;

namespace Launcher.Application.Abstractions;

public interface INewsService
{
    Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1);
}
```

Create `Launcher.Application/Abstractions/ISocialLinksService.cs`:

```csharp
namespace Launcher.Application.Abstractions;

public interface ISocialLinksService
{
    string FacebookUrl { get; }
    string TwitchUrl { get; }
    string DiscordUrl { get; }
    string WebsiteUrl { get; }
}
```

- [ ] **Step 4: Create game use cases**

Create `Launcher.Application/Game/IInitializeHomeUseCase.cs`:

```csharp
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public interface IInitializeHomeUseCase
{
    Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Game/IPlayGameUseCase.cs`:

```csharp
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public interface IPlayGameUseCase
{
    Task<ApplicationResult<GameInfo>> ExecuteAsync(
        string? token,
        string? accountName,
        CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Game/InitializeHomeUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class InitializeHomeUseCase : IInitializeHomeUseCase
{
    private readonly IGameService _gameService;
    private readonly ISettingsRepository _settingsRepository;

    public InitializeHomeUseCase(IGameService gameService, ISettingsRepository settingsRepository)
    {
        _gameService = gameService;
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<GameInfo>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _settingsRepository.LoadAsync(cancellationToken);
        _gameService.GameInfo.State = settings.CachedGameState;
        _gameService.GameInfo.InstalledVersion = settings.CachedInstalledVersion;
        _gameService.GameInfo.InstallPath = settings.InstallPath;

        await _gameService.CheckForUpdatesAsync(cancellationToken);
        return ApplicationResult<GameInfo>.Ok(_gameService.GameInfo);
    }
}
```

Create `Launcher.Application/Game/PlayGameUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed class PlayGameUseCase : IPlayGameUseCase
{
    private readonly IGameService _gameService;

    public PlayGameUseCase(IGameService gameService)
    {
        _gameService = gameService;
    }

    public async Task<ApplicationResult<GameInfo>> ExecuteAsync(
        string? token,
        string? accountName,
        CancellationToken cancellationToken = default)
    {
        switch (_gameService.GameInfo.State)
        {
            case GameState.NotInstalled:
                await _gameService.InstallGameAsync(null, cancellationToken);
                break;
            case GameState.UpdateAvailable:
                await _gameService.UpdateGameAsync(null, cancellationToken);
                break;
            case GameState.Ready:
                await _gameService.LaunchGameAsync(token, accountName);
                break;
            case GameState.Error:
                await _gameService.RepairGameAsync(null, cancellationToken);
                break;
            default:
                return ApplicationResult<GameInfo>.Fail("Game.ActionUnavailable", "The selected game action is not available.");
        }

        return ApplicationResult<GameInfo>.Ok(_gameService.GameInfo);
    }
}
```

Create `Launcher.Application/Settings/ISaveSettingsUseCase.cs`:

```csharp
using Launcher.Application.Common;
using Launcher.Domain.Settings;

namespace Launcher.Application.Settings;

public interface ISaveSettingsUseCase
{
    Task<ApplicationResult<LauncherSettings>> ExecuteAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Settings/SaveSettingsUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Settings;

namespace Launcher.Application.Settings;

public sealed class SaveSettingsUseCase : ISaveSettingsUseCase
{
    private readonly ISettingsRepository _settingsRepository;

    public SaveSettingsUseCase(ISettingsRepository settingsRepository)
    {
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<LauncherSettings>> ExecuteAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default)
    {
        await _settingsRepository.SaveAsync(settings, cancellationToken);
        return ApplicationResult<LauncherSettings>.Ok(settings);
    }
}
```

Create `Launcher.Application/Updates/ICheckLauncherUpdateUseCase.cs`:

```csharp
using Launcher.Application.Common;

namespace Launcher.Application.Updates;

public interface ICheckLauncherUpdateUseCase
{
    Task<ApplicationResult<bool>> ExecuteAsync(CancellationToken cancellationToken = default);
}
```

Create `Launcher.Application/Updates/CheckLauncherUpdateUseCase.cs`:

```csharp
using Launcher.Application.Abstractions;
using Launcher.Application.Common;

namespace Launcher.Application.Updates;

public sealed class CheckLauncherUpdateUseCase : ICheckLauncherUpdateUseCase
{
    private readonly ILauncherUpdateService _launcherUpdateService;

    public CheckLauncherUpdateUseCase(ILauncherUpdateService launcherUpdateService)
    {
        _launcherUpdateService = launcherUpdateService;
    }

    public async Task<ApplicationResult<bool>> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        var updateAvailable = await _launcherUpdateService.CheckForUpdatesAsync(cancellationToken);
        return ApplicationResult<bool>.Ok(updateAvailable);
    }
}
```

- [ ] **Step 5: Move game and download services into infrastructure**

Run:

```powershell
New-Item -ItemType Directory -Force Launcher.Infrastructure\Game, Launcher.Infrastructure\Downloads
git mv Launcher\Services\GameService.cs Launcher.Infrastructure\Game\GameService.cs
git mv Launcher\Services\DownloadService.cs Launcher.Infrastructure\Downloads\DownloadService.cs
```

Update namespaces and using statements in moved files:

```text
namespace Launcher.Services; -> namespace Launcher.Infrastructure.Game; or Launcher.Infrastructure.Downloads;
using Launcher.Models; -> using Launcher.Domain.Downloads; using Launcher.Domain.Game; using Launcher.Domain.Manifests;
using Launcher.Services.Interfaces; -> using Launcher.Application.Abstractions;
using Launcher.Services.Gameforge; -> using Launcher.Infrastructure.Gameforge;
```

- [ ] **Step 6: Update `DownloadService` to use `ManifestDiffer`**

Replace its file-selection method body with:

```csharp
private async Task<IReadOnlyList<FileEntry>> GetFilesToDownloadAsync(
    GameManifest manifest,
    string destinationPath)
{
    var hashes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    foreach (var file in manifest.Files)
    {
        var localPath = Path.Combine(destinationPath, file.Path);
        hashes[file.Path] = File.Exists(localPath)
            ? await ComputeFileHashAsync(localPath)
            : null;
    }

    return ManifestDiffer.SelectFilesToDownload(
        manifest,
        path => hashes.TryGetValue(path, out var hash) ? hash : null);
}
```

- [ ] **Step 7: Run game use-case tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~GameUseCaseTests"
```

Expected: exit code `0`.

- [ ] **Step 8: Run full build**

Run:

```powershell
dotnet build Launcher.sln
```

Expected: exit code `0`.

- [ ] **Step 9: Commit game application and infrastructure**

```powershell
git add Launcher.Application Launcher.Infrastructure Launcher.Tests Launcher
git commit -m "refactor: add game use cases"
```

## Task 8: Move View Models Into Presentation

**Files:**
- Create: `Launcher.Tests/Presentation/LoginViewModelTests.cs`
- Create: `Launcher.Tests/Presentation/HomeViewModelTests.cs`
- Move: `Launcher/ViewModels/ViewModelBase.cs` to `Launcher.Presentation/ViewModels/ViewModelBase.cs`
- Move: `Launcher/ViewModels/LoginViewModel.cs` to `Launcher.Presentation/ViewModels/LoginViewModel.cs`
- Move: `Launcher/ViewModels/MainViewModel.cs` to `Launcher.Presentation/ViewModels/MainViewModel.cs`
- Move: `Launcher/ViewModels/HomeViewModel.cs` to `Launcher.Presentation/ViewModels/HomeViewModel.cs`
- Move: `Launcher/ViewModels/SettingsViewModel.cs` to `Launcher.Presentation/ViewModels/SettingsViewModel.cs`
- Move: `Launcher/ViewModels/DownloadViewModel.cs` to `Launcher.Presentation/ViewModels/DownloadViewModel.cs`
- Move: `Launcher/ViewModels/GeneralSettingsOverlayViewModel.cs` to `Launcher.Presentation/ViewModels/GeneralSettingsOverlayViewModel.cs`
- Create: `Launcher.Presentation/Abstractions/IExternalLinkService.cs`
- Create: `Launcher.Presentation/Abstractions/IUserDialogService.cs`
- Create: `Launcher.Presentation/Abstractions/IUiDispatcher.cs`

- [ ] **Step 1: Write failing login view-model test**

```csharp
using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Presentation.ViewModels;

namespace Launcher.Tests.Presentation;

public sealed class LoginViewModelTests
{
    [Fact]
    public async Task LoginCommandShowsErrorForBlankCredentials()
    {
        var viewModel = new LoginViewModel(
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeLocalizationService());

        await viewModel.LoginCommand.ExecuteAsync(null);

        Assert.False(string.IsNullOrWhiteSpace(viewModel.ErrorMessage));
    }

    private sealed class FakeSignInUseCase : ISignInUseCase
    {
        public Task<ApplicationResult<AuthResult>> ExecuteAsync(SignInRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail("Auth.InvalidCredentials", "Invalid credentials."));
        }
    }

    private sealed class FakeAutoSignInUseCase : IAutoSignInUseCase
    {
        public Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Auto-login is disabled."));
        }
    }

    private sealed class FakeLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = new("en");
        public IReadOnlyList<CultureInfo> AvailableLanguages { get; } = [new("en")];
        public string this[string key] => GetString(key);
        public event EventHandler? LanguageChanged;

        public void SetLanguage(string cultureCode)
        {
            CurrentCulture = new CultureInfo(cultureCode);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string GetString(string key)
        {
            return key switch
            {
                "Login.InvalidCredentials" => "Invalid credentials.",
                "Login.LoggingIn" => "Logging in...",
                "Login.Login" => "Login",
                _ => $"[{key}]"
            };
        }

        public string GetString(string key, params object[] args)
        {
            return string.Format(GetString(key), args);
        }
    }
}
```

- [ ] **Step 2: Run presentation tests to verify they fail**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Presentation"
```

Expected: exit code non-zero until presentation files compile in the new project.

- [ ] **Step 3: Move view model files**

Run:

```powershell
New-Item -ItemType Directory -Force Launcher.Presentation\ViewModels, Launcher.Presentation\Abstractions
git mv Launcher\ViewModels\*.cs Launcher.Presentation\ViewModels\
```

- [ ] **Step 4: Update presentation namespaces**

Apply these mappings in moved view model files:

```text
namespace Launcher.ViewModels; -> namespace Launcher.Presentation.ViewModels;
using Launcher.Services.Interfaces; -> using Launcher.Application.Abstractions;
```

Use exact domain namespaces:

```text
DownloadProgress -> Launcher.Domain.Downloads
GameInfo, GameState, GameLanguageInfo -> Launcher.Domain.Game
LatestNewsInfo -> Launcher.Domain.News
LauncherSettings, LauncherTheme -> Launcher.Domain.Settings
```

- [ ] **Step 5: Create UI-facing abstractions**

Create `Launcher.Presentation/Abstractions/IExternalLinkService.cs`:

```csharp
namespace Launcher.Presentation.Abstractions;

public interface IExternalLinkService
{
    void Open(string url);
}
```

Create `Launcher.Presentation/Abstractions/IUserDialogService.cs`:

```csharp
namespace Launcher.Presentation.Abstractions;

public interface IUserDialogService
{
    void ShowInformation(string title, string message);
    void ShowWarning(string title, string message);
}
```

Create `Launcher.Presentation/Abstractions/IUiDispatcher.cs`:

```csharp
namespace Launcher.Presentation.Abstractions;

public interface IUiDispatcher
{
    void Invoke(Action action);
}
```

- [ ] **Step 6: Remove WPF dependencies from view models**

Replace `System.Windows.Application.Current.Dispatcher.Invoke(...)` calls with `IUiDispatcher.Invoke(...)`.

Replace direct external link calls from view models with `IExternalLinkService.Open(...)`.

Keep `PasswordBox` and window-closing logic in WPF code-behind; do not move those into presentation.

- [ ] **Step 7: Run presentation tests**

Run:

```powershell
dotnet test Launcher.Tests\Launcher.Tests.csproj --filter "FullyQualifiedName~Launcher.Tests.Presentation"
```

Expected: exit code `0`.

- [ ] **Step 8: Run full build**

Run:

```powershell
dotnet build Launcher.sln
```

Expected: exit code `0`.

- [ ] **Step 9: Commit presentation extraction**

```powershell
git add Launcher.Presentation Launcher.Tests Launcher
git commit -m "refactor: move view models to presentation"
```

## Task 9: Rename The WPF Project To Launcher.App And Recompose DI

**Files:**
- Move: `Launcher/**` to `Launcher.App/**`
- Rename: `Launcher.App/Launcher.csproj` to `Launcher.App/Launcher.App.csproj`
- Modify: `Launcher.sln`
- Modify: `Launcher.App/Launcher.App.csproj`
- Modify: `Launcher.App/App.xaml`
- Modify: `Launcher.App/App.xaml.cs`
- Modify: `Launcher.App/Program.cs`
- Modify: `Launcher.App/MainWindow.xaml`
- Modify: `Launcher.App/MainWindow.xaml.cs`
- Modify: `Launcher.App/Views/Windows/LoginWindow.xaml`
- Modify: `Launcher.App/Views/Windows/LoginWindow.xaml.cs`
- Modify: `Launcher.App/Views/Pages/HomePage.xaml`
- Modify: `Launcher.App/Views/Pages/HomePage.xaml.cs`
- Modify: `Launcher.App/Views/Pages/SettingsPage.xaml`
- Modify: `Launcher.App/Views/Pages/SettingsPage.xaml.cs`

- [ ] **Step 1: Move the WPF project folder**

Run:

```powershell
git mv Launcher Launcher.App
git mv Launcher.App\Launcher.csproj Launcher.App\Launcher.App.csproj
dotnet sln Launcher.sln remove Launcher\Launcher.csproj
dotnet sln Launcher.sln add Launcher.App\Launcher.App.csproj
```

Expected: all commands exit `0`.

- [ ] **Step 2: Replace `Launcher.App/Launcher.App.csproj`**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <UseWindowsForms>true</UseWindowsForms>
    <ApplicationHighDpiMode>PerMonitorV2</ApplicationHighDpiMode>
    <StartupObject>Launcher.App.Program</StartupObject>
    <ApplicationManifest>app.manifest</ApplicationManifest>
    <PublishSingleFile>true</PublishSingleFile>
    <EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>
    <IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\Launcher.Domain\Launcher.Domain.csproj" />
    <ProjectReference Include="..\Launcher.Application\Launcher.Application.csproj" />
    <ProjectReference Include="..\Launcher.Infrastructure\Launcher.Infrastructure.csproj" />
    <ProjectReference Include="..\Launcher.Presentation\Launcher.Presentation.csproj" />
  </ItemGroup>

  <ItemGroup>
    <Resource Include="..\images\*.png">
      <Link>images\%(Filename)%(Extension)</Link>
    </Resource>
    <Resource Include="..\images\login\*.png">
      <Link>images\login\%(Filename)%(Extension)</Link>
    </Resource>
    <Resource Include="..\images\launcher\*.png">
      <Link>images\launcher\%(Filename)%(Extension)</Link>
    </Resource>
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
    <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="10.0.0" />
    <PackageReference Include="Microsoft.Extensions.Hosting" Version="10.0.0" />
    <PackageReference Include="Microsoft.Extensions.Http" Version="10.0.0" />
    <PackageReference Include="WPF-UI" Version="4.1.0" />
  </ItemGroup>
</Project>
```

- [ ] **Step 3: Update WPF namespaces**

Use these mappings:

```text
x:Class="Launcher.App" -> x:Class="Launcher.App.App"
x:Class="Launcher.MainWindow" -> x:Class="Launcher.App.MainWindow"
x:Class="Launcher.Views.Windows.LoginWindow" -> x:Class="Launcher.App.Views.Windows.LoginWindow"
x:Class="Launcher.Views.Pages.HomePage" -> x:Class="Launcher.App.Views.Pages.HomePage"
x:Class="Launcher.Views.Pages.SettingsPage" -> x:Class="Launcher.App.Views.Pages.SettingsPage"
xmlns:loc="clr-namespace:Launcher.Core" -> xmlns:loc="clr-namespace:Launcher.App.Core"
namespace Launcher; -> namespace Launcher.App;
namespace Launcher.Views.Windows; -> namespace Launcher.App.Views.Windows;
namespace Launcher.Views.Pages; -> namespace Launcher.App.Views.Pages;
namespace Launcher.Core; -> namespace Launcher.App.Core;
using Launcher.ViewModels; -> using Launcher.Presentation.ViewModels;
using Launcher.Services.Interfaces; -> using Launcher.Application.Abstractions;
using Launcher.Services.Gameforge; -> using Launcher.Infrastructure.Gameforge;
```

Use exact domain namespaces in WPF code-behind:

```text
DownloadProgress -> Launcher.Domain.Downloads
GameInfo, GameState, GameLanguageInfo, LauncherLanguageInfo -> Launcher.Domain.Game
LatestNewsInfo -> Launcher.Domain.News
LauncherSettings, LauncherTheme -> Launcher.Domain.Settings
SocialLinksSettings -> Launcher.Domain.Social
```

Use exact infrastructure namespaces in WPF composition code:

```text
AuthGateway, CredentialStore, JwtTokenParser, WindowsProtectedDataProtector, HeartbeatClient -> Launcher.Infrastructure.Auth
BackblazeCloudStorage -> Launcher.Infrastructure.Storage
ConfigDatSettingsService, SettingsRepository, AppDataPathProvider -> Launcher.Infrastructure.Settings
DownloadService -> Launcher.Infrastructure.Downloads
GameService -> Launcher.Infrastructure.Game
GameforgeLauncherEmulator, GameforgeLauncherEmulatorFactory -> Launcher.Infrastructure.Gameforge
HwidService -> Launcher.Infrastructure.SystemInfo
LauncherUpdateService -> Launcher.Infrastructure.Updates
LocalizationService -> Launcher.Infrastructure.Localization
NewsService -> Launcher.Infrastructure.News
SocialLinksService -> Launcher.Infrastructure.Social
```

- [ ] **Step 4: Update `Program.cs` branding**

`Launcher.App/Program.cs` must use:

```csharp
using Launcher.Domain;
using Velopack;

namespace Launcher.App;

public static class Program
{
    private static Mutex? _singleInstanceMutex;

    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);

        _singleInstanceMutex = new Mutex(true, $"Global\\{ArcaneProduct.SingleInstanceMutexName}", out var isNewInstance);

        if (!isNewInstance)
        {
            System.Windows.MessageBox.Show(
                "Arcane launcher is already running.",
                ArcaneProduct.LauncherTitle,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            return;
        }

        try
        {
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        finally
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
    }
}
```

- [ ] **Step 5: Recompose DI in `App.xaml.cs`**

Register services from the new projects:

```csharp
services.AddSingleton<IAppDataPathProvider, AppDataPathProvider>();
services.AddSingleton<ISettingsRepository, SettingsRepository>();
services.AddSingleton<IProtectedDataProtector, WindowsProtectedDataProtector>();
services.AddSingleton<ICredentialStore, CredentialStore>();
services.AddSingleton<IAuthGateway, AuthGateway>();
services.AddSingleton<IHeartbeatClient, HeartbeatClient>();
services.AddSingleton<ILocalizationService, LocalizationService>();
services.AddSingleton<INewsService, NewsService>();
services.AddSingleton<IConfigDatSettingsService, ConfigDatSettingsService>();
services.AddSingleton<ISocialLinksService, SocialLinksService>();
services.AddSingleton<ICloudStorageService, BackblazeCloudStorage>();
services.AddSingleton<IDownloadService, DownloadService>();
services.AddSingleton<IGameforgeLauncherEmulatorFactory, GameforgeLauncherEmulatorFactory>();
services.AddSingleton<IGameService, GameService>();
services.AddSingleton<ILauncherUpdateService, LauncherUpdateService>();

services.AddSingleton<SignInUseCase>();
services.AddSingleton<AutoSignInUseCase>();
services.AddSingleton<SignOutUseCase>();
services.AddSingleton<InitializeHomeUseCase>();
services.AddSingleton<PlayGameUseCase>();
services.AddSingleton<SaveSettingsUseCase>();
services.AddSingleton<CheckLauncherUpdateUseCase>();

services.AddSingleton<MainViewModel>();
services.AddSingleton<HomeViewModel>();
services.AddSingleton<SettingsViewModel>();
services.AddTransient<LoginViewModel>();
services.AddTransient<DownloadViewModel>();

services.AddSingleton<MainWindow>();
services.AddSingleton<HomePage>();
services.AddSingleton<SettingsPage>();
services.AddTransient<LoginWindow>();
```

Use concrete namespaces from the new project files.

- [ ] **Step 6: Build the relocated WPF app**

Run:

```powershell
dotnet build Launcher.sln
```

Expected: exit code `0`.

- [ ] **Step 7: Run all tests**

Run:

```powershell
dotnet test Launcher.sln
```

Expected: exit code `0`.

- [ ] **Step 8: Commit WPF relocation**

```powershell
git add Launcher.sln Launcher.App Launcher.Domain Launcher.Application Launcher.Infrastructure Launcher.Presentation Launcher.Tests
git commit -m "refactor: split wpf app project"
```

## Task 10: Remove Tracked MythicTale References And Verify Visual Parity

**Files:**
- Modify: `README.md`
- Modify: `Launcher.App/**/*.xaml`
- Modify: `Launcher.App/**/*.cs`
- Modify: `Launcher.Domain/**/*.cs`
- Modify: `Launcher.Application/**/*.cs`
- Modify: `Launcher.Infrastructure/**/*.cs`
- Modify: `Launcher.Presentation/**/*.cs`
- Modify: `Launcher.Infrastructure/social_links.json`
- Modify: `Launcher.Infrastructure/Resources/Localization/*.json`

- [ ] **Step 1: Search tracked files for old brand references**

Run:

```powershell
git grep -n -i "mythictale"
```

Expected: matches are either real references needing replacement or private legacy migration constants in `Launcher.Infrastructure/Settings/AppDataPathProvider.cs` and tests that intentionally create legacy paths.

- [ ] **Step 2: Replace user-facing brand references with Arcane**

Apply these replacements in tracked user-facing files:

```text
MythicTale Launcher -> Arcane launcher
MythicTale launcher -> Arcane launcher
MythicTale -> Arcane
mythictale.com -> arcane.to
```

Keep these exact legacy references only:

```text
Launcher.Infrastructure/Settings/AppDataPathProvider.cs: private const string LegacyCompanyFolderName = "MythicTale";
Launcher.Tests/**: legacy path setup strings that prove migration behavior.
docs/superpowers/specs/2026-05-01-arcane-launcher-refactor-design.md: approved legacy migration design context.
docs/superpowers/plans/2026-05-01-arcane-launcher-refactor.md: implementation plan context.
```

- [ ] **Step 3: Update README**

Change the top heading and description to:

```markdown
# Arcane Launcher

A modern game launcher built with WPF and .NET 8 for downloading, updating, and launching game clients with Gameforge-style authentication.
```

Change default local app data and install-path mentions to Arcane. Keep deployment commands intact.

- [ ] **Step 4: Verify old brand references are limited to approved legacy migration context**

Run:

```powershell
git grep -n -i "mythictale"
```

Expected: only the approved legacy migration/design/plan references listed in Step 2 remain.

- [ ] **Step 5: Run full automated verification**

Run:

```powershell
dotnet build Launcher.sln
dotnet test Launcher.sln
```

Expected: both commands exit `0`.

- [ ] **Step 6: Run the WPF app for manual visual verification**

Run:

```powershell
dotnet run --project Launcher.App\Launcher.App.csproj
```

Expected:

- login window opens at the same visual size and layout as before
- login image assets load
- username, password, remember-me, auto-login, register, login, close, and social buttons remain visually positioned as before
- successful login opens the main launcher
- main launcher background, account menu, settings button, close button, news area, progress bar, and play button match the current design
- settings overlay opens with the same dimensions, blur, tabs, controls, save button, and default button
- language switching updates visible strings
- minimizing to tray and close behavior remain functional

- [ ] **Step 7: Commit branding and verification cleanup**

```powershell
git add README.md Launcher.App Launcher.Domain Launcher.Application Launcher.Infrastructure Launcher.Presentation Launcher.Tests docs
git commit -m "refactor: complete arcane launcher restructure"
```

## Final Verification Before Handoff

- [ ] **Step 1: Confirm branch status**

Run:

```powershell
git status --short --branch
```

Expected: no uncommitted changes.

- [ ] **Step 2: Confirm automated checks**

Run:

```powershell
dotnet build Launcher.sln
dotnet test Launcher.sln
```

Expected: both commands exit `0`.

- [ ] **Step 3: Confirm brand cleanup**

Run:

```powershell
git grep -n -i "mythictale"
```

Expected: only legacy migration constants and approved documentation references remain.

- [ ] **Step 4: Record manual visual parity result**

Add a short note to the final implementation response with:

```text
Manual visual parity checked: login window, main launcher, account dropdown, settings overlay, language switch, tray behavior.
```

If a manual UI check cannot be run, state that it was not run and list the exact automated checks that passed.
