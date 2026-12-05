using Launcher.Presentation.Abstractions;

namespace Launcher.App.Core;

public sealed class WpfExternalLinkService : IExternalLinkService
{
    public void Open(string url)
    {
        ExternalLinkHelper.Open(url);
    }
}