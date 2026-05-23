# Arcane Launcher Multi-Account Dual-Instance Design

## Goal

Add permanent saved account slots to the Arcane launcher and allow up to two authenticated game clients to run at the same time.

## Current Behavior

The launcher stores one DPAPI-protected credential record, keeps one active authentication session, starts one Gameforge emulator instance, and blocks launch if a game process with the configured executable name is already running. The home page also treats `GameState.Running` as a non-launchable state, so a second client cannot be started from the normal flow.

## User Experience

The existing account dropdown remains the entry point. It will show the current account, saved account rows, and an `Add account` action using the same themed login window. Adding an account authenticates it once, saves it permanently, selects it, and returns to the launcher. To launch two clients, the user launches one account, switches to the other saved account in the dropdown, then presses the existing start button again. The launcher caps running game clients at two.

The launcher visual theme remains unchanged: no generated bitmap asset is required, and the added controls reuse the existing dropdown background, button imagery, colors, and font choices.

## Account Storage

Credentials move from the old single `.credentials` file to a DPAPI-protected `.accounts` list. Each account record stores:

- a stable launcher account id
- login username
- display account name
- optional server account id
- password

The public settings JSON stores non-secret account metadata only, plus the selected account id. On first load, the old `.credentials` file is migrated into the new account list so existing users keep their saved login.

## Authentication Flow

`SignInUseCase` upserts the authenticated account slot when credentials should be remembered. `AutoSignInUseCase` can re-authenticate a specific saved account by id and falls back to the selected account for startup auto-login. `AuthenticationSession` carries the selected account id, display name, token, and optional server account id.

## Launch Flow

`GameService` tracks multiple active launch sessions instead of one `_gameProcess` and one `_launcherEmulator`. It removes the process-name singleton block and enforces:

- maximum two running game sessions
- no duplicate launch for the same launcher account while that account already has a running client
- `GameState.Running` while at least one tracked client is still alive
- `GameState.Ready` after the last tracked client exits

`PlayGameUseCase` accepts the selected account id and allows launch from `GameState.Ready` or `GameState.Running` when the service still has launch capacity.

## Gameforge Emulation

The Gameforge named pipe becomes a shared broker. Each launch registers a session id with its token and account name. The game process receives its session id through `_TNT_SESSION_ID`. When the client connects to the pipe, the broker binds the connection to the requested session id and answers JSON-RPC requests with that account's token and name.

This avoids two launcher-side emulators fighting over the same `GameforgeClientJSONRPC` pipe.

## SDK

No SDK code change is planned unless runtime verification proves a per-process SDK issue. The SDK appears process-local and does not contain an obvious global single-instance guard for this behavior.

## Verification

Focused tests cover:

- legacy single credential migration into account slots
- sign-in creating/updating account metadata and credentials
- auto sign-in targeting a selected account
- Gameforge JSON-RPC session routing by `_TNT_SESSION_ID`
- game launch capacity and duplicate-account prevention
- play use case allowing the second launch from `GameState.Running`

Final verification runs `dotnet test Launcher.sln`.
