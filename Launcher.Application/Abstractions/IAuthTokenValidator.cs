namespace Launcher.Application.Abstractions;

public interface IAuthTokenValidator
{
    bool IsExpired(string? token);
}
