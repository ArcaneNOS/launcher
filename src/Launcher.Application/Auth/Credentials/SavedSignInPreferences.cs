namespace Launcher.Application.Auth;

public sealed record SavedSignInPreferences(
    SavedCredentials Credentials,
    bool AutoLoginEnabled);
