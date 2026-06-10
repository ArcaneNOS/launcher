using System.Globalization;

namespace Launcher.Domain.Downloads;

public sealed class DownloadProgress
{
    public string FileName { get; set; } = string.Empty;
    public long BytesDownloaded { get; set; }
    public long TotalBytes { get; set; }
    public double SpeedBytesPerSecond { get; set; }
    public TimeSpan EstimatedTimeRemaining { get; set; }
    public bool IsFinalizing { get; set; }

    public double ProgressPercentage => TotalBytes > 0
        ? (double)BytesDownloaded / TotalBytes * 100
        : 0;

    public string FormattedSpeed => FormatBytes(SpeedBytesPerSecond) + "/s";
    public string FormattedDownloaded => FormatBytes(BytesDownloaded);
    public string FormattedTotal => FormatBytes(TotalBytes);
    public long RemainingBytes => Math.Max(0, TotalBytes - BytesDownloaded);
    public string FormattedRemaining => FormatBytes(RemainingBytes);

    private static string FormatBytes(double bytes)
    {
        string[] sizes = ["B", "KB", "MB", "GB", "TB"];
        var order = 0;
        while (bytes >= 1024 && order < sizes.Length - 1)
        {
            order++;
            bytes /= 1024;
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{bytes:0.##} {sizes[order]}");
    }
}
