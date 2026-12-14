using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;

namespace DevTunnelUi.ViewModels;

public sealed partial class MainWindowViewModel
    : ObservableObject,
      IRecipient<BannerMessage>,
      IRecipient<NavigateMessage>,
      IDisposable
{
    private readonly IDevTunnelAuthService authService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;

    public MainWindowViewModel(
        IDevTunnelAuthService authService,
        ITunnelSessionManager sessionManager,
        IUiDispatcher dispatcher,
        IMessenger messenger)
    {
        this.authService = authService;
        this.sessionManager = sessionManager;
        this.dispatcher = dispatcher;
        this.messenger = messenger;

        AccountStatusText = "Checking sign-in...";
        SessionBadgeText = "Idle — ready in tray";
        SelectedNavTag = "tunnels";
        BannerTitle = string.Empty;
        BannerMessage = string.Empty;
        BannerSeverity = BannerSeverity.Informational;

        authService.AccountChanged += OnAccountChanged;
        sessionManager.SessionsChanged += OnSessionsChanged;

        messenger.Register<BannerMessage>(this);
        messenger.Register<NavigateMessage>(this);
        UpdateHeaderStatus();
    }

    public event EventHandler<string>? NavigationRequested;

    [ObservableProperty]
    public partial string AccountStatusText { get; set; }

    [ObservableProperty]
    public partial string SessionBadgeText { get; set; }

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

    public void Receive(BannerMessage message)
    {
        dispatcher.TryEnqueue(() =>
        {
            BannerTitle = message.Title;
            BannerMessage = message.Message;
            BannerSeverity = message.Severity;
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
            NavigationRequested?.Invoke(this, message.PageTag);
        });
    }

    [RelayCommand]
    private void DismissBanner()
    {
        IsBannerOpen = false;
    }

    private void OnAccountChanged(object? sender, AccountInfo e) =>
        dispatcher.TryEnqueue(UpdateHeaderStatus);

    private void OnSessionsChanged(object? sender, EventArgs e) =>
        dispatcher.TryEnqueue(UpdateHeaderStatus);

    private void UpdateHeaderStatus()
    {
        AccountInfo acct = authService.CurrentAccount;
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

    public void Dispose()
    {
        messenger.UnregisterAll(this);
        authService.AccountChanged -= OnAccountChanged;
        sessionManager.SessionsChanged -= OnSessionsChanged;
    }
}
