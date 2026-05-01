using Launcher.Application.Auth;
using Launcher.Domain.Game;

namespace Launcher.Application.Game;

public sealed record PlayGameResult(
    GameInfo GameInfo,
    AuthResult? RefreshedAuthentication);
