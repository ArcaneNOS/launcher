namespace Launcher.Tests.App;

public sealed class MainWindowCloseBehaviorTests
{
    [Fact]
    public void ClosingMainWindowWhileGameIsRunningMinimizesToTrayInsteadOfShowingWarning()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Launcher.App", "MainWindow.xaml.cs"));
        var closingMethod = ExtractMethod(source, "private void OnClosing");

        Assert.Contains("if (IsGameRunning())", closingMethod);
        Assert.Contains("e.Cancel = true;", closingMethod);
        Assert.Contains("HideToTray();", closingMethod);
        Assert.DoesNotContain("Main.Warning.CloseGameBeforeClosing", closingMethod);
    }

    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Could not find method signature: {signature}");

        var nextMethod = source.IndexOf("\n    private void CloseButton_Click", start, StringComparison.Ordinal);
        Assert.True(nextMethod > start, "Could not find end of OnClosing method.");

        return source[start..nextMethod];
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Launcher.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }
}
