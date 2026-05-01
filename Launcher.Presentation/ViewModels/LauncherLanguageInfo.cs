using System.Globalization;

namespace Launcher.Presentation.ViewModels;

public sealed class LauncherLanguageInfo
{
    public LauncherLanguageInfo(CultureInfo culture)
    {
        Culture = culture;
        var nativeName = culture.NativeName;
        DisplayName = char.ToUpper(nativeName[0], culture) + nativeName[1..];
    }

    public CultureInfo Culture { get; }
    public string DisplayName { get; }

    public override string ToString()
    {
        return DisplayName;
    }
}
