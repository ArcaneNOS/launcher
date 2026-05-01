using System.Text.Json.Serialization;

namespace Launcher.Domain.Manifests;

public sealed class GameManifest
{
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
    [JsonPropertyName("files")] public List<FileEntry> Files { get; set; } = [];
    [JsonPropertyName("totalSize")] public long TotalSize { get; set; }
    [JsonPropertyName("releaseDate")] public DateTime ReleaseDate { get; set; }
    [JsonPropertyName("patchNotes")] public string PatchNotes { get; set; } = string.Empty;
}

public sealed class FileEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("chunks")] public List<ChunkInfo> Chunks { get; set; } = [];
}

public sealed class ChunkInfo
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("offset")] public long Offset { get; set; }
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("hash")] public string Hash { get; set; } = string.Empty;
}
