using System.Diagnostics;
using Launcher.Updater.Packages;

namespace Launcher.Updater;

internal static class Program
{
    private static int Main(string[] args)
    {
        UpdateLog.Initialize();
        try
        {
            var options = UpdateOptions.Parse(args);
            UpdateLog.Write($"Updater started for launcher {options.Version}; target={options.TargetDirectory}");
            WaitForLauncher(options.WaitProcessId);
            UpdatePackageInstaller.Apply(options);
            UpdateLog.Write("Launcher update completed successfully.");
            return 0;
        }
        catch (Exception ex)
        {
            UpdateLog.Write($"Launcher update failed: {ex}");
            return 1;
        }
    }

    private static void WaitForLauncher(int processId)
    {
        if (processId <= 0)
            return;

        try
        {
            using var process = Process.GetProcessById(processId);
            if (!process.WaitForExit(120_000))
                throw new TimeoutException($"Launcher process {processId} did not exit within 120 seconds.");
        }
        catch (ArgumentException)
        {
            // It already exited between the handoff and this lookup.
        }
    }
}
