using System.Globalization;
using Launcher.Application.Abstractions;
using Launcher.Application.Auth;
using Launcher.Application.Common;
using Launcher.Presentation.ViewModels;

namespace Launcher.Tests.Presentation;

public sealed class LoginViewModelTests
{
    [Fact]
    public async Task LoginCommandShowsErrorForBlankCredentials()
    {
        var viewModel = new LoginViewModel(
            new FakeSignInUseCase(),
            new FakeAutoSignInUseCase(),
            new FakeLocalizationService());

        await viewModel.LoginCommand.ExecuteAsync(null);

        Assert.False(string.IsNullOrWhiteSpace(viewModel.ErrorMessage));
    }

    private sealed class FakeSignInUseCase : ISignInUseCase
    {
        public Task<ApplicationResult<AuthResult>> ExecuteAsync(SignInRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail("Auth.InvalidCredentials", "Invalid credentials."));
        }
    }

    private sealed class FakeAutoSignInUseCase : IAutoSignInUseCase
    {
        public Task<ApplicationResult<AuthResult>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApplicationResult<AuthResult>.Fail("Auth.AutoLoginDisabled", "Auto-login is disabled."));
        }
    }

    private sealed class FakeLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = new("en");
        public IReadOnlyList<CultureInfo> AvailableLanguages { get; } = [new("en")];
        public string this[string key] => GetString(key);
        public event EventHandler? LanguageChanged;

        public void SetLanguage(string cultureCode)
        {
            CurrentCulture = new CultureInfo(cultureCode);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }

        public string GetString(string key)
        {
            return key switch
            {
                "Login.InvalidCredentials" => "Invalid credentials.",
                "Login.LoggingIn" => "Logging in...",
                "Login.Login" => "Login",
                _ => $"[{key}]"
            };
        }

        public string GetString(string key, params object[] args)
        {
            return string.Format(GetString(key), args);
        }
    }
}
