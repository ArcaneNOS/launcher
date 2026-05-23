namespace Launcher.Application.Abstractions;

public interface IAuthTokenValidator
{
    bool IsExpired(string? token);

    bool ShouldRefresh(string? token) => IsExpired(token);
}
