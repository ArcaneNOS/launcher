using System.Diagnostics;

namespace Launcher.App.Core;

public static class ExternalLinkHelper
{
    public static void Open(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore failures (no default browser, policy restrictions, etc.).
        }
    }
}
