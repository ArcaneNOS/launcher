using System.Globalization;

namespace Launcher.Models;

/// <summary>
///     Represents a launcher UI language with proper display name formatting.
/// </summary>
public class LauncherLanguageInfo
{
    public LauncherLanguageInfo(CultureInfo culture)
    {
        Culture = culture;
        // Capitalize the first letter of the native name
        var nativeName = culture.NativeName;
        DisplayName = char.ToUpper(nativeName[0]) + nativeName[1..];
    }

    public CultureInfo Culture { get; }
    public string DisplayName { get; }

    public override string ToString()
    {
        return DisplayName;
    }
}