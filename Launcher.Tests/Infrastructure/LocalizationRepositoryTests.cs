using Launcher.Infrastructure.Localization;

namespace Launcher.Tests.Infrastructure;

public sealed class LocalizationRepositoryTests
{
    private static readonly string[] SecondAccountKeys =
    [
        "Home.CreateSecondAccount",
        "Home.PlayLinkedAccount",
        "Home.CreateSecondAccountTitle",
        "Home.CreateSecondAccountPrompt"
    ];

    private static readonly string[] LoginErrorKeys =
    [
        "Login.AccountBanned",
        "Login.AccountInactive",
        "Login.SessionCreateFailed",
        "Login.Unauthorized"
    ];

    private static readonly string[] LockedSettingsKeys =
    [
        "Main.Settings.DownloadFirst"
    ];

    [Fact]
    public void MissingCurrentLanguageKeyFallsBackToEnglish()
    {
        var service = LocalizationService.FromDictionaries(
            new Dictionary<string, Dictionary<string, string>>
            {
                ["en"] = new() { ["AppTitle"] = "Arcane launcher" },
                ["fr"] = new()
            },
            "fr");

        Assert.Equal("Arcane launcher", service.GetString("AppTitle"));
    }

    [Fact]
    public void MissingAllLanguagesReturnsBracketedKey()
    {
        var service = LocalizationService.FromDictionaries(
            new Dictionary<string, Dictionary<string, string>>
            {
                ["en"] = new()
            },
            "en");

        Assert.Equal("[Missing.Key]", service.GetString("Missing.Key"));
    }

    [Fact]
    public void SecondAccountHomeStringsAreLocalizedForSupportedNonEnglishLanguages()
    {
        var service = new LocalizationService();

        service.SetLanguage("en");
        var englishValues = SecondAccountKeys.ToDictionary(key => key, service.GetString);

        foreach (var culture in service.AvailableLanguages.Where(culture => culture.TwoLetterISOLanguageName != "en"))
        {
            service.SetLanguage(culture.TwoLetterISOLanguageName);

            foreach (var key in SecondAccountKeys)
            {
                Assert.NotEqual(englishValues[key], service.GetString(key));
            }
        }
    }

    [Fact]
    public void LoginErrorStringsArePresentForSupportedLanguages()
    {
        var service = new LocalizationService();

        foreach (var culture in service.AvailableLanguages)
        {
            service.SetLanguage(culture.TwoLetterISOLanguageName);

            foreach (var key in LoginErrorKeys)
            {
                var value = service.GetString(key);

                Assert.False(string.IsNullOrWhiteSpace(value));
                Assert.NotEqual($"[{key}]", value);
            }
        }
    }

    [Fact]
    public void LockedSettingsStringsArePresentForSupportedLanguages()
    {
        var service = new LocalizationService();

        foreach (var culture in service.AvailableLanguages)
        {
            service.SetLanguage(culture.TwoLetterISOLanguageName);

            foreach (var key in LockedSettingsKeys)
            {
                var value = service.GetString(key);

                Assert.False(string.IsNullOrWhiteSpace(value));
                Assert.NotEqual($"[{key}]", value);
            }
        }
    }
}
