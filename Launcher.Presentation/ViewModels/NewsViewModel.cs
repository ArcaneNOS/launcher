using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Launcher.Application.Abstractions;
using Launcher.Domain.News;
using Launcher.Presentation.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Presentation.ViewModels;

/// <summary>
///     Drives the home page news panel: the featured article plus up to three thumbnails
///     that can be promoted to the featured slot.
/// </summary>
public partial class NewsViewModel : ViewModelBase
{
    private readonly INewsService _newsService;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly ILogger _logger;
    private readonly List<LatestNewsInfo> _latestNewsArticles = new();
    private readonly List<int> _thumbnailNewsIndices = new();
    private int _selectedNewsIndex = -1;

    [ObservableProperty] private bool _isNewsLoading;
    [ObservableProperty] private string _latestNewsSummary = string.Empty;
    [ObservableProperty] private string _latestNewsText = string.Empty;
    [ObservableProperty] private string _latestNewsTitle = string.Empty;
    [ObservableProperty] private string _latestNewsImageUrl = string.Empty;
    [ObservableProperty] private string _latestNewsThumbnail1Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail1Index = -1;
    [ObservableProperty] private string _latestNewsThumbnail2Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail2Index = -1;
    [ObservableProperty] private string _latestNewsThumbnail3Url = string.Empty;
    [ObservableProperty] private int _latestNewsThumbnail3Index = -1;

    public NewsViewModel(
        INewsService newsService,
        IUiDispatcher uiDispatcher,
        ILogger? logger = null)
    {
        _newsService = newsService;
        _uiDispatcher = uiDispatcher;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Reloads the news panel in the background; safe to call repeatedly.</summary>
    public void Refresh()
    {
        IsNewsLoading = true;
        _ = LoadLatestNewsAsync();
    }

    private async Task LoadLatestNewsAsync()
    {
        IReadOnlyList<LatestNewsInfo> latestNews;
        try
        {
            latestNews = await _newsService.GetLatestNewsAsync(4);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Loading latest news failed; the news panel stays empty");
            latestNews = Array.Empty<LatestNewsInfo>();
        }

        _uiDispatcher.Invoke(() =>
        {
            ApplyLatestNews(latestNews);
            IsNewsLoading = false;
        });
    }

    private void ApplyLatestNews(IReadOnlyList<LatestNewsInfo> latestNews)
    {
        _latestNewsArticles.Clear();
        _latestNewsArticles.AddRange(latestNews);
        _thumbnailNewsIndices.Clear();

        if (_latestNewsArticles.Count == 0)
        {
            LatestNewsTitle = string.Empty;
            LatestNewsSummary = string.Empty;
            LatestNewsText = string.Empty;
            LatestNewsImageUrl = string.Empty;
            LatestNewsThumbnail1Url = string.Empty;
            LatestNewsThumbnail1Index = -1;
            LatestNewsThumbnail2Url = string.Empty;
            LatestNewsThumbnail2Index = -1;
            LatestNewsThumbnail3Url = string.Empty;
            LatestNewsThumbnail3Index = -1;
            _selectedNewsIndex = -1;
            return;
        }

        _selectedNewsIndex = 0;
        _thumbnailNewsIndices.AddRange(
            _latestNewsArticles
                .Select((news, index) => new { news, index })
                .Where(x => x.index != _selectedNewsIndex && !string.IsNullOrWhiteSpace(x.news.Image))
                .Select(x => x.index)
                .Take(3));

        RefreshNewsDisplay();
    }

    [RelayCommand]
    private void SelectNews(object? thumbnailSlotParameter)
    {
        var thumbnailSlot = thumbnailSlotParameter switch
        {
            int i => i,
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => -1
        };

        if (thumbnailSlot < 0 || thumbnailSlot >= _thumbnailNewsIndices.Count || _selectedNewsIndex < 0)
            return;

        var nextSelectedIndex = _thumbnailNewsIndices[thumbnailSlot];
        _thumbnailNewsIndices.RemoveAt(thumbnailSlot);

        if (_selectedNewsIndex >= 0 && _selectedNewsIndex < _latestNewsArticles.Count)
        {
            var previousMain = _latestNewsArticles[_selectedNewsIndex];
            if (!string.IsNullOrWhiteSpace(previousMain.Image))
            {
                _thumbnailNewsIndices.Remove(_selectedNewsIndex);
                _thumbnailNewsIndices.Add(_selectedNewsIndex);
            }
        }

        _selectedNewsIndex = nextSelectedIndex;

        while (_thumbnailNewsIndices.Count > 3)
            _thumbnailNewsIndices.RemoveAt(0);

        RefreshNewsDisplay();
    }

    private void RefreshNewsDisplay()
    {
        if (_selectedNewsIndex < 0 || _selectedNewsIndex >= _latestNewsArticles.Count)
            return;

        var selectedNews = _latestNewsArticles[_selectedNewsIndex];
        LatestNewsTitle = selectedNews.Title;
        LatestNewsSummary = selectedNews.Summary;
        LatestNewsText = FormatNewsBody(selectedNews.Text);
        LatestNewsImageUrl = selectedNews.Image;

        LatestNewsThumbnail1Index = _thumbnailNewsIndices.Count > 0 ? _thumbnailNewsIndices[0] : -1;
        LatestNewsThumbnail2Index = _thumbnailNewsIndices.Count > 1 ? _thumbnailNewsIndices[1] : -1;
        LatestNewsThumbnail3Index = _thumbnailNewsIndices.Count > 2 ? _thumbnailNewsIndices[2] : -1;

        LatestNewsThumbnail1Url = LatestNewsThumbnail1Index >= 0 && LatestNewsThumbnail1Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail1Index].Image
            : string.Empty;
        LatestNewsThumbnail2Url = LatestNewsThumbnail2Index >= 0 && LatestNewsThumbnail2Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail2Index].Image
            : string.Empty;
        LatestNewsThumbnail3Url = LatestNewsThumbnail3Index >= 0 && LatestNewsThumbnail3Index < _latestNewsArticles.Count
            ? _latestNewsArticles[LatestNewsThumbnail3Index].Image
            : string.Empty;
    }

    private static string FormatNewsBody(string value, int maxCharsPerLine = 78)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var outputLines = new List<string>();
        var paragraphs = value.Replace("\r\n", "\n").Split('\n');

        foreach (var paragraphRaw in paragraphs)
        {
            var normalizedParagraph = string.Join(' ', paragraphRaw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (string.IsNullOrWhiteSpace(normalizedParagraph))
                continue;

            var lineBuilder = new StringBuilder();
            var words = normalizedParagraph.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var word in words)
            {
                if (lineBuilder.Length == 0)
                {
                    lineBuilder.Append(word);
                    continue;
                }

                if (lineBuilder.Length + 1 + word.Length <= maxCharsPerLine)
                {
                    lineBuilder.Append(' ').Append(word);
                    continue;
                }

                outputLines.Add(lineBuilder.ToString());
                lineBuilder.Clear();
                lineBuilder.Append(word);
            }

            if (lineBuilder.Length > 0)
                outputLines.Add(lineBuilder.ToString());
        }

        return string.Join(Environment.NewLine, outputLines);
    }
}
