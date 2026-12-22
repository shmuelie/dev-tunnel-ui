using System.Diagnostics;
using System.Drawing;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Messages;
using H.NotifyIcon;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Services;

public sealed class TrayIconController : IDisposable
{
    private readonly IDevTunnelAuthService authService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly IAppSettingsStore settingsStore;
    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly ToastNotificationService toastService;
    private readonly IMessenger messenger;

    private DispatcherQueue? dispatcher;
    private Action<string?>? showDashboard;
    private Action? quitAction;
    private TaskbarIcon? taskbarIcon;
    private Icon? currentIcon;
    private string? currentIconKey;
    private bool disposed;

    public TrayIconController(
        IDevTunnelAuthService authService,
        ITunnelSessionManager sessionManager,
        IAppSettingsStore settingsStore,
        TraceSourceRingBuffer traceBuffer,
        ToastNotificationService toastService,
        IMessenger messenger)
    {
        this.authService = authService;
        this.sessionManager = sessionManager;
        this.settingsStore = settingsStore;
        this.traceBuffer = traceBuffer;
        this.toastService = toastService;
        this.messenger = messenger;
    }

    public void Initialize(
        DispatcherQueue uiDispatcher,
        Action<string?> onShowDashboard,
        Action onQuit)
    {
        dispatcher = uiDispatcher;
        showDashboard = onShowDashboard;
        quitAction = onQuit;

        RelayCommand openCommand = new(() => showDashboard?.Invoke(null));

        taskbarIcon = new TaskbarIcon
        {
            ToolTipText = "DevTunnel UI — Idle",
            ContextMenuMode = ContextMenuMode.PopupMenu,
            NoLeftClickDelay = true,
            LeftClickCommand = openCommand,
            DoubleClickCommand = openCommand,
        };

        UpdateIconAndMenu();
        taskbarIcon.ForceCreate(enablesEfficiencyMode: false);

        sessionManager.SessionsChanged += OnStateChanged;
        authService.AccountChanged += OnAccountChanged;
        settingsStore.SettingsChanged += OnSettingsChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => ScheduleRefresh();
    private void OnAccountChanged(object? sender, AccountInfo e) => ScheduleRefresh();
    private void OnSettingsChanged(object? sender, AppSettings e) => ScheduleRefresh();

    private void ScheduleRefresh()
    {
        if (disposed || dispatcher is null)
        {
            return;
        }

        dispatcher.TryEnqueue(UpdateIconAndMenu);
    }

    private void UpdateIconAndMenu()
    {
        if (disposed || taskbarIcon is null)
        {
            return;
        }

        IReadOnlyList<TunnelSessionSnapshot> sessions = sessionManager.Sessions;
        int hosts = sessionManager.ActiveHostCount;
        int clients = sessionManager.ActiveClientCount;
        bool warning = sessionManager.HasWarningOrError || authService.CurrentAccount.Status == AuthTokenStatus.Expired;

        string iconKey = warning
            ? "tray-warning.ico"
            : (hosts + clients) > 0
                ? "tray-active.ico"
                : "tray-idle.ico";

        ApplyTrayIcon(iconKey);

        string tooltip = (hosts, clients, warning) switch
        {
            (_, _, true) when authService.CurrentAccount.Status == AuthTokenStatus.Expired =>
                "DevTunnel UI — Sign-in expired",
            (0, 0, true) => "DevTunnel UI — Connection issue",
            ( > 0, > 0, _) => $"DevTunnel UI — {hosts} hosted, {clients} connected",
            ( > 0, 0, _) => $"DevTunnel UI — Hosting {hosts} tunnel(s)",
            (0, > 0, _) => $"DevTunnel UI — Connected to {clients} tunnel(s)",
            (0, 0, false) when sessions.Any(s => s.IsConnecting) => "DevTunnel UI — Connecting...",
            _ => authService.CurrentAccount.IsSignedIn
                ? $"DevTunnel UI — Signed in ({authService.CurrentAccount.Username})"
                : "DevTunnel UI — Idle",
        };
        taskbarIcon.ToolTipText = tooltip.Length > 120 ? tooltip[..120] : tooltip;

        taskbarIcon.ContextFlyout = BuildContextMenu(sessions);
    }

    private static MenuFlyoutItem CreateMenuItem(string text, Action action) => new()
    {
        Text = text,
        Command = new RelayCommand(action),
    };

    private MenuFlyout BuildContextMenu(IReadOnlyList<TunnelSessionSnapshot> sessions)
    {
        MenuFlyout flyout = new();

        flyout.Items.Add(CreateMenuItem("Open DevTunnel UI", () => showDashboard?.Invoke(null)));

        string accountLabel = authService.CurrentAccount.IsSignedIn
            ? $"Account: {authService.CurrentAccount.Username}"
            : authService.CurrentAccount.Status == AuthTokenStatus.Expired
                ? "Account: Token expired — Sign in"
                : "Account: Sign in...";
        flyout.Items.Add(CreateMenuItem(accountLabel, () => showDashboard?.Invoke("account")));

        // Hosted Tunnel Sessions
        TunnelSessionSnapshot[] activeHosts = sessions.Where(s => s.Kind == TunnelSessionKind.Host).ToArray();
        if (activeHosts.Length > 0)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            int connectedHosts = activeHosts.Count(s => s.IsConnected);
            string hostHeaderText = connectedHosts == activeHosts.Length
                ? $"Hosted Tunnels ({connectedHosts})"
                : $"Hosted Tunnels ({connectedHosts}/{activeHosts.Length} connected)";
            MenuFlyoutSubItem hostHeader = new() { Text = hostHeaderText };
            foreach (TunnelSessionSnapshot host in activeHosts)
            {
                string statusTag = FormatTrayStatusTag(host);
                MenuFlyoutSubItem tunnelSub = new() { Text = $"{host.DisplayName} [{statusTag}]" };
                if (host.IsConnected)
                {
                    foreach (ActiveForwardedPort port in host.ForwardedPorts)
                    {
                        if (!string.IsNullOrWhiteSpace(port.PublicUri))
                        {
                            string uri = port.PublicUri;
                            tunnelSub.Items.Add(CreateMenuItem($"Copy Port {port.PortNumber} URL", () => ClipboardHelper.CopyText(uri)));
                            tunnelSub.Items.Add(CreateMenuItem($"Open Port {port.PortNumber} in Browser", () => ClipboardHelper.OpenUrl(uri)));
                        }
                    }
                }

                string key = host.SessionKey;
                string stopLabel = host.Status == ConnectionStatus.Disconnected
                    ? "Dismiss"
                    : host.IsConnecting ? "Cancel Hosting" : "Stop Hosting";
                tunnelSub.Items.Add(CreateMenuItem(stopLabel, () => _ = StopSessionFromTrayAsync(key, host.DisplayName)));
                hostHeader.Items.Add(tunnelSub);
            }

            flyout.Items.Add(hostHeader);
        }

        // Client Tunnel Sessions
        TunnelSessionSnapshot[] activeClients = sessions.Where(s => s.Kind == TunnelSessionKind.Client).ToArray();
        if (activeClients.Length > 0)
        {
            int connectedClients = activeClients.Count(s => s.IsConnected);
            string clientHeaderText = connectedClients == activeClients.Length
                ? $"Connected Tunnels ({connectedClients})"
                : $"Connected Tunnels ({connectedClients}/{activeClients.Length} connected)";
            MenuFlyoutSubItem clientHeader = new() { Text = clientHeaderText };
            foreach (TunnelSessionSnapshot client in activeClients)
            {
                string statusTag = FormatTrayStatusTag(client);
                MenuFlyoutSubItem tunnelSub = new() { Text = $"{client.DisplayName} [{statusTag}]" };
                if (client.IsConnected)
                {
                    foreach (ActiveForwardedPort port in client.ForwardedPorts)
                    {
                        string endpoint = port.PrimaryEndpoint;
                        tunnelSub.Items.Add(CreateMenuItem($"Copy {endpoint} (remote :{port.PortNumber})", () => ClipboardHelper.CopyText(endpoint)));
                    }
                }

                string key = client.SessionKey;
                string stopLabel = client.Status == ConnectionStatus.Disconnected
                    ? "Dismiss"
                    : client.IsConnecting ? "Cancel" : "Disconnect";
                tunnelSub.Items.Add(CreateMenuItem(stopLabel, () => _ = StopSessionFromTrayAsync(key, client.DisplayName)));
                clientHeader.Items.Add(tunnelSub);
            }

            flyout.Items.Add(clientHeader);
        }

        // Pinned Quick-Host Tunnels
        List<PinnedTunnelEntry> pinned = settingsStore.Current.PinnedTunnels;
        if (pinned.Count > 0)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutSubItem quickHostSub = new() { Text = "Quick Host (Pinned)" };
            foreach (PinnedTunnelEntry entry in pinned)
            {
                PinnedTunnelEntry captured = entry;
                quickHostSub.Items.Add(CreateMenuItem(
                    entry.DisplayName ?? $"{entry.TunnelId}.{entry.ClusterId}",
                    () => _ = StartPinnedHostAsync(captured)));
            }

            flyout.Items.Add(quickHostSub);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        flyout.Items.Add(CreateMenuItem("Settings", () => showDashboard?.Invoke("settings")));
        flyout.Items.Add(CreateMenuItem("Quit DevTunnel UI", () => quitAction?.Invoke()));

        return flyout;
    }

    private static string FormatTrayStatusTag(TunnelSessionSnapshot session) => session switch
    {
        { IsConnected: true } => "Connected",
        { IsConnecting: true } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => "Retrying",
        { IsConnecting: true } => "Connecting",
        { Status: ConnectionStatus.Disconnected } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => "Error",
        _ => session.Status.ToString(),
    };

    private async Task StartPinnedHostAsync(PinnedTunnelEntry entry)
    {
        string label = entry.DisplayName ?? $"{entry.TunnelId}.{entry.ClusterId}";
        try
        {
            Tunnel stub = new()
            {
                TunnelId = entry.TunnelId,
                ClusterId = entry.ClusterId,
                Name = entry.DisplayName,
            };
            await sessionManager.StartHostingAsync(stub, settingsStore.Current.AutoReconnect);
        }
        catch (Exception ex)
        {
            ReportTrayError("Quick host failed", $"Could not host {label}: {ex.Message}");
        }
    }

    private async Task StopSessionFromTrayAsync(string sessionKey, string displayName)
    {
        try
        {
            await sessionManager.StopSessionAsync(sessionKey);
        }
        catch (Exception ex)
        {
            ReportTrayError("Stop session failed", $"Could not stop {displayName}: {ex.Message}");
        }
    }

    private void ReportTrayError(string title, string message)
    {
        traceBuffer.Log(TraceEventType.Error, "Tray", $"{title}: {message}");
        messenger.Send(new BannerMessage(title, message, BannerSeverity.Error));
        if (settingsStore.Current.EnableToastNotifications)
        {
            toastService.Show(title, message);
        }
    }

    private void ApplyTrayIcon(string fileName)
    {
        if (string.Equals(currentIconKey, fileName, StringComparison.OrdinalIgnoreCase) || taskbarIcon is null)
        {
            return;
        }

        string path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            Icon nextIcon = new(path);
            taskbarIcon.UpdateIcon(nextIcon);
            currentIcon?.Dispose();
            currentIcon = nextIcon;
            currentIconKey = fileName;
        }
        catch (Exception ex)
        {
            traceBuffer.Log(TraceEventType.Warning, "Tray", $"Failed to load tray icon '{fileName}': {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        sessionManager.SessionsChanged -= OnStateChanged;
        authService.AccountChanged -= OnAccountChanged;
        settingsStore.SettingsChanged -= OnSettingsChanged;

        taskbarIcon?.Dispose();
        taskbarIcon = null;
        currentIcon?.Dispose();
        currentIcon = null;
    }
}
