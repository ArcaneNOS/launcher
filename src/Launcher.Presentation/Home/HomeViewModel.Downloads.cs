using System.IO;
using CommunityToolkit.Mvvm.Input;
using Launcher.Domain;
using Launcher.Domain.Downloads;
using Launcher.Domain.Game;

namespace Launcher.Presentation.ViewModels;

public partial class HomeViewModel
{
    public double DisplayDownloadProgressPercentage => DownloadProgress is { TotalBytes: > 0 }
        ? Math.Max(DownloadProgress.ProgressPercentage, ShowDownloadProgress ? 2 : 0)
        : ShowDownloadProgress ? 2 : 0;

    public string DisplayDownloadPercent => DownloadProgress is { TotalBytes: > 0 }
        ? $"{ClampDisplayPercentage(DownloadProgress):0.0}%"
        : ShowDownloadProgress ? "0.0%" : _localization["Common.None"];

    /// <summary>
    ///     Never round an unfinished download up to 100.0% — with multi-GB totals the last
    ///     couple of megabytes already format as 100.0%, which reads as a hang.
    /// </summary>
    private static double ClampDisplayPercentage(DownloadProgress progress)
    {
        return progress.BytesDownloaded < progress.TotalBytes
            ? Math.Min(progress.ProgressPercentage, 99.9)
            : progress.ProgressPercentage;
    }

    public string DisplayDownloadFileName
    {
        get
        {
            if (DownloadProgress?.IsFinalizing == true)
                return _localization["Download.Finalizing"];

            var raw = DownloadProgress?.FileName;
            if (string.IsNullOrWhiteSpace(raw))
                return ShowDownloadProgress
                    ? _localization["Download.Calculating"]
                    : _localization["Common.None"];

            string fileName;
            try
            {
                var normalized = raw.Replace('\\', '/');
                fileName = Path.GetFileName(normalized);
            }
            catch (ArgumentException)
            {
                fileName = raw.Trim();
            }

            if (string.IsNullOrWhiteSpace(fileName))
                fileName = raw.Trim();

            return fileName.Length > 28 ? $"{fileName[..28]}..." : fileName;
        }
    }

    public string DisplayDownloadTotalSize => DownloadProgress is { TotalBytes: > 0 }
        ? DownloadProgress.FormattedRemaining
        : ShowDownloadProgress ? _localization["Download.Calculating"] : _localization["Common.None"];

    public string DisplayDownloadSpeed => DownloadProgress?.IsFinalizing == true
        ? _localization["Download.Finalizing"]
        : DownloadProgress is { SpeedBytesPerSecond: > 0 }
            ? DownloadProgress.FormattedSpeed
            : ShowDownloadProgress ? _localization["Download.Calculating"] : _localization["Common.None"];

    public bool ShowDownloadProgress => IsDownloadProgressState(GameInfo.State) ||
                                        GameInfo.State == GameState.Error &&
                                        (DownloadProgress is not null || _downloadProgressWasVisibleForCurrentOperation);

    private void OnProgressChanged(object? sender, DownloadProgress progress)
    {
        // Progress events arrive on download worker threads.
        _uiDispatcher.Invoke(() => DownloadProgress = progress);
    }

    partial void OnDownloadProgressChanged(DownloadProgress? value)
    {
        if (value is not null)
            _downloadProgressWasVisibleForCurrentOperation = true;

        NotifyDownloadDisplayChanged();
    }

    private void TrackDownloadProgressVisibility(GameState state)
    {
        if (IsDownloadProgressState(state))
        {
            _downloadProgressWasVisibleForCurrentOperation = true;
            return;
        }

        if (state != GameState.Error)
            _downloadProgressWasVisibleForCurrentOperation = false;
    }

    private static bool IsDownloadProgressState(GameState state) =>
        state is GameState.Downloading or GameState.Installing or GameState.Repairing;

    private void NotifyDownloadDisplayChanged()
    {
        OnPropertyChanged(nameof(ShowDownloadProgress));
        OnPropertyChanged(nameof(DisplayDownloadProgressPercentage));
        OnPropertyChanged(nameof(DisplayDownloadPercent));
        OnPropertyChanged(nameof(DisplayDownloadFileName));
        OnPropertyChanged(nameof(DisplayDownloadTotalSize));
        OnPropertyChanged(nameof(DisplayDownloadSpeed));
    }

    [RelayCommand]
    private async Task CancelDownloadAsync()
    {
        if (_downloadService.IsDownloading)
            await _downloadService.CancelDownloadAsync();
    }

    private async Task EnsureInstallPathForDownloadAsync()
    {
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        if (!string.IsNullOrWhiteSpace(settings.InstallPath))
        {
            _settings = settings;
            GameInfo.InstallPath = settings.InstallPath;
            return;
        }

        settings.InstallPath = ArcaneProduct.DefaultGameInstallPath;
        _settings = settings;
        GameInfo.InstallPath = ArcaneProduct.DefaultGameInstallPath;
        await _settingsRepository.SaveAsync(settings, CancellationToken.None);
    }

    private async Task AutoUpdateGameIfNeededAsync()
    {
        if (!_settings.AutoUpdate || GameInfo.State != GameState.UpdateAvailable)
            return;

        await EnsureInstallPathForDownloadAsync();
        var result = await _playGameUseCase.ExecuteAsync(cancellationToken: CancellationToken.None);
        if (!result.Success)
        {
            SetError(result.Error?.Message ?? _localization["Login.ConnectionError"]);
            return;
        }

        GameInfo = result.Value.GameInfo;
        UpdatePlayButton();
        UpdateSecondAccountButton();
        SaveCachedState();
    }

    private bool HasLiveGameFileOperation()
    {
        return _downloadService.IsDownloading ||
               _gameService.GameInfo.State is GameState.Downloading or GameState.Installing or GameState.Repairing;
    }

    private async Task ShowDelayedVerifyingIndicator(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(200, cancellationToken);
            IsVerifying = true;
        }
        catch (TaskCanceledException)
        {
        }
    }
}
