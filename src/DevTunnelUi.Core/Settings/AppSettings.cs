using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Settings;

public enum AppThemePreference
{
    System,
    Light,
    Dark,
}

public sealed record WindowBoundsState(int X, int Y, int Width, int Height, bool IsMaximized);

public sealed record AppSettings
{
    public DevTunnelEnvironment Environment { get; init; } = DevTunnelEnvironment.Production;
    public AppThemePreference Theme { get; init; } = AppThemePreference.System;
    public bool ShareCliTokenCache { get; init; } = true;
    public bool StartWithWindows { get; init; }
    public bool StartMinimizedToTray { get; init; }
    public bool MinimizeToTrayOnClose { get; init; } = true;
    public bool EnableToastNotifications { get; init; } = true;
    public bool AutoReconnect { get; init; } = true;
    public string DefaultPortProtocol { get; init; } = "auto";
    public string? DtsshExecutablePath { get; init; }
    public int? DtsshConnectTimeoutSeconds { get; init; }
    public WindowBoundsState? WindowBounds { get; init; }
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
