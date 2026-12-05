using System.Windows;
using Launcher.App.Views.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace Launcher.App.Core;

public sealed class LoginDialog(IServiceScopeFactory scopes)
{
    public bool Show(bool suppressAutoLogin, Window? owner = null, bool rememberAccount = false)
    {
        using var scope = scopes.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<LoginWindow>();
        window.Owner = owner;
        window.SuppressAutoLogin = suppressAutoLogin;
        window.ForceRememberAccount = rememberAccount;
        return window.ShowDialog() == true;
    }
}
