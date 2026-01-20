using System.Globalization;

namespace Launcher.Services.Interfaces;

public interface ILocalizationService
{
    CultureInfo CurrentCulture { get; }
    IReadOnlyList<CultureInfo> AvailableLanguages { get; }

    string this[string key] { get; }
    event EventHandler? LanguageChanged;

    void SetLanguage(string cultureCode);
    string GetString(string key);
    string GetString(string key, params object[] args);
}