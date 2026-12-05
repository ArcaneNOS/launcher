using Launcher.Application.Abstractions;
using Launcher.Application.Common;
using Launcher.Domain.Settings;

namespace Launcher.Application.Settings;

public sealed class SaveSettingsUseCase : ISaveSettingsUseCase
{
    private readonly ISettingsRepository _settingsRepository;

    public SaveSettingsUseCase(ISettingsRepository settingsRepository)
    {
        _settingsRepository = settingsRepository;
    }

    public async Task<ApplicationResult<LauncherSettings>> ExecuteAsync(
        LauncherSettings settings,
        CancellationToken cancellationToken = default)
    {
        await _settingsRepository.SaveAsync(settings, cancellationToken);

        return ApplicationResult<LauncherSettings>.Ok(settings);
    }
}
