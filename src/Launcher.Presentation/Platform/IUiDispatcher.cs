namespace Launcher.Presentation.Abstractions;

public interface IUiDispatcher
{
    void Invoke(Action action);
}
