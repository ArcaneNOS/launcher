using CommunityToolkit.Mvvm.ComponentModel;

namespace Launcher.ViewModels;

public abstract partial class ViewModelBase : ObservableObject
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
}