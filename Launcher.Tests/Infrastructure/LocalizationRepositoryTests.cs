using Launcher.Infrastructure.Localization;

namespace Launcher.Tests.Infrastructure;

public sealed class LocalizationRepositoryTests
{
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
}
