using Launcher.Domain.Manifests;

namespace Launcher.Infrastructure.Downloads;

internal enum DownloadMode
{
    Full,
    Patch
}

internal sealed record DownloadOperation(
    FileEntry RemoteFile,
    FileEntry? LocalFile,
    DownloadMode Mode,
    IReadOnlyList<ChunkInfo> ChangedChunks,
    long BytesToDownload)
{
    public static DownloadOperation Full(FileEntry remoteFile)
    {
        return new DownloadOperation(
            remoteFile,
            null,
            DownloadMode.Full,
            [],
            remoteFile.Size);
    }

    public static DownloadOperation Patch(
        FileEntry remoteFile,
        FileEntry localFile,
        IReadOnlyList<ChunkInfo> changedChunks,
        long bytesToDownload)
    {
        return new DownloadOperation(
            remoteFile,
            localFile,
            DownloadMode.Patch,
            changedChunks,
            bytesToDownload);
    }
}
