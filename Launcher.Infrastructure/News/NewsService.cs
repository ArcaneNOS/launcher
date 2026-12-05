using System.Net.Http;
using System.Text;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.News;
using Launcher.Infrastructure.Settings;

namespace Launcher.Infrastructure.News;

public class NewsService : INewsService
{
    private const string CacheFileName = "news-cache.json";

    private readonly HttpClient _httpClient;
    private readonly IAppDataPathProvider _paths;
    private readonly LauncherEndpoints _endpoints;

    public NewsService(
        LauncherEndpoints endpoints,
        IHttpClientFactory httpClientFactory,
        IAppDataPathProvider paths)
    {
        _endpoints = endpoints;
        _paths = paths;
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(3);
    }

    public async Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1)
    {
        var safeLimit = Math.Clamp(limit, 1, 50);
        var cachedNews = await TryGetCachedNewsAsync(safeLimit);
        if (_endpoints.NewsManifest is { } manifest)
        {
            if (cachedNews.Count > 0)
            {
                _ = FetchNewsAsync(manifest, safeLimit);
                return cachedNews;
            }

            var manifestNews = await FetchNewsAsync(manifest, safeLimit);
            if (manifestNews.Count > 0)
                return manifestNews;
        }

        if (cachedNews.Count > 0)
            return cachedNews;
        var endpoint = new Uri(_endpoints.ApiBase, $"api/news/articles?limit={safeLimit}");
        var news = await FetchNewsAsync(endpoint, safeLimit);
        return news.Count > 0 ? news : GetSampleArticles(safeLimit);
    }

    private async Task<IReadOnlyList<LatestNewsInfo>> FetchNewsAsync(Uri endpoint, int limit)
    {
        try
        {
            using var response = await _httpClient.GetAsync(endpoint);
            if (!response.IsSuccessStatusCode)
                return Array.Empty<LatestNewsInfo>();

            var payload = await response.Content.ReadAsStringAsync();
            var articles = ParseNewsPayload(payload, limit);
            if (articles.Count > 0)
                await WriteCacheAsync(payload);

            return articles;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return Array.Empty<LatestNewsInfo>();
        }
    }

    private async Task<IReadOnlyList<LatestNewsInfo>> TryGetCachedNewsAsync(int limit)
    {
        try
        {
            var cachePath = GetCachePath();
            if (!File.Exists(cachePath))
                return Array.Empty<LatestNewsInfo>();

            await using var stream = AtomicFile.OpenRead(cachePath);
            using var reader = new StreamReader(stream);
            var payload = await reader.ReadToEndAsync();
            return ParseNewsPayload(payload, limit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<LatestNewsInfo>();
        }
    }

    private async Task WriteCacheAsync(string payload)
    {
        try
        {
            await AtomicFile.WriteAsync(GetCachePath(), Encoding.UTF8.GetBytes(payload), CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string GetCachePath()
    {
        return Path.Combine(_paths.ArcaneLauncherFolder, CacheFileName);
    }

    private static IReadOnlyList<LatestNewsInfo> ParseNewsPayload(string payload, int limit)
    {
        try
        {
            var news = JsonSerializer.Deserialize<NewsListResponse>(payload, SerializerOptions);
            var articles = news?.Articles?
                .Where(a => !string.IsNullOrWhiteSpace(a?.Title))
                .Take(limit)
                .Select(a => new LatestNewsInfo
                {
                    Title = a.Title!.Trim(),
                    Summary = a.Summary?.Trim() ?? string.Empty,
                    Text = a.Text?.Trim() ?? string.Empty,
                    Image = a.Image?.Trim() ?? string.Empty
                })
                .ToList();

            return articles is { Count: > 0 } ? articles : Array.Empty<LatestNewsInfo>();
        }
        catch (JsonException)
        {
            return Array.Empty<LatestNewsInfo>();
        }
    }

    private static IReadOnlyList<LatestNewsInfo> GetSampleArticles(int limit)
    {
        return SampleArticles.Take(limit).ToList();
    }

    private static readonly LatestNewsInfo[] SampleArticles =
    [
        new()
        {
            Title = "Arcane launcher ready",
            Summary = "The launcher is configured for local play.",
            Text = "Log in, press Play, and the launcher will start the configured local game executable.",
            Image = "/images/launcher/bg_launcher.png"
        },
        new()
        {
            Title = "Local update mode",
            Summary = "Downloads are temporarily disabled.",
            Text = "Game update checks are off for now, so the launcher keeps the play flow focused on the installed client.",
            Image = "/images/login/bg_login.png"
        },
        new()
        {
            Title = "Settings restored",
            Summary = "Game settings can be changed from the launcher.",
            Text = "Fullscreen, rendering, resolution, bit depth, sound, FPS, language, install path, and update toggles are available from settings.",
            Image = "/images/launcher/account_background.png"
        },
        new()
        {
            Title = "Arcane news",
            Summary = "Live articles will appear here when the backend is available.",
            Text = "Configure /api/news/articles on the backend to replace these sample cards with live launcher news.",
            Image = "/images/logo.png"
        }
    ];

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class NewsListResponse
    {
        public List<NewsArticle>? Articles { get; set; }
    }

    private sealed class NewsArticle
    {
        public string? Title { get; set; }
        public string? Summary { get; set; }
        public string? Text { get; set; }
        public string? Image { get; set; }
    }
}
