using Wpf.Ui.Abstractions;

namespace Launcher.App.Core;

/// <summary>
///     Service that provides page instances for navigation.
///     Required by WPF-UI NavigationService.
/// </summary>
public class PageService : INavigationViewPageProvider
{
    private readonly IServiceProvider _serviceProvider;

    public PageService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    public object? GetPage(Type pageType)
    {
        return _serviceProvider.GetService(pageType);
    }
}