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
