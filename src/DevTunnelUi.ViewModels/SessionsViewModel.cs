using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Connections;

namespace DevTunnelUi.ViewModels;

public sealed partial class ForwardedPortItemViewModel : ObservableObject
{
    private readonly IClipboardLauncher clipboard;
    private readonly IMessenger messenger;

    public ForwardedPortItemViewModel(
        ActiveForwardedPort port,
        IClipboardLauncher clipboard,
        IMessenger messenger)
    {
        this.clipboard = clipboard;
        this.messenger = messenger;

        Endpoint = port.PrimaryEndpoint;
        Label = port.LocalPort is { } lp
            ? $"Remote :{port.PortNumber} -> 127.0.0.1:{lp} ({port.Protocol})"
            : $"Port :{port.PortNumber} ({port.Protocol}) — {port.PrimaryEndpoint}";
        CanOpenInBrowser = Endpoint.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial string Endpoint { get; set; }

    [ObservableProperty]
    public partial bool CanOpenInBrowser { get; set; }

    [RelayCommand]
    private void Copy()
    {
        clipboard.CopyText(Endpoint);
        messenger.Send(new BannerMessage("Copied", Endpoint, BannerSeverity.Success));
    }

    [RelayCommand]
    private void Open()
    {
        if (CanOpenInBrowser)
        {
            clipboard.OpenUrl(Endpoint);
        }
    }
}

public sealed partial class SessionItemViewModel : ObservableObject
{
    private readonly ITunnelSessionManager sessionManager;
    private readonly IMessenger messenger;

    public SessionItemViewModel(
        TunnelSessionSnapshot snapshot,
        ITunnelSessionManager sessionManager,
        IClipboardLauncher clipboard,
        IMessenger messenger)
    {
        this.sessionManager = sessionManager;
        this.messenger = messenger;

        SessionKey = snapshot.SessionKey;
        TunnelId = snapshot.TunnelId;
        ClusterId = snapshot.ClusterId;
        IsHost = snapshot.Kind == TunnelSessionKind.Host;
        Header = $"[{snapshot.Kind.ToString().ToUpperInvariant()}] {snapshot.DisplayName}";
        MetaLine = $"Status: {snapshot.Status}  ·  Cluster: {snapshot.ClusterId}  ·  Started: {snapshot.StartedAt.ToLocalTime():T}";
        StopButtonText = snapshot.Status switch
        {
            ConnectionStatus.Disconnected => "Dismiss",
            _ when snapshot.IsConnecting => IsHost ? "Cancel Hosting" : "Cancel",
            _ => IsHost ? "Stop Hosting" : "Disconnect",
        };
        ErrorMessage = snapshot.ErrorMessage ?? string.Empty;
        HasError = !string.IsNullOrWhiteSpace(snapshot.ErrorMessage);
        HasPorts = snapshot.ForwardedPorts.Count > 0;
        RecentEventsText = string.Join(Environment.NewLine, snapshot.RecentEvents.TakeLast(5));
        HasRecentEvents = snapshot.RecentEvents.Count > 0;

        foreach (ActiveForwardedPort port in snapshot.ForwardedPorts)
        {
            ForwardedPorts.Add(new ForwardedPortItemViewModel(port, clipboard, messenger));
        }
    }

    public string SessionKey { get; }
    public string TunnelId { get; }
    public string ClusterId { get; }

    public ObservableCollection<ForwardedPortItemViewModel> ForwardedPorts { get; } = [];

    [ObservableProperty]
    public partial string Header { get; set; }

    [ObservableProperty]
    public partial string MetaLine { get; set; }

    [ObservableProperty]
    public partial bool IsHost { get; set; }

    [ObservableProperty]
    public partial string StopButtonText { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial bool HasPorts { get; set; }

    [ObservableProperty]
    public partial string RecentEventsText { get; set; }

    [ObservableProperty]
    public partial bool HasRecentEvents { get; set; }

    [RelayCommand]
    private async Task RefreshPortsAsync()
    {
        if (!IsHost)
        {
            return;
        }

        try
        {
            await sessionManager.RefreshHostedPortsAsync(TunnelId, ClusterId);
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Refresh failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    private Task StopAsync() => sessionManager.StopSessionAsync(SessionKey);
}

public sealed partial class SessionsViewModel : ObservableObject
{
    private readonly ITunnelSessionManager sessionManager;
    private readonly IAppSettingsStore settingsStore;
    private readonly IDialogService dialogService;
    private readonly IClipboardLauncher clipboard;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;

    private bool subscribed;

    public SessionsViewModel(
        ITunnelSessionManager sessionManager,
        IAppSettingsStore settingsStore,
        IDialogService dialogService,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger)
    {
        this.sessionManager = sessionManager;
        this.settingsStore = settingsStore;
        this.dialogService = dialogService;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.messenger = messenger;
    }

    public ObservableCollection<SessionItemViewModel> Sessions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopAllCommand))]
    public partial bool HasSessions { get; set; }

    [ObservableProperty]
    public partial int ActiveHostCount { get; set; }

    [ObservableProperty]
    public partial int ActiveClientCount { get; set; }

    [ObservableProperty]
    public partial int TotalForwardedPortCount { get; set; }

    public void Activate()
    {
        if (!subscribed)
        {
            sessionManager.SessionsChanged += OnSessionsChanged;
            subscribed = true;
        }

        RebuildSessions();
    }

    public void Deactivate()
    {
        if (subscribed)
        {
            sessionManager.SessionsChanged -= OnSessionsChanged;
            subscribed = false;
        }
    }

    [RelayCommand]
    private async Task QuickHostAsync()
    {
        try
        {
            QuickHostResult? result = await dialogService.ShowQuickHostAsync(settingsStore.Current.DefaultPortProtocol);
            if (result is null)
            {
                return;
            }

            if (result.Ports.Length == 0)
            {
                messenger.Send(new BannerMessage("Invalid ports", "Enter at least one valid port number.", BannerSeverity.Warning));
                return;
            }

            await sessionManager.QuickHostAsync(
                result.Ports,
                result.Protocol,
                result.AllowAnonymous,
                result.TunnelName,
                settingsStore.Current.AutoReconnect);
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Quick host failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        try
        {
            ConnectTunnelResult? result = await dialogService.ShowConnectTunnelAsync();
            if (result is null || string.IsNullOrWhiteSpace(result.TunnelId))
            {
                return;
            }

            await sessionManager.StartConnectingAsync(
                result.TunnelId,
                result.ClusterId,
                result.AccessToken,
                settingsStore.Current.AutoReconnect);
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Connect failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSessions))]
    private async Task StopAllAsync()
    {
        await sessionManager.DisposeAllAsync();
        messenger.Send(new BannerMessage(
            "All sessions stopped",
            "Active hosts and clients have been closed.",
            BannerSeverity.Informational));
    }

    private void OnSessionsChanged(object? sender, EventArgs e) =>
        dispatcher.TryEnqueue(RebuildSessions);

    private void RebuildSessions()
    {
        Sessions.Clear();
        int hosts = 0;
        int clients = 0;
        int ports = 0;

        foreach (TunnelSessionSnapshot snapshot in sessionManager.Sessions)
        {
            Sessions.Add(new SessionItemViewModel(snapshot, sessionManager, clipboard, messenger));
            if (snapshot.IsConnected)
            {
                if (snapshot.Kind == TunnelSessionKind.Host)
                {
                    hosts++;
                }
                else
                {
                    clients++;
                }

                ports += snapshot.ForwardedPorts.Count;
            }
        }

        ActiveHostCount = hosts;
        ActiveClientCount = clients;
        TotalForwardedPortCount = ports;
        HasSessions = Sessions.Count > 0;
    }
}
