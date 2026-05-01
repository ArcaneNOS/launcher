namespace Launcher.Presentation.Abstractions;

public interface IUserDialogService
{
    void ShowInformation(string title, string message);
    void ShowWarning(string title, string message);
}
