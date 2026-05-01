using CommunityToolkit.Mvvm.ComponentModel;
using Launcher.Domain.Settings;

namespace Launcher.Presentation.ViewModels;

public partial class GeneralSettingsOverlayViewModel : ObservableObject
{
    public const string DirectXGraphicsMode = "DirectX";
    public const string OpenGlGraphicsMode = "OpenGL";
    public const string DefaultScreenSize = "1024x768";

    private static readonly string[] ScreenSizes =
    {
        "1024x700",
        "1024x768",
        "1280x800",
        "1280x1024",
        "1440x900",
        "1680x1050"
    };

    [ObservableProperty] private bool _fullScreen;
    [ObservableProperty] private string _graphicsMode = DirectXGraphicsMode;
    [ObservableProperty] private string _screenSize = DefaultScreenSize;
    [ObservableProperty] private int _screenBitDepth = 32;
    [ObservableProperty] private bool _soundFxEnabled = true;
    [ObservableProperty] private bool _soundBgmEnabled = true;
    [ObservableProperty] private bool _sound3DEnabled = true;
    [ObservableProperty] private double _fpsLimit = 90;

    public IReadOnlyList<string> AvailableScreenSizes => ScreenSizes;

    public bool IsFullScreenOn
    {
        get => FullScreen;
        set
        {
            if (value)
                FullScreen = true;
        }
    }

    public bool IsFullScreenOff
    {
        get => !FullScreen;
        set
        {
            if (value)
                FullScreen = false;
        }
    }

    public bool IsGraphicsDirectX
    {
        get => GraphicsMode.Equals(DirectXGraphicsMode, StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value)
                GraphicsMode = DirectXGraphicsMode;
        }
    }

    public bool IsGraphicsOpenGl
    {
        get => GraphicsMode.Equals(OpenGlGraphicsMode, StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value)
                GraphicsMode = OpenGlGraphicsMode;
        }
    }

    public bool IsScreenBitDepth16
    {
        get => ScreenBitDepth == 16;
        set
        {
            if (value)
                ScreenBitDepth = 16;
        }
    }

    public bool IsScreenBitDepth32
    {
        get => ScreenBitDepth == 32;
        set
        {
            if (value)
                ScreenBitDepth = 32;
        }
    }

    public void LoadFrom(LauncherSettings settings)
    {
        FullScreen = settings.FullScreen;
        GraphicsMode = NormalizeGraphicsMode(settings.GraphicsMode);
        ScreenSize = NormalizeScreenSize(settings.ScreenSize);
        ScreenBitDepth = settings.ScreenBitDepth == 16 ? 16 : 32;
        SoundFxEnabled = settings.SoundFxEnabled;
        SoundBgmEnabled = settings.SoundBgmEnabled;
        Sound3DEnabled = settings.Sound3DEnabled;
        FpsLimit = Math.Clamp(settings.FpsLimit, 30, 200);
    }

    public void ApplyTo(LauncherSettings settings)
    {
        settings.FullScreen = FullScreen;
        settings.GraphicsMode = NormalizeGraphicsMode(GraphicsMode);
        settings.ScreenSize = NormalizeScreenSize(ScreenSize);
        settings.ScreenBitDepth = ScreenBitDepth == 16 ? 16 : 32;
        settings.SoundFxEnabled = SoundFxEnabled;
        settings.SoundBgmEnabled = SoundBgmEnabled;
        settings.Sound3DEnabled = Sound3DEnabled;
        settings.FpsLimit = (int)Math.Round(Math.Clamp(FpsLimit, 30, 200));
    }

    public void ResetToDefaults()
    {
        FullScreen = false;
        GraphicsMode = DirectXGraphicsMode;
        ScreenSize = DefaultScreenSize;
        ScreenBitDepth = 32;
        SoundFxEnabled = true;
        SoundBgmEnabled = true;
        Sound3DEnabled = true;
        FpsLimit = 90;
    }

    partial void OnFullScreenChanged(bool value)
    {
        OnPropertyChanged(nameof(IsFullScreenOn));
        OnPropertyChanged(nameof(IsFullScreenOff));
    }

    partial void OnGraphicsModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsGraphicsDirectX));
        OnPropertyChanged(nameof(IsGraphicsOpenGl));
    }

    partial void OnScreenBitDepthChanged(int value)
    {
        OnPropertyChanged(nameof(IsScreenBitDepth16));
        OnPropertyChanged(nameof(IsScreenBitDepth32));
    }

    private static string NormalizeGraphicsMode(string? mode)
    {
        return mode != null && mode.Equals(OpenGlGraphicsMode, StringComparison.OrdinalIgnoreCase)
            ? OpenGlGraphicsMode
            : DirectXGraphicsMode;
    }

    private static string NormalizeScreenSize(string? size)
    {
        if (string.IsNullOrWhiteSpace(size))
            return DefaultScreenSize;

        var normalized = size.Trim();
        return Array.IndexOf(ScreenSizes, normalized) >= 0 ? normalized : DefaultScreenSize;
    }
}
