using Launcher.Domain.Downloads;

namespace Launcher.Tests.Domain;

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
}
