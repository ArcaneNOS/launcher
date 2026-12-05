namespace Launcher.Infrastructure.Auth;

public interface IProtectedDataProtector
{
    byte[] Protect(byte[] plainBytes);
    byte[] Unprotect(byte[] protectedBytes);
}
