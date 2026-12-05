using CommunityToolkit.Mvvm.ComponentModel;

namespace Launcher.Presentation.ViewModels;

public abstract partial class ViewModelBase : ObservableObject, IDisposable
{
    [ObservableProperty] private string? _errorMessage;

    [ObservableProperty] private bool _isLoading;

    protected void ClearError()
    {
        ErrorMessage = null;
    }

    protected void SetError(string message)
    {
        ErrorMessage = message;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Unsubscribe from service events here so a discarded ViewModel can be collected.</summary>
    protected virtual void Dispose(bool disposing)
    {
    }
}
