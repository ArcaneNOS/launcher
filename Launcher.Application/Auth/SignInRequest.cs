namespace Launcher.Application.Auth;

public sealed record SignInRequest(
    string Username,
    string Password,
    bool RememberMe,
    bool AutoLogin,
    string? AccountSlotId = null,
    bool ForceRemember = false);
