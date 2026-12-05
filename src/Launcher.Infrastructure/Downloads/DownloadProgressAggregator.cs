using System.Diagnostics;
using Launcher.Domain.Downloads;

namespace Launcher.Infrastructure.Downloads;

internal sealed class DownloadProgressAggregator
{
    private const double SpeedSampleWindowSeconds = 0.5;
    private const double SpeedStagnationResetSeconds = 3;

    /// <summary>
    ///     Minimum interval between emitted progress events. Per-buffer reporting would
    ///     otherwise flood subscribers (and the WPF binding engine) with over a thousand
    ///     events per second; bookkeeping still happens on every call so no bytes are lost.
    /// </summary>
    private static readonly TimeSpan MinEmitInterval = TimeSpan.FromMilliseconds(100);

    private readonly object _sync = new();
    private readonly long[] _operationDownloadedBytes;
    private readonly long[] _operationTotalBytes;
    private readonly Action<DownloadProgress> _report;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private readonly Stopwatch _emitStopwatch = Stopwatch.StartNew();
    private double _displaySpeedBytesPerSecond;
    private bool _hasEmitted;
    private bool _hasSpeedSample;
    private long _aggregateDownloaded;
    private long _lastReportedBytes;
    private long _speedWindowBytes;
    private double _speedWindowSeconds;
    private double _stagnantSeconds;
    private long _totalBytes;

    public DownloadProgressAggregator(
        IReadOnlyList<DownloadOperation> operations,
        Action<DownloadProgress> report)
    {
        _operationTotalBytes = operations
            .Select(operation => operation.BytesToDownload)
            .ToArray();
        _operationDownloadedBytes = new long[_operationTotalBytes.Length];
        _totalBytes = _operationTotalBytes.Sum();
        _report = report;
    }

    public void SetOperationTotal(int operationIndex, long totalBytes)
    {
        lock (_sync)
        {
            _totalBytes += totalBytes - _operationTotalBytes[operationIndex];
            _operationTotalBytes[operationIndex] = totalBytes;
        }
    }

    /// <summary>
    ///     Marks the short atomic-replace phase after all network bytes have arrived so the
    ///     UI does not display a stale transfer speed while the filesystem finalizes the file.
    /// </summary>
    public void ReportVerifying(int operationIndex, string fileName)
    {
        DownloadProgress progress;
        lock (_sync)
        {
            // Mid-download the other operations' byte reports keep the UI alive; this
            // keep-alive only matters once all bytes are in and would otherwise go silent.
            if (_totalBytes <= 0 || _aggregateDownloaded < _totalBytes)
                return;

            if (_hasEmitted && _emitStopwatch.Elapsed < MinEmitInterval)
                return;

            _hasEmitted = true;
            _emitStopwatch.Restart();
            progress = new DownloadProgress
            {
                FileName = fileName,
                BytesDownloaded = _aggregateDownloaded,
                TotalBytes = _totalBytes,
                SpeedBytesPerSecond = 0,
                EstimatedTimeRemaining = TimeSpan.Zero,
                IsFinalizing = true
            };
        }

        _report(progress);
    }

    public void Complete(int operationIndex, string fileName)
    {
        Report(operationIndex, fileName, _operationTotalBytes[operationIndex]);
    }

    public void ReportFinalizing()
    {
        DownloadProgress progress;
        lock (_sync)
        {
            if (_totalBytes <= 0)
                return;

            for (var i = 0; i < _operationDownloadedBytes.Length; i++)
                _operationDownloadedBytes[i] = _operationTotalBytes[i];

            _aggregateDownloaded = _totalBytes;
            _lastReportedBytes = _totalBytes;
            _stopwatch.Restart();
            progress = new DownloadProgress
            {
                FileName = string.Empty,
                BytesDownloaded = _totalBytes,
                TotalBytes = _totalBytes,
                SpeedBytesPerSecond = 0,
                EstimatedTimeRemaining = TimeSpan.Zero,
                IsFinalizing = true
            };
        }

        _report(progress);
    }

    public void Report(int operationIndex, string fileName, long bytesDownloaded)
    {
        DownloadProgress progress;
        lock (_sync)
        {
            var cappedBytes = Math.Clamp(bytesDownloaded, 0, _operationTotalBytes[operationIndex]);
            var previousBytes = _operationDownloadedBytes[operationIndex];
            var updatedBytes = Math.Max(previousBytes, cappedBytes);
            _operationDownloadedBytes[operationIndex] = updatedBytes;
            _aggregateDownloaded += updatedBytes - previousBytes;

            var aggregateDownloaded = _aggregateDownloaded;
            var isComplete = _totalBytes > 0 && aggregateDownloaded >= _totalBytes;
            var elapsed = _stopwatch.Elapsed.TotalSeconds;
            var delta = Math.Max(0, aggregateDownloaded - _lastReportedBytes);
            var speed = UpdateDisplaySpeed(delta, elapsed, isComplete);
            _lastReportedBytes = aggregateDownloaded;
            _stopwatch.Restart();

            if (!isComplete && _hasEmitted && _emitStopwatch.Elapsed < MinEmitInterval)
                return;

            _hasEmitted = true;
            _emitStopwatch.Restart();

            var remaining = speed > 0 && _totalBytes > aggregateDownloaded
                ? TimeSpan.FromSeconds((_totalBytes - aggregateDownloaded) / speed)
                : TimeSpan.Zero;

            progress = new DownloadProgress
            {
                FileName = fileName,
                BytesDownloaded = aggregateDownloaded,
                TotalBytes = _totalBytes,
                SpeedBytesPerSecond = speed,
                EstimatedTimeRemaining = remaining,
                // Once every byte is in, the remaining work (chunk verifies, temp-file
                // moves, AV scans) is finalization — show it as such instead of a stale
                // "Downloading" with a frozen speed.
                IsFinalizing = isComplete
            };
        }

        _report(progress);
    }

    private double UpdateDisplaySpeed(long deltaBytes, double elapsedSeconds, bool isTransferComplete)
    {
        if (deltaBytes <= 0)
        {
            // No new bytes: after a few seconds stop displaying the last known speed —
            // a frozen "16 MB/s" while nothing moves reads as a hang to the user.
            _stagnantSeconds += elapsedSeconds;
            if (_stagnantSeconds >= SpeedStagnationResetSeconds)
            {
                _displaySpeedBytesPerSecond = 0;
                _speedWindowBytes = 0;
                _speedWindowSeconds = 0;
            }

            return _displaySpeedBytesPerSecond;
        }

        _stagnantSeconds = 0;
        _speedWindowBytes += deltaBytes;
        _speedWindowSeconds += elapsedSeconds;

        if (_speedWindowSeconds < SpeedSampleWindowSeconds &&
            (_hasSpeedSample || !isTransferComplete))
        {
            return _displaySpeedBytesPerSecond;
        }

        if (_speedWindowSeconds <= 0)
            return _displaySpeedBytesPerSecond;

        _displaySpeedBytesPerSecond = _speedWindowBytes / _speedWindowSeconds;
        _speedWindowBytes = 0;
        _speedWindowSeconds = 0;
        _hasSpeedSample = true;
        return _displaySpeedBytesPerSecond;
    }
}
