using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Launcher.Application.Abstractions;
using Launcher.Domain.News;

namespace Launcher.Infrastructure.News;

public class NewsService : INewsService
{
    private readonly HttpClient _httpClient;
    private readonly ISettingsRepository _settingsRepository;

    public NewsService(ISettingsRepository settingsRepository, IHttpClientFactory httpClientFactory)
    {
        _settingsRepository = settingsRepository;
        _httpClient = httpClientFactory.CreateClient();
        _httpClient.Timeout = TimeSpan.FromSeconds(3);
    }

    public async Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1)
    {
        var safeLimit = Math.Clamp(limit, 1, 50);
        var settings = await _settingsRepository.LoadAsync(CancellationToken.None);
        var newsApiUrl = settings.NewsApiUrl?.Trim();
        var authServerUrl = settings.AuthServerUrl?.Trim();
        var baseUrls = !string.IsNullOrWhiteSpace(newsApiUrl)
            ? [newsApiUrl]
            : new[] { authServerUrl }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var baseUrl in baseUrls)
        {
            var news = await TryGetLatestNewsFromBaseUrlAsync(baseUrl!, safeLimit);
            if (news.Count > 0)
                return news;
        }

        return GetSampleArticles(safeLimit);
    }

    private async Task<IReadOnlyList<LatestNewsInfo>> TryGetLatestNewsFromBaseUrlAsync(string baseUrl, int limit)
    {
        try
        {
            var endpoint = new Uri(new Uri(EnsureTrailingSlash(baseUrl)), $"api/news/articles?limit={limit}");
            using var response = await _httpClient.GetAsync(endpoint);
            if (!response.IsSuccessStatusCode)
                return Array.Empty<LatestNewsInfo>();

            var payload = await response.Content.ReadFromJsonAsync<NewsListResponse>(SerializerOptions);
            var articles = payload?.Articles?
                .Where(a => !string.IsNullOrWhiteSpace(a.Title))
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
        catch
        {
            return Array.Empty<LatestNewsInfo>();
        }
    }

    private static string EnsureTrailingSlash(string value)
    {
        return value.EndsWith("/", StringComparison.Ordinal) ? value : $"{value}/";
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
