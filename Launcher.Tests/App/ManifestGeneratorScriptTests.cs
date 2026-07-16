using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Launcher.Domain.Manifests;

namespace Launcher.Tests.App;

public sealed class ManifestGeneratorScriptTests : IDisposable
{
    private readonly string _tempPath = Path.Combine(
        Path.GetTempPath(),
        "ArcaneManifestGeneratorTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GenerateManifestScriptWritesChunkHashes()
    {
        Directory.CreateDirectory(_tempPath);
        var payload = Encoding.ASCII.GetBytes("abcdefghij");
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), payload);

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "4",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var file = Assert.Single(manifest?.Files ?? []);

        Assert.Equal("payload.bin", file.Path);
        Assert.Equal(payload.Length, file.Size);
        Assert.Equal(Sha256Hex(payload), file.Hash);

        Assert.Collection(
            file.Chunks,
            chunk =>
            {
                Assert.Equal(0, chunk.Index);
                Assert.Equal(0, chunk.Offset);
                Assert.Equal(4, chunk.Size);
                Assert.Equal(Sha256Hex(payload[..4]), chunk.Hash);
            },
            chunk =>
            {
                Assert.Equal(1, chunk.Index);
                Assert.Equal(4, chunk.Offset);
                Assert.Equal(4, chunk.Size);
                Assert.Equal(Sha256Hex(payload[4..8]), chunk.Hash);
            },
            chunk =>
            {
                Assert.Equal(2, chunk.Index);
                Assert.Equal(8, chunk.Offset);
                Assert.Equal(2, chunk.Size);
                Assert.Equal(Sha256Hex(payload[8..]), chunk.Hash);
            });
    }

    [Fact]
    public async Task GenerateManifestScriptWritesSingleChunkAsArray()
    {
        Directory.CreateDirectory(_tempPath);
        var payload = Encoding.ASCII.GetBytes("abc");
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), payload);

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifestJson = await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json"));
        using var document = JsonDocument.Parse(manifestJson);
        var fileJson = document.RootElement.GetProperty("files").EnumerateArray().Single();
        Assert.Equal(JsonValueKind.Array, fileJson.GetProperty("chunks").ValueKind);

        var manifest = JsonSerializer.Deserialize<GameManifest>(manifestJson);
        var file = Assert.Single(manifest?.Files ?? []);
        var chunk = Assert.Single(file.Chunks);

        Assert.Equal(0, chunk.Index);
        Assert.Equal(0, chunk.Offset);
        Assert.Equal(payload.Length, chunk.Size);
        Assert.Equal(Sha256Hex(payload), chunk.Hash);
    }

    [Fact]
    public async Task GenerateManifestScriptUsesPublicDefaultInsteadOfMutableLocalConfigDat()
    {
        Directory.CreateDirectory(_tempPath);
        var localPayload = Encoding.ASCII.GetBytes("player config");
        var defaultPayload = Encoding.ASCII.GetBytes("public default config");
        var defaultConfigPath = Path.Combine(_tempPath, "default-config.dat");
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "Config.dat"), localPayload);
        await File.WriteAllBytesAsync(defaultConfigPath, defaultPayload);

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            defaultConfigPath);

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));

        var file = Assert.Single(manifest?.Files ?? [], file => file.Path == "Config.dat");
        Assert.Equal("Config.dat", file.Path);
        Assert.Equal(defaultPayload.Length, file.Size);
        Assert.Equal(Sha256Hex(defaultPayload), file.Hash);
        Assert.NotEqual(Sha256Hex(localPayload), file.Hash);
    }

    [Fact]
    public async Task GenerateManifestScriptIncludesDefaultConfigDatWhenLocalFileIsMissing()
    {
        Directory.CreateDirectory(_tempPath);
        var payload = Encoding.ASCII.GetBytes("default config from cdn");
        var defaultConfigPath = Path.Combine(_tempPath, "default-config.dat");
        await File.WriteAllBytesAsync(defaultConfigPath, payload);
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), Encoding.ASCII.GetBytes("client payload"));

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            defaultConfigPath);

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));

        var file = Assert.Single(manifest?.Files ?? [], file => file.Path == "Config.dat");
        Assert.Equal(payload.Length, file.Size);
        Assert.Equal(Sha256Hex(payload), file.Hash);
    }

    [Fact]
    public async Task GenerateManifestScriptExcludesVersionControlMetadata()
    {
        Directory.CreateDirectory(_tempPath);
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), Encoding.ASCII.GetBytes("client payload"));
        await WriteFileAsync(".git/objects/pack.bin", "git object");
        await WriteFileAsync("nested/.git/config", "git config");
        await WriteFileAsync(".gitignore", "ignored patterns");
        await WriteFileAsync(".gitattributes", "attributes");
        await WriteFileAsync(".github/workflows/deploy.yml", "workflow");
        await WriteFileAsync(".idea/workspace.xml", "workspace");
        await WriteFileAsync(".claude/settings.local.json", "settings");
        await WriteFileAsync(".worktrees/tmp/file.bin", "worktree");
        await WriteFileAsync("payload.bin.arcane-0123456789abcdef.part", "partial download");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var file = Assert.Single(manifest?.Files ?? []);

        Assert.Equal("payload.bin", file.Path);
    }

    [Fact]
    public async Task GenerateManifestScriptExcludesInstallerUninstallArtifacts()
    {
        Directory.CreateDirectory(_tempPath);
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), Encoding.ASCII.GetBytes("client payload"));
        await WriteFileAsync("unins000.dat", "inno uninstall data");
        await WriteFileAsync("unins000.exe", "inno uninstall executable");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var file = Assert.Single(manifest?.Files ?? []);

        Assert.Equal("payload.bin", file.Path);
    }

    [Fact]
    public async Task GenerateManifestScriptExcludesCdnOnlyInstaller()
    {
        Directory.CreateDirectory(_tempPath);
        await File.WriteAllBytesAsync(Path.Combine(_tempPath, "payload.bin"), Encoding.ASCII.GetBytes("client payload"));
        await WriteFileAsync("ArcaneSetup.exe", "inno setup installer");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var file = Assert.Single(manifest?.Files ?? []);

        Assert.Equal("payload.bin", file.Path);
    }

    [Fact]
    public async Task GenerateManifestScriptExcludesRawPackedDataSourceDirectories()
    {
        Directory.CreateDirectory(_tempPath);
        await WriteFileAsync("NSgtdData.NOS", "packed game data");
        await WriteFileAsync("dat/qstprize.dat", "raw quest rewards");
        await WriteFileAsync("lang/_code_uk_quest.txt", "raw language data");
        await WriteFileAsync("maps/0/1.map", "raw map data");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var file = Assert.Single(manifest?.Files ?? []);

        Assert.Equal("NSgtdData.NOS", file.Path);
    }

    [Fact]
    public async Task GenerateManifestScriptPrefersNostaleDataArchivesOverRootDuplicates()
    {
        Directory.CreateDirectory(_tempPath);
        await WriteFileAsync("NostaleData/NSgtdData.NOS", "real archive");
        await WriteFileAsync("NSgtdData.NOS", "root duplicate");
        await WriteFileAsync("NSgtdData.NOS.chunks-temp.tmp", "partial chunk");
        await WriteFileAsync("NostaleData/NSmpData00.NOS", "large archive");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var paths = (manifest?.Files ?? []).Select(file => file.Path).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["NostaleData/NSgtdData.NOS", "NostaleData/NSmpData00.NOS"], paths);
    }

    [Fact]
    public async Task GenerateManifestScriptKeepsRootNsipDataBecauseClientLoadsNameplateIconsFromRoot()
    {
        Directory.CreateDirectory(_tempPath);
        await WriteFileAsync("NostaleData/NSipData.NOS", "packed archive with rank icons");
        await WriteFileAsync("NSipData.NOS", "root icon sheet used by client");

        var result = RunPowerShellScript(
            Path.Combine(FindRepositoryRoot(), "tools", "generate-manifest.ps1"),
            "-GameFolder",
            _tempPath,
            "-Version",
            "test",
            "-ChunkSizeBytes",
            "1048576",
            "-DefaultConfigDatSource",
            "");

        Assert.Equal(0, result.ExitCode);
        var manifest = JsonSerializer.Deserialize<GameManifest>(
            await File.ReadAllTextAsync(Path.Combine(_tempPath, "manifest.json")));
        var paths = (manifest?.Files ?? []).Select(file => file.Path).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["NSipData.NOS", "NostaleData/NSipData.NOS"], paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempPath))
            Directory.Delete(_tempPath, true);
    }

    private static ScriptResult RunPowerShellScript(string scriptPath, params string[] arguments)
    {
        var powershellPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        if (!File.Exists(powershellPath))
            powershellPath = "powershell.exe";

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = powershellPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        process.StartInfo.ArgumentList.Add("-NoProfile");
        process.StartInfo.ArgumentList.Add("-ExecutionPolicy");
        process.StartInfo.ArgumentList.Add("Bypass");
        process.StartInfo.ArgumentList.Add("-File");
        process.StartInfo.ArgumentList.Add(scriptPath);
        foreach (var argument in arguments)
            process.StartInfo.ArgumentList.Add(argument);

        process.Start();
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new ScriptResult(process.ExitCode, output, error);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Launcher.sln")))
                return directory.FullName;

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not find repository root.");
    }

    private static string Sha256Hex(byte[] bytes)
    {
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private async Task WriteFileAsync(string relativePath, string contents)
    {
        var path = Path.Combine(_tempPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, contents);
    }

    private sealed record ScriptResult(int ExitCode, string Output, string Error);
}
