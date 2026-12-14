using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Settings;

public sealed record AppSettings
{
    public DevTunnelEnvironment Environment { get; init; } = DevTunnelEnvironment.Production;
    public bool ShareCliTokenCache { get; init; } = true;
    public bool StartWithWindows { get; init; }
    public bool StartMinimizedToTray { get; init; }
    public bool MinimizeToTrayOnClose { get; init; } = true;
    public bool EnableToastNotifications { get; init; } = true;
    public bool AutoReconnect { get; init; } = true;
    public string DefaultPortProtocol { get; init; } = "auto";
    public List<PinnedTunnelEntry> PinnedTunnels { get; init; } = [];
}

public interface IAppSettingsStore
{
    string FilePath { get; }
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
