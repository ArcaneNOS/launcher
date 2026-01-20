namespace Launcher.Models;

/// <summary>
///     Represents a game language with its code and display name.
/// </summary>
public record GameLanguageInfo(int Code, string Name, string NativeName)
{
    /// <summary>
    ///     Available game languages for NosTale.
    /// </summary>
    public static readonly GameLanguageInfo[] AvailableLanguages =
    [
        new(0, "English", "English"),
        new(1, "German", "Deutsch"),
        new(2, "French", "Français"),
        new(3, "Polish", "Polski"),
        new(4, "Spanish", "Español"),
        new(5, "Czech", "Čeština"),
        new(6, "Italian", "Italiano"),
        new(7, "Turkish", "Türkçe")
    ];

    public override string ToString()
    {
        return NativeName;
    }
}