using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Launcher.Application.Abstractions;

namespace Launcher.Infrastructure.Localization;

public class LocalizationService : ILocalizationService
{
    private readonly Dictionary<string, Dictionary<string, string>> _translations;

    public LocalizationService()
    {
        _translations = new Dictionary<string, Dictionary<string, string>>();
        LoadEmbeddedTranslations();

        // Try to match system language, fallback to English
        var systemLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        CurrentCulture = _translations.ContainsKey(systemLang)
            ? new CultureInfo(systemLang)
            : new CultureInfo("en");
    }

    private LocalizationService(
        Dictionary<string, Dictionary<string, string>> translations,
        string cultureCode)
    {
        _translations = translations;
        CurrentCulture = new CultureInfo(cultureCode);
    }

    public static LocalizationService FromDictionaries(
        Dictionary<string, Dictionary<string, string>> translations,
        string cultureCode)
    {
        return new LocalizationService(translations, cultureCode);
    }

    public event EventHandler? LanguageChanged;

    public CultureInfo CurrentCulture { get; private set; }

    // Same languages as the game client: EN, DE, FR, PL, ES, CZ, IT, TR
    public IReadOnlyList<CultureInfo> AvailableLanguages { get; } = new List<CultureInfo>
    {
        new("en"),
        new("de"),
        new("fr"),
        new("pl"),
        new("es"),
        new("cs"),
        new("it"),
        new("tr")
    };

    public string this[string key] => GetString(key);

    public void SetLanguage(string cultureCode)
    {
        if (_translations.ContainsKey(cultureCode))
        {
            CurrentCulture = new CultureInfo(cultureCode);
            LanguageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string GetString(string key)
    {
        var langCode = CurrentCulture.TwoLetterISOLanguageName;

        // Try current language
        if (_translations.TryGetValue(langCode, out var langDict) &&
            langDict.TryGetValue(key, out var value))
            return value;

        // Fallback to English
        if (_translations.TryGetValue("en", out var enDict) &&
            enDict.TryGetValue(key, out var enValue))
            return enValue;

        // Return key if not found
        return $"[{key}]";
    }

    public string GetString(string key, params object[] args)
    {
        var template = GetString(key);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }

    private void LoadEmbeddedTranslations()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceNames = assembly.GetManifestResourceNames()
            .Where(n => n.Contains("Resources.Localization.") && n.EndsWith(".json"));

        foreach (var resourceName in resourceNames)
        {
            var parts = resourceName.Split('.');
            if (parts.Length < 2)
                continue;

            var langCode = parts[^2];

            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream == null) continue;

            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();

            var translations = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (translations != null) _translations[langCode] = translations;
        }
    }
}
