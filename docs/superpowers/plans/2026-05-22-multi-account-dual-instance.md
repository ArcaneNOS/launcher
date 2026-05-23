# Multi-Account Dual-Instance Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add permanent saved account slots and support two simultaneous authenticated game clients.

**Architecture:** Store account metadata in settings and DPAPI-protected account credentials in infrastructure. Track active game sessions in `GameService`, and replace per-launch named-pipe ownership with a shared Gameforge session broker keyed by `_TNT_SESSION_ID`.

**Tech Stack:** .NET 8 WPF, CommunityToolkit.Mvvm, xUnit, Windows DPAPI, Windows named pipes.

---

## File Structure

- Modify `Launcher.Domain/Settings/LauncherSettings.cs`: add selected account id and saved account metadata.
- Create `Launcher.Domain/Accounts/LauncherAccountProfile.cs`: non-secret saved account metadata.
- Modify `Launcher.Application/Auth/SavedCredentials.cs`: include account id, display name, and optional numeric account id.
- Modify `Launcher.Application/Auth/AuthResult.cs`: include launcher account id for saved slots.
- Modify `Launcher.Application/Auth/SignInRequest.cs`: allow forced saving and optional existing account id.
- Modify `Launcher.Application/Abstractions/ICredentialStore.cs`: add account-list, account-targeted load, upsert, and remove APIs while preserving legacy single-account compatibility.
- Modify `Launcher.Infrastructure/Auth/CredentialStore.cs`: migrate `.credentials` to `.accounts`, save/load account lists.
- Modify `Launcher.Application/Auth/SignInUseCase.cs`, `AutoSignInUseCase.cs`, and `LoadSavedCredentialsUseCase.cs`: use selected account slots.
- Modify `Launcher.App/Core/AuthenticationSession.cs`: store account id and numeric account id.
- Modify `Launcher.Application/Abstractions/IGameService.cs`, `Launcher.Application/Game/PlayGameUseCase.cs`, and `Launcher.Infrastructure/Game/GameService.cs`: support launch capacity and tracked sessions.
- Create `Launcher.Infrastructure/Gameforge/GameforgeSessionRegistry.cs`: thread-safe token/account registry keyed by session id.
- Create `Launcher.Infrastructure/Gameforge/GameforgeJsonRpcHandler.cs`: deterministic JSON-RPC routing for tests and pipe handling.
- Create `Launcher.Infrastructure/Gameforge/GameforgePipeServerHost.cs`: shared concurrent named-pipe host.
- Modify `Launcher.Infrastructure/Gameforge/GameforgeLauncherEmulator.cs` and factory: register a launch session instead of owning the pipe listener.
- Modify `Launcher.App/MainWindow.xaml` and `.xaml.cs`: add saved-account dropdown rows and `Add account`.
- Modify localization JSON files: add account dropdown labels.
- Add tests under `Launcher.Tests/Application`, `Launcher.Tests/Infrastructure`, and `Launcher.Tests/App`.

## Tasks

### Task 1: Account Storage Tests

- [ ] Add failing tests in `Launcher.Tests/Infrastructure/CredentialStoreTests.cs` proving legacy `.credentials` migrates into `LoadAllAsync`, account upsert persists multiple records, and account removal deletes one record.
- [ ] Run `dotnet test Launcher.Tests/Launcher.Tests.csproj --filter CredentialStoreTests` and confirm the new tests fail because the APIs do not exist.
- [ ] Add account profile/credential models and implement `.accounts` DPAPI persistence.
- [ ] Run the focused credential tests and confirm they pass.

### Task 2: Auth Use Case Tests

- [ ] Add failing tests in `Launcher.Tests/Application/SignInUseCaseTests.cs` and `Launcher.Tests/Application/AutoSignInUseCaseTests.cs` proving sign-in saves an account profile, selects it, and auto sign-in can target a selected account id.
- [ ] Run focused auth tests and confirm expected compile/test failures.
- [ ] Update auth use cases and settings metadata handling.
- [ ] Run focused auth tests and confirm they pass.

### Task 3: Gameforge Broker Tests

- [ ] Add failing tests in `Launcher.Tests/Infrastructure/GameforgeSessionRegistryTests.cs` proving JSON-RPC requests route to the correct account after `ClientLibrary.initSession`.
- [ ] Run focused tests and confirm the handler/registry APIs are missing.
- [ ] Implement `GameforgeSessionRegistry`, `GameforgeJsonRpcHandler`, and `GameforgePipeServerHost`.
- [ ] Update the emulator factory/session object to use the shared broker.
- [ ] Run focused Gameforge tests and confirm they pass.

### Task 4: Game Launch Tests

- [ ] Add failing tests in `Launcher.Tests/Application/GameUseCaseTests.cs` proving `GameState.Running` can launch a second account when capacity remains and fails when capacity is full.
- [ ] Add focused tests for a small launch-session tracker proving max two sessions and duplicate account prevention.
- [ ] Run focused tests and confirm expected failures.
- [ ] Update `IGameService`, `PlayGameUseCase`, and `GameService`.
- [ ] Run focused game tests and confirm they pass.

### Task 5: WPF Integration

- [ ] Update `AuthenticationSession` and login success plumbing to carry the launcher account id.
- [ ] Add account dropdown controls using existing themed assets and code-behind-generated rows.
- [ ] Add localized account labels to all localization JSON files.
- [ ] Ensure `HomePage.xaml` shows the start button while `GameState.Running` if launch capacity remains.
- [ ] Run app/XAML tests and fix any name or binding regressions.

### Task 6: Final Verification

- [ ] Run `dotnet test Launcher.sln`.
- [ ] Inspect `git diff --check`.
- [ ] Confirm SDK was not modified unless runtime evidence requires it.
