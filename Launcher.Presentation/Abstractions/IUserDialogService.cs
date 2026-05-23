namespace Launcher.Presentation.Abstractions;

public interface IUserDialogService
{
    void ShowInformation(string title, string message);
    void ShowWarning(string title, string message);
    string? PromptText(string title, string message, string initialValue);
}
