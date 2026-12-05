using Launcher.Domain.News;

namespace Launcher.Application.Abstractions;

public interface INewsService
{
    Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1);
}
