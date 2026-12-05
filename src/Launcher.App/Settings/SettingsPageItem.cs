using CommunityToolkit.Mvvm.ComponentModel;

namespace Launcher.App;

public partial class SettingsPageItem : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _id = string.Empty;
}
