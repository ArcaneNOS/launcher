namespace Launcher.Domain.Game;

public sealed record GameLanguageInfo(int Code, string Name, string NativeName)
{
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
