using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Markup;
using Launcher.Application.Abstractions;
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
        if (System.Windows.Application.Current?.TryFindResource(typeof(LocalizationSource)) is not LocalizationSource source)
            return $"[{Key}]";

        var binding = new WpfBinding($"[{Key}]")
        {
            Source = source,
            Mode = BindingMode.OneWay
        };

        return binding.ProvideValue(serviceProvider);
    }
}

/// <summary>
///     Application resource shared by XAML bindings. A language change refreshes each indexed value.
/// </summary>
public sealed class LocalizationSource : INotifyPropertyChanged, IDisposable
{
    private readonly ILocalizationService _service;

    public LocalizationSource(ILocalizationService service)
    {
        _service = service;
        _service.LanguageChanged += OnLanguageChanged;
    }

    public string this[string key] => _service.GetString(key);

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnLanguageChanged(object? sender, EventArgs e) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(WpfBinding.IndexerName));

    public void Dispose() => _service.LanguageChanged -= OnLanguageChanged;
}
