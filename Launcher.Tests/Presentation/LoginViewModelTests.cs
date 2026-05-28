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
            new FakeLoadSavedCredentialsUseCase(),
            new FakeLocalizationService());

        await viewModel.LoginCommand.ExecuteAsync(null);

        Assert.False(string.IsNullOrWhiteSpace(viewModel.ErrorMessage));
    }

    [Fact]
    public async Task InitializePrefillsSavedCredentialsWithoutAutoLogin()
    {
        var viewModel = new LoginViewModel(
            new FakeSignInUseCase(),
            new FakeLoadSavedCredentialsUseCase("erwann", "secret", autoLoginEnabled: false),
            new FakeLocalizationService());

        await viewModel.InitializeAsync();

        Assert.Equal("erwann", viewModel.Username);
        Assert.Equal("secret", viewModel.Password);
        Assert.True(viewModel.RememberMe);
        Assert.False(viewModel.AutoLogin);
        Assert.False(viewModel.IsLoggedIn);
    }

    [Fact]
    public async Task InitializeSuppressedAutoLoginDoesNotAuthenticate()
    {
        var viewModel = new LoginViewModel(
            new FakeSignInUseCase(),
            new FakeLoadSavedCredentialsUseCase("erwann", "secret", autoLoginEnabled: true),
            new FakeLocalizationService());

        await viewModel.InitializeAsync(suppressAutoLogin: true);

        Assert.Equal("erwann", viewModel.Username);
        Assert.Equal("secret", viewModel.Password);
        Assert.True(viewModel.AutoLogin);
        Assert.False(viewModel.IsLoggedIn);
    }

    [Fact]
    public async Task LoginCommandTreatsRememberMeAsAutoLogin()
    {
        var signIn = new FakeSignInUseCase(AuthResult.Successful("token", "Erwann", 42));
        var viewModel = new LoginViewModel(
            signIn,
            new FakeLoadSavedCredentialsUseCase(),
            new FakeLocalizationService())
        {
            Username = "erwann",
            Password = "secret",
            RememberMe = true,
            AutoLogin = false
        };

        await viewModel.LoginCommand.ExecuteAsync(null);

        Assert.NotNull(signIn.Request);
        Assert.True(signIn.Request.RememberMe);
        Assert.True(signIn.Request.AutoLogin);
        Assert.True(viewModel.IsLoggedIn);
    }

    [Fact]
    public async Task LoginCommandLocalizesBannedAccountError()
    {
        var viewModel = new LoginViewModel(
            new FakeSignInUseCase(AuthResult.Failed("Auth.AccountBanned", "Account is banned")),
            new FakeLoadSavedCredentialsUseCase(),
            new FakeLocalizationService())
        {
            Username = "erwann",
            Password = "secret"
        };

        await viewModel.LoginCommand.ExecuteAsync(null);

        Assert.Equal("This account is banned.", viewModel.ErrorMessage);
    }

    private sealed class FakeSignInUseCase : ISignInUseCase
    {
        private readonly AuthResult _result;

        public FakeSignInUseCase()
            : this(AuthResult.Failed("Auth.InvalidCredentials", "Invalid credentials."))
        {
        }

        public FakeSignInUseCase(AuthResult result)
        {
            _result = result;
        }

        public SignInRequest? Request { get; private set; }

        public Task<ApplicationResult<AuthResult>> ExecuteAsync(SignInRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(
                _result.Success
                    ? ApplicationResult<AuthResult>.Ok(_result)
                    : ApplicationResult<AuthResult>.Fail(
                        _result.ErrorCode ?? "Auth.InvalidCredentials",
                        _result.ErrorMessage ?? "Invalid credentials."));
        }
    }

    private sealed class FakeLoadSavedCredentialsUseCase : ILoadSavedCredentialsUseCase
    {
        private readonly string? _username;
        private readonly string? _password;
        private readonly bool _autoLoginEnabled;

        public FakeLoadSavedCredentialsUseCase()
        {
        }

        public FakeLoadSavedCredentialsUseCase(string username, string password, bool autoLoginEnabled)
        {
            _username = username;
            _password = password;
            _autoLoginEnabled = autoLoginEnabled;
        }

        public Task<ApplicationResult<SavedSignInPreferences>> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            if (_username is null || _password is null)
            {
                return Task.FromResult(
                    ApplicationResult<SavedSignInPreferences>.Fail(
                        "Auth.NoSavedCredentials",
                        "No saved credentials are available."));
            }

            return Task.FromResult(
                ApplicationResult<SavedSignInPreferences>.Ok(
                    new SavedSignInPreferences(
                        new SavedCredentials(_username, _password),
                        _autoLoginEnabled)));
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
                "Login.AccountBanned" => "This account is banned.",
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
