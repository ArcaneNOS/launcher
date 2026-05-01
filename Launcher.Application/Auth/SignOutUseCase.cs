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
