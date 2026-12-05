using System.Text.Json;
using Launcher.Domain.Manifests;

namespace Launcher.Infrastructure.Downloads;

internal static class DownloadPlanner
{
    private const string ClientConfigFileName = "Config.dat";

    public static async Task<IReadOnlyList<DownloadOperation>> PlanAsync(
        GameManifest manifest,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var localManifest = await LoadLocalManifestAsync(destinationPath, cancellationToken);
        var localFiles = localManifest?.Files.ToDictionary(
            file => file.Path,
            StringComparer.OrdinalIgnoreCase);

        var operations = new List<DownloadOperation>();
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var localPath = GameInstallFiles.Resolve(destinationPath, file.Path);
            if (IsClientConfigFile(file.Path) && File.Exists(localPath))
                continue;

            if (!GameInstallFiles.TryGetLength(localPath, out var localLength))
            {
                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            FileEntry? localFile = null;
            localFiles?.TryGetValue(file.Path, out localFile);
            if (localFile is null)
            {
                // A failed initial install never reaches DownloadCompleted, so manifest.json is
                // not saved even though many files may already be complete. Repair must hash and
                // reuse those files; otherwise every click starts the whole install over.
                if (localLength == file.Size &&
                    await GameInstallFiles.MatchesHashAsync(localPath, file.Hash, cancellationToken))
                {
                    continue;
                }

                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            if (localLength == file.Size && IsSameManifestFile(localFile, file))
            {
                if (!GameInstallFiles.RequiresContentValidation(file.Path) ||
                    await GameInstallFiles.MatchesHashAsync(localPath, file.Hash, cancellationToken))
                {
                    continue;
                }

                operations.Add(DownloadOperation.Full(file));
                continue;
            }

            if (TryCreatePatchOperation(file, localFile, localLength, out var operation))
            {
                operations.Add(operation);
                continue;
            }

            operations.Add(DownloadOperation.Full(file));
        }

        return operations;
    }

    private static bool IsClientConfigFile(string relativePath)
    {
        return relativePath.Replace('\\', '/').Equals(ClientConfigFileName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryCreatePatchOperation(
        FileEntry remoteFile,
        FileEntry? localFile,
        long localLength,
        out DownloadOperation operation)
    {
        operation = DownloadOperation.Full(remoteFile);

        if (localFile is null ||
            localLength != localFile.Size ||
            !HasUsableChunks(localFile) ||
            !HasUsableChunks(remoteFile))
        {
            return false;
        }

        var changedChunks = remoteFile.Chunks
            .Where(chunk => !HasMatchingLocalChunk(localFile, chunk))
            .OrderBy(chunk => chunk.Offset)
            .ToList();

        if (changedChunks.Count == 0)
            return false;

        var changedBytes = changedChunks.Sum(chunk => chunk.Size);
        if (changedBytes >= remoteFile.Size)
            return false;

        // Reserve the full-file fallback size from the start. If the patch later fails
        // validation, the operation total must not expand and move visible progress backward.
        operation = DownloadOperation.Patch(remoteFile, localFile, changedChunks, remoteFile.Size);
        return true;
    }

    private static bool IsSameManifestFile(FileEntry localFile, FileEntry remoteFile)
    {
        return localFile.Size == remoteFile.Size &&
               localFile.Hash.Equals(remoteFile.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasUsableChunks(FileEntry file)
    {
        if (file.Chunks.Count == 0)
            return false;

        return file.Chunks.All(chunk =>
            chunk.Size > 0 &&
            chunk.Offset >= 0 &&
            chunk.Offset + chunk.Size <= file.Size &&
            !string.IsNullOrWhiteSpace(chunk.Hash));
    }

    private static bool HasMatchingLocalChunk(FileEntry localFile, ChunkInfo remoteChunk)
    {
        var localChunk = localFile.Chunks.FirstOrDefault(chunk => chunk.Index == remoteChunk.Index);
        return localChunk is not null &&
               localChunk.Offset == remoteChunk.Offset &&
               localChunk.Size == remoteChunk.Size &&
               localChunk.Hash.Equals(remoteChunk.Hash, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<GameManifest?> LoadLocalManifestAsync(
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(destinationPath, "manifest.json");
        if (!File.Exists(manifestPath))
            return null;

        try
        {
            await using var stream = File.OpenRead(manifestPath);
            return await JsonSerializer.DeserializeAsync<GameManifest>(
                stream,
                cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
