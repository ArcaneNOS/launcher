using Launcher.Application.Settings;
using Launcher.Domain.Settings;

namespace Launcher.App.Core;

public sealed class LauncherSettingsState
{
    private readonly ISaveSettingsUseCase _saveSettingsUseCase;
    private readonly Launcher.Application.Abstractions.ISettingsRepository _settingsRepository;

    public LauncherSettingsState(
        Launcher.Application.Abstractions.ISettingsRepository settingsRepository,
        ISaveSettingsUseCase saveSettingsUseCase)
    {
        _settingsRepository = settingsRepository;
        _saveSettingsUseCase = saveSettingsUseCase;
    }

    public LauncherSettings Current { get; private set; } = new();

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        Current = await _settingsRepository.LoadAsync(cancellationToken);
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _saveSettingsUseCase.ExecuteAsync(Current, cancellationToken);
    }
}