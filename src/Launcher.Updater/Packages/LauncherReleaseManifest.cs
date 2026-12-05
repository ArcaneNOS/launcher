using System.Text.Json.Serialization;

namespace Launcher.Updater.Packages;

internal sealed class LauncherReleaseManifest
{
    [JsonPropertyName("version")]
    public string Version { get; init; } = string.Empty;

    [JsonPropertyName("entryPoint")]
    public string EntryPoint { get; init; } = string.Empty;

    [JsonPropertyName("files")]
    public List<LauncherReleaseFile> Files { get; init; } = [];

    [JsonPropertyName("delete")]
    public List<string> Delete { get; init; } = [];
}

internal sealed class LauncherReleaseFile
{
    [JsonPropertyName("path")]
    public string Path { get; init; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; init; }

    [JsonPropertyName("sha256")]
    public string Sha256 { get; init; } = string.Empty;
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(LauncherReleaseManifest))]
internal sealed partial class UpdaterJsonContext : JsonSerializerContext;
