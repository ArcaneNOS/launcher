using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Markup;
using Launcher.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using WpfBinding = System.Windows.Data.Binding;

namespace Launcher.App.Core;

/// <summary>
///     XAML markup extension for localized strings with dynamic updates.
///     Usage: Text="{loc:Loc Key=Home.Play}"
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrEmpty(Key))
            return "[NO KEY]";

        // At design time, return the key
        if (App.Services == null)
            return $"[{Key}]";

        // Create a binding to the LocalizationSource singleton
        var binding = new WpfBinding($"[{Key}]")
        {
            Source = LocalizationSource.Instance,
            Mode = BindingMode.OneWay
        };

        return binding.ProvideValue(serviceProvider);
    }
}

/// <summary>
///     Singleton source for localized strings that supports INotifyPropertyChanged.
///     When the language changes, all bindings are automatically updated.
/// </summary>
public class LocalizationSource : INotifyPropertyChanged
{
    private static LocalizationSource? _instance;
    private ILocalizationService? _localizationService;

    private LocalizationSource()
    {
    }

    public static LocalizationSource Instance => _instance ??= new LocalizationSource();

    public string this[string key]
    {
        get
        {
            EnsureService();
            return _localizationService?.GetString(key) ?? $"[{key}]";
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void EnsureService()
    {
        if (_localizationService != null) return;

        _localizationService = App.Services?.GetService<ILocalizationService>();
        if (_localizationService != null)
            _localizationService.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        // Notify that all indexed properties have changed
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(WpfBinding.IndexerName));
    }
}

/// <summary>
///     Static accessor for localization in code-behind and ViewModels.
/// </summary>
public static class Loc
{
    private static ILocalizationService? _service;

    public static ILocalizationService Service
    {
        get
        {
            _service ??= App.Services?.GetService<ILocalizationService>();
            return _service!;
        }
    }

    public static string Get(string key)
    {
        return Service?.GetString(key) ?? $"[{key}]";
    }

    public static string Get(string key, params object[] args)
    {
        return Service?.GetString(key, args) ?? $"[{key}]";
    }
}
