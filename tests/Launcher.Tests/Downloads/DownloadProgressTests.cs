using Launcher.Domain.Downloads;

namespace Launcher.Tests.Downloads;

public sealed class DownloadProgressTests
{
    [Fact]
    public void ProgressPercentageUsesDownloadedBytesOverTotalBytes()
    {
        var progress = new DownloadProgress
        {
            BytesDownloaded = 25,
            TotalBytes = 100
        };

        Assert.Equal(25d, progress.ProgressPercentage);
    }

    [Fact]
    public void FormattedTotalUsesBinaryUnits()
    {
        var progress = new DownloadProgress { TotalBytes = 1536 };

        Assert.Equal("1.5 KB", progress.FormattedTotal);
    }

    [Fact]
    public void FormattedRemainingUsesBytesLeftOverTotalBytes()
    {
        var progress = new DownloadProgress
        {
            BytesDownloaded = 2L * 1024 * 1024 * 1024,
            TotalBytes = 8L * 1024 * 1024 * 1024
        };

        Assert.Equal("6 GB", progress.FormattedRemaining);
    }
}
