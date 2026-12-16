using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;

namespace DevTunnelUi.ViewModels;

public sealed partial class PinnedTunnelItemViewModel : ObservableObject
{
    private readonly Func<PinnedTunnelItemViewModel, Task> onUnpin;

    public PinnedTunnelItemViewModel(
        PinnedTunnelEntry entry,
        Func<PinnedTunnelItemViewModel, Task> onUnpin)
    {
        Entry = entry;
        this.onUnpin = onUnpin;
        Label = $"{entry.DisplayName ?? entry.TunnelId} ({entry.TunnelId}.{entry.ClusterId})";
    }

    public PinnedTunnelEntry Entry { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [RelayCommand]
    private Task UnpinAsync() => onUnpin(this);
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IAppSettingsStore settingsStore;
    private readonly IDevTunnelAuthService authService;
    private readonly IStartupTaskService startupTaskService;
    private readonly IMessenger messenger;

    private bool isLoading;

    public SettingsViewModel(
        IAppSettingsStore settingsStore,
        IDevTunnelAuthService authService,
        IStartupTaskService startupTaskService,
        IMessenger messenger)
    {
        this.settingsStore = settingsStore;
        this.authService = authService;
        this.startupTaskService = startupTaskService;
        this.messenger = messenger;

        StartupStatusText = "Windows Startup Task: Checking...";
        SettingsFilePath = $"Settings file: {settingsStore.FilePath}";
    }

    public IReadOnlyList<string> ProtocolChoices { get; } = ["auto", "http", "https", "ssh"];

    public IReadOnlyList<string> ThemeChoices { get; } = ["System default", "Light", "Dark"];

    public ObservableCollection<PinnedTunnelItemViewModel> PinnedTunnels { get; } = [];

    [ObservableProperty]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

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
    public partial bool ShareCliTokenCache { get; set; }

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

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
            SettingsFilePath = $"Settings file: {settingsStore.FilePath}";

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
        authService.Configure(settingsStore.Current.Environment, share);
        await authService.RefreshCurrentAccountAsync();
        messenger.Send(new BannerMessage(
            "Token cache updated",
            share
                ? "Sharing DPAPI token cache with devtunnel.exe CLI."
                : "Using isolated DevTunnel UI token cache.",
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

        AppSettings next = settingsStore.Current with
        {
            Theme = theme,
            StartMinimizedToTray = StartMinimizedToTray,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            EnableToastNotifications = EnableToastNotifications,
            AutoReconnect = AutoReconnect,
            ShareCliTokenCache = ShareCliTokenCache,
            DefaultPortProtocol = protocol,
        };
        await settingsStore.SaveAsync(next);
        messenger.Send(new SettingsChangedMessage(next));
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

    private void SyncPinnedTunnels(IReadOnlyList<PinnedTunnelEntry> pinned)
    {
        PinnedTunnels.Clear();
        foreach (PinnedTunnelEntry entry in pinned)
        {
            PinnedTunnels.Add(new PinnedTunnelItemViewModel(entry, UnpinTunnelAsync));
        }

        HasPinnedTunnels = PinnedTunnels.Count > 0;
    }
}
