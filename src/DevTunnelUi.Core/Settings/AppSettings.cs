using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Settings;

public enum AppThemePreference
{
    System,
    Light,
    Dark,
}

public enum MachineSshHostMode
{
    UserMode,
    SystemService,
}

public sealed record WindowBoundsState(int X, int Y, int Width, int Height, bool IsMaximized);

public sealed record AppSettings
{
    public DevTunnelEnvironment Environment { get; set; } = DevTunnelEnvironment.Production;
    public AppThemePreference Theme { get; set; } = AppThemePreference.System;
    public bool ShareCliTokenCache { get; set; } = true;
    public bool AllowPlaintextTokenCache { get; set; }
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool EnableToastNotifications { get; set; } = true;
    public bool AutoReconnect { get; set; } = true;
    public string DefaultPortProtocol { get; set; } = "auto";
    public string? DtsshExecutablePath { get; set; }
    public int? DtsshConnectTimeoutSeconds { get; set; }
    public MachineSshHostMode MachineSshHostMode { get; set; } = MachineSshHostMode.UserMode;
    public ushort UserModeSshPort { get; set; } = 2222;
    public string? UserModeSshdExecutablePath { get; set; }
    public string? MachineSshTunnelId { get; set; }
    public string? MachineSshClusterId { get; set; }
    public WindowBoundsState? WindowBounds { get; set; }
    public List<PinnedTunnelEntry> PinnedTunnels { get; set; } = [];
}

public interface IAppSettingsStore
{
    string FilePath { get; }
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
