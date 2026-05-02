using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.Json;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.S3.Transfer;
using Launcher.Application.Abstractions;
using Launcher.Domain.Downloads;
using Launcher.Domain.Manifests;

namespace Launcher.Infrastructure.Storage;

/// <summary>
///     Cloud storage service implementation using Backblaze B2 via AWS S3-compatible API.
/// </summary>
public class BackblazeCloudStorage : ICloudStorageService
{
    private readonly Lazy<(AmazonS3Client Client, string Bucket, string CdnBaseUrl)> _client = new(InitializeClient);

    private AmazonS3Client _s3Client => _client.Value.Client;
    private string _bucketName => _client.Value.Bucket;
    private string _cdnBaseUrl => _client.Value.CdnBaseUrl;

    private static (AmazonS3Client, string, string) InitializeClient()
    {
        var endpointUrl = GetRequiredEnvironmentVariable("ARCANE_B2_ENDPOINT_URL");
        var accessKeyId = GetRequiredEnvironmentVariable("ARCANE_B2_ACCESS_KEY_ID");
        var secretAccessKey = GetRequiredEnvironmentVariable("ARCANE_B2_SECRET_ACCESS_KEY");
        var bucketName = GetRequiredEnvironmentVariable("ARCANE_B2_BUCKET_NAME");
        var cdnBaseUrl = GetRequiredEnvironmentVariable("ARCANE_B2_CDN_BASE_URL");

        var config = new AmazonS3Config
        {
            ServiceURL = endpointUrl,
            ForcePathStyle = true
        };

        return (new AmazonS3Client(accessKeyId, secretAccessKey, config), bucketName, cdnBaseUrl);
    }

    public async Task<GameManifest?> GetManifestAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new GetObjectRequest
            {
                BucketName = _bucketName,
                Key = "client/manifest.json"
            };

            using var response = await _s3Client.GetObjectAsync(request, cancellationToken);
            using var reader = new StreamReader(response.ResponseStream);
            var json = await reader.ReadToEndAsync(cancellationToken);

            return JsonSerializer.Deserialize<GameManifest>(json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error fetching manifest: {ex.Message}");
            return null;
        }
    }

    public async Task DownloadFileAsync(
        string remotePath,
        string localPath,
        IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var transferUtility = new TransferUtility(_s3Client);
        var downloadRequest = new TransferUtilityDownloadRequest
        {
            BucketName = _bucketName,
            Key = remotePath,
            FilePath = localPath
        };

        var stopwatch = Stopwatch.StartNew();
        long lastBytes = 0;

        downloadRequest.WriteObjectProgressEvent += (sender, args) =>
        {
            var elapsed = stopwatch.Elapsed.TotalSeconds;
            var speed = elapsed > 0 ? (args.TransferredBytes - lastBytes) / elapsed : 0;
            lastBytes = args.TransferredBytes;
            stopwatch.Restart();

            var remaining = speed > 0
                ? TimeSpan.FromSeconds((args.TotalBytes - args.TransferredBytes) / speed)
                : TimeSpan.Zero;

            progress?.Report(new DownloadProgress
            {
                FileName = Path.GetFileName(remotePath),
                BytesDownloaded = args.TransferredBytes,
                TotalBytes = args.TotalBytes,
                SpeedBytesPerSecond = speed,
                EstimatedTimeRemaining = remaining
            });
        };

        await transferUtility.DownloadAsync(downloadRequest, cancellationToken);
    }

    public async Task DownloadChunkAsync(
        string remotePath,
        string localPath,
        long offset,
        long length,
        CancellationToken cancellationToken = default)
    {
        var request = new GetObjectRequest
        {
            BucketName = _bucketName,
            Key = remotePath,
            ByteRange = new ByteRange(offset, offset + length - 1)
        };

        using var response = await _s3Client.GetObjectAsync(request, cancellationToken);

        var directory = Path.GetDirectoryName(localPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        await using var fileStream = new FileStream(
            localPath,
            FileMode.OpenOrCreate,
            FileAccess.Write,
            FileShare.None);

        fileStream.Seek(offset, SeekOrigin.Begin);
        await response.ResponseStream.CopyToAsync(fileStream, cancellationToken);
    }

    public async Task<bool> FileExistsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new GetObjectMetadataRequest
            {
                BucketName = _bucketName,
                Key = remotePath
            };

            await _s3Client.GetObjectMetadataAsync(request, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<string> GetFileHashAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        var request = new GetObjectMetadataRequest
        {
            BucketName = _bucketName,
            Key = remotePath
        };

        var response = await _s3Client.GetObjectMetadataAsync(request, cancellationToken);

        // B2 stores SHA1 in ETag or metadata
        return response.ETag.Trim('"');
    }

    /// <summary>
    ///     Gets the CDN URL for a remote file path.
    /// </summary>
    public string GetCdnUrl(string remotePath)
    {
        return $"{_cdnBaseUrl}/{remotePath}";
    }

    private static string GetRequiredEnvironmentVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException(
                $"Missing required Backblaze configuration environment variable '{name}'.");

        return value.Trim();
    }
}
