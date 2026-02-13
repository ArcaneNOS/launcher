using Launcher.Models;

namespace Launcher.Services.Interfaces;

public interface INewsService
{
    Task<IReadOnlyList<LatestNewsInfo>> GetLatestNewsAsync(int limit = 1);
}
