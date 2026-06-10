using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;

namespace Launcher.Presentation.ViewModels;

public partial class DownloadViewModel : ViewModelBase
{
    private readonly IDownloadService _downloadService;
    private readonly ILocalizationService _localization;

    [ObservableProperty] private DownloadProgress? _currentProgress;
    [ObservableProperty] private string _downloadedText = string.Empty;
    [ObservableProperty] private string _etaText = string.Empty;
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private double _progressPercentage;
    [ObservableProperty] private string _speedText = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;

    public DownloadViewModel(IDownloadService downloadService, ILocalizationService localization)
    {
        _downloadService = downloadService;
        _localization = localization;

        _downloadService.ProgressChanged += OnProgressChanged;
        _downloadService.DownloadCompleted += OnDownloadCompleted;
        _downloadService.DownloadFailed += OnDownloadFailed;

        StatusText = _localization["Download.NoDownload"];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _downloadService.ProgressChanged -= OnProgressChanged;
            _downloadService.DownloadCompleted -= OnDownloadCompleted;
            _downloadService.DownloadFailed -= OnDownloadFailed;
        }

        base.Dispose(disposing);
    }

    private void OnProgressChanged(object? sender, DownloadProgress progress)
    {
        CurrentProgress = progress;
        IsDownloading = true;
        ProgressPercentage = progress.ProgressPercentage;
        StatusText = progress.IsFinalizing
            ? _localization["Download.Finalizing"]
            : _localization.GetString("Download.Downloading", progress.FileName);
        SpeedText = progress.IsFinalizing
            ? _localization["Download.Finalizing"]
            : progress.FormattedSpeed;
        DownloadedText = _localization.GetString(
            "Download.Progress",
            progress.FormattedDownloaded,
            progress.FormattedTotal);
        EtaText = progress.EstimatedTimeRemaining.TotalSeconds > 0
            ? _localization.GetString(
                "Download.TimeRemaining",
                progress.EstimatedTimeRemaining.ToString(@"hh\:mm\:ss"))
            : _localization["Download.Calculating"];
    }

    private void OnDownloadCompleted(object? sender, string path)
    {
        IsDownloading = false;
        StatusText = _localization["Download.Completed"];
        CurrentProgress = null;
    }

    private void OnDownloadFailed(object? sender, Exception ex)
    {
        IsDownloading = false;
        SetError(_localization.GetString("Error.Download", ex.Message));
    }

    [RelayCommand]
    private async Task PauseResumeAsync()
    {
        if (IsPaused)
        {
            await _downloadService.ResumeDownloadAsync();
            IsPaused = false;
        }
        else
        {
            await _downloadService.PauseDownloadAsync();
            IsPaused = true;
            StatusText = _localization["Download.Paused"];
        }
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        await _downloadService.CancelDownloadAsync();
        IsDownloading = false;
        IsPaused = false;
        StatusText = _localization["Download.Cancelled"];
        CurrentProgress = null;
    }
}
