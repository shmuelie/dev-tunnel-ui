using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;

namespace DevTunnelUi.ViewModels;

public sealed partial class PinnedTunnelItemViewModel : ObservableObject
{
    private readonly Func<PinnedTunnelItemViewModel, Task> onUnpin;
    private readonly Func<PinnedTunnelItemViewModel, bool, Task>? onToggleAutoHost;
    private bool suppressToggleCallback;

    public PinnedTunnelItemViewModel(
        PinnedTunnelEntry entry,
        Func<PinnedTunnelItemViewModel, Task> onUnpin,
        Func<PinnedTunnelItemViewModel, bool, Task>? onToggleAutoHost = null)
    {
        Entry = entry;
        this.onUnpin = onUnpin;
        this.onToggleAutoHost = onToggleAutoHost;
        Label = $"{entry.DisplayName ?? entry.TunnelId} ({entry.TunnelId}.{entry.ClusterId})";
        suppressToggleCallback = true;
        AutoHostOnStartup = entry.AutoHostOnStartup;
        suppressToggleCallback = false;
    }

    public PinnedTunnelEntry Entry { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool AutoHostOnStartup { get; set; }

    partial void OnAutoHostOnStartupChanged(bool value)
    {
        if (!suppressToggleCallback && onToggleAutoHost is not null)
        {
            _ = onToggleAutoHost(this, value);
        }
    }

    [RelayCommand]
    private Task UnpinAsync() => onUnpin(this);
}

public sealed partial class SettingsViewModel : ObservableObject
{
    public const string RepositoryUrl = "https://github.com/shmuelie/dev-tunnel-ui";
    public const string DocumentationUrl = "https://shmuelie.github.io/dev-tunnel-ui/";
    public const string PrivacyPolicyUrl = "https://shmuelie.github.io/dev-tunnel-ui/PRIVACY.html";
    public const string SecurityPolicyUrl = "https://shmuelie.github.io/dev-tunnel-ui/SECURITY.html";
    public const string LicenseUrl = "https://github.com/shmuelie/dev-tunnel-ui/blob/main/LICENSE";
    public const string ThirdPartyNoticesUrl = "https://github.com/shmuelie/dev-tunnel-ui/blob/main/THIRD-PARTY-NOTICES.txt";

    private readonly IAppSettingsStore settingsStore;
    private readonly IDevTunnelAuthService authService;
    private readonly IStartupTaskService startupTaskService;
    private readonly IClipboardLauncher clipboard;
    private readonly IAppInfoProvider appInfo;
    private readonly IDtsshService dtsshService;
    private readonly IMessenger messenger;

    private bool isLoading;

    public SettingsViewModel(
        IAppSettingsStore settingsStore,
        IDevTunnelAuthService authService,
        IStartupTaskService startupTaskService,
        IMessenger messenger,
        IClipboardLauncher? clipboard = null,
        IAppInfoProvider? appInfo = null,
        IDtsshService? dtsshService = null)
    {
        this.settingsStore = settingsStore;
        this.authService = authService;
        this.startupTaskService = startupTaskService;
        this.messenger = messenger;
        this.clipboard = clipboard ?? NullClipboardLauncher.Instance;
        this.appInfo = appInfo ?? DefaultAppInfoProvider.Instance;
        this.dtsshService = dtsshService ?? new DtsshService();

        StartupStatusText = "Windows Startup Task: Checking...";
        SettingsFilePath = $"Settings file: {settingsStore.FilePath}";
        AppVersionText = $"Version {this.appInfo.AppVersion}";
        AboutDescription = this.appInfo.AboutDescription;
        TokenCacheStatusNotice = authService.TokenCacheStatusNotice ?? string.Empty;
        DtsshExecutablePath = string.Empty;
        DtsshConnectTimeoutText = string.Empty;
        DtsshStatusText = string.Empty;
    }

    public IReadOnlyList<string> ProtocolChoices { get; } = ["auto", "http", "https", "ssh"];

    public IReadOnlyList<string> ThemeChoices { get; } = ["System default", "Light", "Dark"];

    public ObservableCollection<PinnedTunnelItemViewModel> PinnedTunnels { get; } = [];

    [ObservableProperty]
    public partial string AppVersionText { get; set; }

    [ObservableProperty]
    public partial string AboutDescription { get; set; }

    [ObservableProperty]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAutoHostStartupTaskHint))]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAutoHostStartupTaskHint))]
    public partial bool HasAutoHostTunnels { get; set; }

    public bool ShowAutoHostStartupTaskHint => HasAutoHostTunnels && !StartWithWindows;

    [ObservableProperty]
    public partial bool IsStartupSupported { get; set; }

    [ObservableProperty]
    public partial string StartupStatusText { get; set; }

    [ObservableProperty]
    public partial bool StartMinimizedToTray { get; set; }

    [ObservableProperty]
    public partial bool MinimizeToTrayOnClose { get; set; }

    [ObservableProperty]
    public partial bool EnableToastNotifications { get; set; }

    [ObservableProperty]
    public partial bool AutoReconnect { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDtsshCacheHint))]
    public partial bool ShareCliTokenCache { get; set; }

    [ObservableProperty]
    public partial bool AllowPlaintextTokenCache { get; set; }

    [ObservableProperty]
    public partial string TokenCacheStatusNotice { get; set; }

    public bool ShowDtsshCacheHint => !ShareCliTokenCache && ActiveDtsshSource != DtsshSourceKind.Bundled;

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

    [ObservableProperty]
    public partial string DtsshExecutablePath { get; set; }

    [ObservableProperty]
    public partial string DtsshConnectTimeoutText { get; set; }

    [ObservableProperty]
    public partial bool IsDtsshAvailable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDtsshCacheHint))]
    public partial DtsshSourceKind ActiveDtsshSource { get; set; }

    [ObservableProperty]
    public partial string DtsshStatusText { get; set; }

    [ObservableProperty]
    public partial string SettingsFilePath { get; set; }

    [ObservableProperty]
    public partial bool HasPinnedTunnels { get; set; }

    [RelayCommand]
    public async Task LoadAsync()
    {
        isLoading = true;
        try
        {
            AppSettings s = settingsStore.Current;
            SelectedThemeIndex = s.Theme switch
            {
                AppThemePreference.Light => 1,
                AppThemePreference.Dark => 2,
                _ => 0,
            };
            StartMinimizedToTray = s.StartMinimizedToTray;
            MinimizeToTrayOnClose = s.MinimizeToTrayOnClose;
            EnableToastNotifications = s.EnableToastNotifications;
            AutoReconnect = s.AutoReconnect;
            ShareCliTokenCache = s.ShareCliTokenCache;
            AllowPlaintextTokenCache = s.AllowPlaintextTokenCache;
            TokenCacheStatusNotice = authService.TokenCacheStatusNotice ?? string.Empty;
            DtsshExecutablePath = s.DtsshExecutablePath ?? string.Empty;
            DtsshConnectTimeoutText = s.DtsshConnectTimeoutSeconds?.ToString() ?? string.Empty;
            SettingsFilePath = $"Settings file: {settingsStore.FilePath}";
            RefreshDtsshDetection();

            int protoIdx = 0;
            for (int i = 0; i < ProtocolChoices.Count; i++)
            {
                if (string.Equals(ProtocolChoices[i], s.DefaultPortProtocol, StringComparison.OrdinalIgnoreCase))
                {
                    protoIdx = i;
                    break;
                }
            }

            SelectedProtocolIndex = protoIdx;

            StartupTaskStatusInfo startup = await startupTaskService.GetStatusAsync();
            IsStartupSupported = startup.IsSupported;
            StartWithWindows = startup.IsEnabled;
            StartupStatusText = $"Windows Startup Task: {startup.StatusText}";

            SyncPinnedTunnels(s.PinnedTunnels);
        }
        finally
        {
            isLoading = false;
        }
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(() => ApplyStartupTaskAsync(value), "Failed to update Windows startup setting");
        }
    }

    partial void OnStartMinimizedToTrayChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save settings");
        }
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save settings");
        }
    }

    partial void OnEnableToastNotificationsChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save settings");
        }
    }

    partial void OnAutoReconnectChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save settings");
        }
    }

    partial void OnShareCliTokenCacheChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(() => ApplyShareCliCacheAsync(value), "Failed to update token cache setting");
        }
    }

    partial void OnAllowPlaintextTokenCacheChanged(bool value)
    {
        if (!isLoading)
        {
            _ = RunSettingOperationAsync(() => ApplyAllowPlaintextTokenCacheAsync(value), "Failed to update token cache fallback setting");
        }
    }

    partial void OnSelectedThemeIndexChanged(int value)
    {
        if (!isLoading && value >= 0 && value < ThemeChoices.Count)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save theme preference");
        }
    }

    partial void OnSelectedProtocolIndexChanged(int value)
    {
        if (!isLoading && value >= 0 && value < ProtocolChoices.Count)
        {
            _ = RunSettingOperationAsync(PersistTogglesAsync, "Failed to save settings");
        }
    }

    public async Task ApplyStartupTaskAsync(bool enable)
    {
        StartupTaskStatusInfo result = await startupTaskService.SetEnabledAsync(enable);
        isLoading = true;
        try
        {
            StartWithWindows = result.IsEnabled;
            StartupStatusText = $"Windows Startup Task: {result.StatusText}";
        }
        finally
        {
            isLoading = false;
        }

        await settingsStore.SaveAsync(settingsStore.Current with { StartWithWindows = result.IsEnabled });
    }

    public async Task ApplyShareCliCacheAsync(bool share)
    {
        await PersistTogglesAsync();
        authService.Configure(settingsStore.Current.Environment, share, AllowPlaintextTokenCache);
        await authService.RefreshCurrentAccountAsync();
        TokenCacheStatusNotice = authService.TokenCacheStatusNotice ?? string.Empty;
        string sharedMsg = OperatingSystem.IsWindows()
            ? "Sharing DPAPI token cache with devtunnel.exe CLI."
            : "Sharing token cache directory with devtunnel CLI.";
        messenger.Send(new BannerMessage(
            "Token cache updated",
            share ? sharedMsg : "Using isolated DevTunnel UI token cache.",
            BannerSeverity.Informational));
    }

    public async Task ApplyAllowPlaintextTokenCacheAsync(bool allowPlaintext)
    {
        await PersistTogglesAsync();
        authService.Configure(settingsStore.Current.Environment, ShareCliTokenCache, allowPlaintext);
        await authService.RefreshCurrentAccountAsync();
        TokenCacheStatusNotice = authService.TokenCacheStatusNotice ?? string.Empty;
        messenger.Send(new BannerMessage(
            "Token cache fallback updated",
            allowPlaintext
                ? "Headless plaintext 0600 token file fallback enabled when OS keyring is unavailable."
                : "Headless sessions without an OS keyring will keep tokens in memory only.",
            BannerSeverity.Informational));
    }

    public async Task PersistTogglesAsync()
    {
        string protocol = SelectedProtocolIndex >= 0 && SelectedProtocolIndex < ProtocolChoices.Count
            ? ProtocolChoices[SelectedProtocolIndex]
            : "auto";

        AppThemePreference theme = SelectedThemeIndex switch
        {
            1 => AppThemePreference.Light,
            2 => AppThemePreference.Dark,
            _ => AppThemePreference.System,
        };

        int? timeout = ParseOptionalDtsshTimeout(out string? timeoutError);
        if (timeoutError is not null)
        {
            timeout = settingsStore.Current.DtsshConnectTimeoutSeconds;
        }

        string? dtsshPath = string.IsNullOrWhiteSpace(DtsshExecutablePath)
            ? null
            : DtsshExecutablePath.Trim();

        AppSettings next = settingsStore.Current with
        {
            Theme = theme,
            StartMinimizedToTray = StartMinimizedToTray,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            EnableToastNotifications = EnableToastNotifications,
            AutoReconnect = AutoReconnect,
            ShareCliTokenCache = ShareCliTokenCache,
            AllowPlaintextTokenCache = AllowPlaintextTokenCache,
            DefaultPortProtocol = protocol,
            DtsshExecutablePath = dtsshPath,
            DtsshConnectTimeoutSeconds = timeout,
        };
        await settingsStore.SaveAsync(next);
        messenger.Send(new SettingsChangedMessage(next));
    }

    [RelayCommand]
    public async Task SaveDtsshSettingsAsync()
    {
        int? timeout = ParseOptionalDtsshTimeout(out string? error);
        if (error is not null)
        {
            messenger.Send(new BannerMessage("Invalid dtssh timeout", error, BannerSeverity.Warning));
            return;
        }

        string? dtsshPath = string.IsNullOrWhiteSpace(DtsshExecutablePath)
            ? null
            : DtsshExecutablePath.Trim();

        await RunSettingOperationAsync(async () =>
        {
            AppSettings next = settingsStore.Current with
            {
                DtsshExecutablePath = dtsshPath,
                DtsshConnectTimeoutSeconds = timeout,
            };
            await settingsStore.SaveAsync(next);
            messenger.Send(new SettingsChangedMessage(next));
            RefreshDtsshDetection();
            messenger.Send(new BannerMessage("dtssh settings saved", DtsshStatusText, BannerSeverity.Success));
        }, "Failed to save dtssh settings");
    }

    [RelayCommand]
    public void RefreshDtsshDetection()
    {
        DtsshDetectionResult result = dtsshService.Detect(DtsshExecutablePath);
        IsDtsshAvailable = result.IsAvailable;
        ActiveDtsshSource = result.Source;
        DtsshStatusText = result.StatusText;
        messenger.Send(new SettingsChangedMessage(settingsStore.Current with
        {
            DtsshExecutablePath = string.IsNullOrWhiteSpace(DtsshExecutablePath) ? null : DtsshExecutablePath.Trim(),
        }));
    }

    private int? ParseOptionalDtsshTimeout(out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(DtsshConnectTimeoutText))
        {
            return null;
        }

        if (!int.TryParse(DtsshConnectTimeoutText.Trim(), out int seconds)
            || seconds < DtsshService.MinConnectTimeoutSeconds
            || seconds > DtsshService.MaxConnectTimeoutSeconds)
        {
            error = $"Enter a whole number between {DtsshService.MinConnectTimeoutSeconds} and {DtsshService.MaxConnectTimeoutSeconds} seconds, or leave blank for default (30s).";
            return null;
        }

        return seconds;
    }

    private Task UnpinTunnelAsync(PinnedTunnelItemViewModel item) =>
        RunSettingOperationAsync(async () =>
        {
            List<PinnedTunnelEntry> next = settingsStore.Current.PinnedTunnels
                .Where(p => !(string.Equals(p.TunnelId, item.Entry.TunnelId, StringComparison.OrdinalIgnoreCase)
                              && string.Equals(p.ClusterId, item.Entry.ClusterId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            AppSettings updated = settingsStore.Current with { PinnedTunnels = next };
            await settingsStore.SaveAsync(updated);
            messenger.Send(new SettingsChangedMessage(updated));
            SyncPinnedTunnels(next);
        }, "Failed to unpin tunnel");

    private async Task RunSettingOperationAsync(Func<Task> operation, string failureTitle)
    {
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage(failureTitle, ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    private void OpenRepository() => clipboard.OpenUrl(RepositoryUrl);

    [RelayCommand]
    private void OpenDocumentation() => clipboard.OpenUrl(DocumentationUrl);

    [RelayCommand]
    private void OpenPrivacyPolicy() => clipboard.OpenUrl(PrivacyPolicyUrl);

    [RelayCommand]
    private void OpenSecurityPolicy() => clipboard.OpenUrl(SecurityPolicyUrl);

    [RelayCommand]
    private void OpenLicense() => clipboard.OpenUrl(LicenseUrl);

    [RelayCommand]
    private void OpenThirdPartyNotices()
    {
        string target = !string.IsNullOrWhiteSpace(appInfo.ThirdPartyNoticesFilePath)
            ? appInfo.ThirdPartyNoticesFilePath
            : ThirdPartyNoticesUrl;
        clipboard.OpenUrl(target);
    }

    private Task TogglePinnedAutoHostAsync(PinnedTunnelItemViewModel item, bool enable) =>
        RunSettingOperationAsync(async () =>
        {
            List<PinnedTunnelEntry> next = settingsStore.Current.PinnedTunnels
                .Select(p =>
                    string.Equals(p.TunnelId, item.Entry.TunnelId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(p.ClusterId, item.Entry.ClusterId, StringComparison.OrdinalIgnoreCase)
                        ? p with { AutoHostOnStartup = enable }
                        : p)
                .ToList();

            AppSettings updated = settingsStore.Current with { PinnedTunnels = next };
            await settingsStore.SaveAsync(updated);
            messenger.Send(new SettingsChangedMessage(updated));
            HasAutoHostTunnels = next.Any(p => p.AutoHostOnStartup);
        }, "Failed to update auto-host setting");

    private void SyncPinnedTunnels(IReadOnlyList<PinnedTunnelEntry> pinned)
    {
        PinnedTunnels.Clear();
        foreach (PinnedTunnelEntry entry in pinned)
        {
            PinnedTunnels.Add(new PinnedTunnelItemViewModel(entry, UnpinTunnelAsync, TogglePinnedAutoHostAsync));
        }

        HasPinnedTunnels = PinnedTunnels.Count > 0;
        HasAutoHostTunnels = pinned.Any(p => p.AutoHostOnStartup);
    }

    private sealed class NullClipboardLauncher : IClipboardLauncher
    {
        public static NullClipboardLauncher Instance { get; } = new();
        public void CopyText(string? text) { }
        public void OpenUrl(string? url) { }
    }

    private sealed class DefaultAppInfoProvider : IAppInfoProvider
    {
        public static DefaultAppInfoProvider Instance { get; } = new();
        public string AppVersion => "0.1.0.0";
        public string? ThirdPartyNoticesFilePath => null;
    }
}
