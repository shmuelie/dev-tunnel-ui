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

public sealed partial class MainWindowViewModel
    : ObservableObject,
      IRecipient<BannerMessage>,
      IRecipient<NavigateMessage>,
      IRecipient<SettingsChangedMessage>,
      IDisposable
{
    private readonly IDevTunnelAuthService authService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;
    private readonly IAppSettingsStore? settingsStore;
    private readonly IDtsshService dtsshService;

    private (bool IsSignedIn, string? Username, DevTunnelEnvironment Environment) lastSessionState;

    public MainWindowViewModel(
        IDevTunnelAuthService authService,
        ITunnelSessionManager sessionManager,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        IAppSettingsStore? settingsStore = null,
        IDtsshService? dtsshService = null)
    {
        this.authService = authService;
        this.sessionManager = sessionManager;
        this.dispatcher = dispatcher;
        this.messenger = messenger;
        this.settingsStore = settingsStore;
        this.dtsshService = dtsshService ?? new DtsshService();

        AccountStatusText = "Checking sign-in...";
        EnvironmentBadgeText = FormatEnvironmentBadge(authService.CurrentEnvironment);
        IsOnline = true;
        NetworkStatusText = "Online";
        SessionBadgeText = "Idle — ready in tray";
        SelectedNavTag = "tunnels";
        BannerTitle = string.Empty;
        BannerMessage = string.Empty;
        BannerSeverity = BannerSeverity.Informational;

        lastSessionState = (authService.CurrentAccount.IsSignedIn, authService.CurrentAccount.Username, authService.CurrentEnvironment);

        authService.AccountChanged += OnAccountChanged;
        sessionManager.SessionsChanged += OnSessionsChanged;

        messenger.Register<BannerMessage>(this);
        messenger.Register<NavigateMessage>(this);
        messenger.Register<SettingsChangedMessage>(this);
        UpdateHeaderStatus();
        RefreshDtsshAvailability();
    }

    public event EventHandler<string>? NavigationRequested;

    public event EventHandler<NavigateMessage>? NavigationWithParameterRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccountStatusAutomationName))]
    public partial string AccountStatusText { get; set; }

    public string AccountStatusAutomationName => $"Account: {AccountStatusText}";

    [ObservableProperty]
    public partial string EnvironmentBadgeText { get; set; }

    [ObservableProperty]
    public partial bool IsOnline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NetworkStatusAutomationName))]
    public partial string NetworkStatusText { get; set; }

    public string NetworkStatusAutomationName => $"Network: {NetworkStatusText}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SessionBadgeAutomationName))]
    public partial string SessionBadgeText { get; set; }

    public string SessionBadgeAutomationName => $"Sessions: {SessionBadgeText}";

    [ObservableProperty]
    public partial string SelectedNavTag { get; set; }

    [ObservableProperty]
    public partial string BannerTitle { get; set; }

    [ObservableProperty]
    public partial string BannerMessage { get; set; }

    [ObservableProperty]
    public partial BannerSeverity BannerSeverity { get; set; }

    [ObservableProperty]
    public partial bool IsBannerOpen { get; set; }

    [ObservableProperty]
    public partial bool ShowBannerAccountAction { get; set; }

    [ObservableProperty]
    public partial bool IsDtsshAvailable { get; set; }

    public void RefreshDtsshAvailability(string? configuredPath = null)
    {
        string? effectivePath = configuredPath ?? settingsStore?.Current.DtsshExecutablePath;
        bool available = dtsshService.Detect(effectivePath).IsAvailable;
        IsDtsshAvailable = available;

        if (!available && string.Equals(SelectedNavTag, "ssh", StringComparison.OrdinalIgnoreCase))
        {
            SelectedNavTag = "tunnels";
            NavigateMessage fallback = new("tunnels");
            NavigationWithParameterRequested?.Invoke(this, fallback);
            NavigationRequested?.Invoke(this, "tunnels");
        }
    }

    public void Receive(SettingsChangedMessage message)
    {
        dispatcher.TryEnqueue(() => RefreshDtsshAvailability(message.Settings.DtsshExecutablePath));
    }

    public void UpdateNetworkStatus(bool isOnline, string? connectionType = null)
    {
        bool wasOnline = IsOnline;
        IsOnline = isOnline;
        NetworkStatusText = isOnline ? "Online" : "Offline";

        if (isOnline && !wasOnline)
        {
            messenger.Send(new NetworkReconnectedMessage(connectionType ?? "Unknown"));
        }
    }

    public void Receive(BannerMessage message)
    {
        dispatcher.TryEnqueue(() =>
        {
            BannerTitle = message.Title;
            BannerMessage = message.Message;
            BannerSeverity = message.Severity;
            ShowBannerAccountAction = message.ShowAccountAction;
            IsBannerOpen = true;
        });
    }

    public void Receive(NavigateMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.PageTag))
        {
            return;
        }

        dispatcher.TryEnqueue(() =>
        {
            SelectedNavTag = message.PageTag;
            NavigationWithParameterRequested?.Invoke(this, message);
            NavigationRequested?.Invoke(this, message.PageTag);
        });
    }

    [RelayCommand]
    private void DismissBanner()
    {
        IsBannerOpen = false;
        ShowBannerAccountAction = false;
    }

    [RelayCommand]
    private void OpenAccountFromBanner()
    {
        DismissBanner();
        messenger.Send(new NavigateMessage("account"));
    }

    private void OnAccountChanged(object? sender, AccountInfo e) =>
        dispatcher.TryEnqueue(() =>
        {
            UpdateHeaderStatus();
            var nextState = (e.IsSignedIn, e.Username, authService.CurrentEnvironment);
            if (nextState != lastSessionState)
            {
                lastSessionState = nextState;
                messenger.Send(new AccountSessionChangedMessage(e.IsSignedIn, authService.CurrentEnvironment));
            }
        });

    private void OnSessionsChanged(object? sender, EventArgs e) =>
        dispatcher.TryEnqueue(UpdateHeaderStatus);

    private void UpdateHeaderStatus()
    {
        AccountInfo acct = authService.CurrentAccount;
        EnvironmentBadgeText = FormatEnvironmentBadge(authService.CurrentEnvironment);
        AccountStatusText = acct.IsSignedIn
            ? $"{acct.Username} ({authService.CurrentEnvironment.ToCliName()})"
            : acct.Status == AuthTokenStatus.Expired
                ? $"Expired: {acct.Username}"
                : "Not signed in";

        int hosts = sessionManager.ActiveHostCount;
        int clients = sessionManager.ActiveClientCount;
        SessionBadgeText = (hosts, clients) switch
        {
            (0, 0) => "Idle — ready in tray",
            (> 0, 0) => $"Hosting {hosts} tunnel(s)",
            (0, > 0) => $"Connected to {clients} tunnel(s)",
            _ => $"{hosts} hosted · {clients} connected",
        };
    }

    private static string FormatEnvironmentBadge(DevTunnelEnvironment environment) => environment switch
    {
        DevTunnelEnvironment.Staging => "STAGING",
        DevTunnelEnvironment.Development => "DEV",
        _ => "PROD",
    };

    public void Dispose()
    {
        messenger.UnregisterAll(this);
        authService.AccountChanged -= OnAccountChanged;
        sessionManager.SessionsChanged -= OnSessionsChanged;
    }
}
