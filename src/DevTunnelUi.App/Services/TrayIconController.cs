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
using H.NotifyIcon.Core;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Services;

public sealed class TrayIconController : IDisposable
{
    private const string OpenWindowGlyph = "\uE8A7";
    private const string AccountGlyph = "\uE77B";
    private const string HostedTunnelsGlyph = "\uE839";
    private const string ConnectedTunnelsGlyph = "\uE703";
    private const string ConnectedStatusGlyph = "\uE930";
    private const string ConnectingStatusGlyph = "\uE72C";
    private const string WarningStatusGlyph = "\uE7BA";
    private const string CopyGlyph = "\uE8C8";
    private const string BrowserGlyph = "\uE774";
    private const string StopGlyph = "\uE71A";
    private const string CancelGlyph = "\uE711";
    private const string PinGlyph = "\uE718";
    private const string PlayGlyph = "\uE768";
    private const string SettingsGlyph = "\uE713";
    private const string QuitGlyph = "\uE7E8";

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
    private TrayContextMenuHost? contextMenuHost;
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

        contextMenuHost = new TrayContextMenuHost(uiDispatcher);
        contextMenuHost.ApplyTheme(settingsStore.Current.Theme);

        RelayCommand openCommand = new(() => showDashboard?.Invoke(null));
        RelayCommand contextMenuCommand = new(() => ShowContextMenu(preferIconRect: false));

        taskbarIcon = new TaskbarIcon
        {
            ToolTipText = "DevTunnel UI — Idle",
            NoLeftClickDelay = true,
            LeftClickCommand = openCommand,
            DoubleClickCommand = openCommand,
            RightClickCommand = contextMenuCommand,
        };

        UpdateIconAndTooltip();
        taskbarIcon.ForceCreate(enablesEfficiencyMode: false);
        taskbarIcon.TrayIcon.MessageWindow.KeyboardEventReceived += OnTrayKeyboardEventReceived;

        sessionManager.SessionsChanged += OnStateChanged;
        authService.AccountChanged += OnAccountChanged;
        settingsStore.SettingsChanged += OnSettingsChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => ScheduleRefresh();
    private void OnAccountChanged(object? sender, AccountInfo e) => ScheduleRefresh();

    private void OnSettingsChanged(object? sender, AppSettings e)
    {
        if (disposed || dispatcher is null)
        {
            return;
        }

        dispatcher.TryEnqueue(() =>
        {
            contextMenuHost?.ApplyTheme(e.Theme);
            UpdateIconAndTooltip();
        });
    }

    private void OnTrayKeyboardEventReceived(object? sender, MessageWindow.KeyboardEventReceivedEventArgs e)
    {
        if (e.KeyboardEvent == KeyboardEvent.ContextMenu)
        {
            ShowContextMenu(preferIconRect: true);
        }
        else if (e.KeyboardEvent is KeyboardEvent.KeySelect or KeyboardEvent.Select)
        {
            dispatcher?.TryEnqueue(() => showDashboard?.Invoke(null));
        }
    }

    private void ShowContextMenu(bool preferIconRect)
    {
        if (disposed || dispatcher is null || taskbarIcon is null || contextMenuHost is null)
        {
            return;
        }

        dispatcher.TryEnqueue(() =>
        {
            if (disposed || taskbarIcon is null || contextMenuHost is null)
            {
                return;
            }

            contextMenuHost.ApplyTheme(settingsStore.Current.Theme);
            MenuFlyout flyout = BuildContextMenu(sessionManager.Sessions);
            nint trayHwnd = taskbarIcon.TrayIcon.WindowHandle;
            Guid trayId = taskbarIcon.TrayIcon.Id;
            contextMenuHost.Show(flyout, trayHwnd, trayId, preferIconRect);
        });
    }

    private void ScheduleRefresh()
    {
        if (disposed || dispatcher is null)
        {
            return;
        }

        dispatcher.TryEnqueue(UpdateIconAndTooltip);
    }

    private void UpdateIconAndTooltip()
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
    }

    private static FontIcon CreateIcon(string glyph) => new() { Glyph = glyph };

    private static MenuFlyoutItem CreateMenuItem(string text, Action action, string glyph) => new()
    {
        Text = text,
        Icon = CreateIcon(glyph),
        Command = new RelayCommand(action),
    };

    private static MenuFlyoutSubItem CreateSubItem(string text, string glyph) => new()
    {
        Text = text,
        Icon = CreateIcon(glyph),
    };

    private MenuFlyout BuildContextMenu(IReadOnlyList<TunnelSessionSnapshot> sessions)
    {
        MenuFlyout flyout = new();

        flyout.Items.Add(CreateMenuItem("Open DevTunnel UI", () => showDashboard?.Invoke(null), OpenWindowGlyph));

        string accountLabel = authService.CurrentAccount.IsSignedIn
            ? $"Account: {authService.CurrentAccount.Username}"
            : authService.CurrentAccount.Status == AuthTokenStatus.Expired
                ? "Account: Token expired — Sign in"
                : "Account: Sign in...";
        string accountGlyph = authService.CurrentAccount.Status == AuthTokenStatus.Expired
            ? WarningStatusGlyph
            : AccountGlyph;
        flyout.Items.Add(CreateMenuItem(accountLabel, () => showDashboard?.Invoke("account"), accountGlyph));

        // Hosted Tunnel Sessions
        TunnelSessionSnapshot[] activeHosts = sessions.Where(s => s.Kind == TunnelSessionKind.Host).ToArray();
        if (activeHosts.Length > 0)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            int connectedHosts = activeHosts.Count(s => s.IsConnected);
            string hostHeaderText = connectedHosts == activeHosts.Length
                ? $"Hosted Tunnels ({connectedHosts})"
                : $"Hosted Tunnels ({connectedHosts}/{activeHosts.Length} connected)";
            MenuFlyoutSubItem hostHeader = CreateSubItem(hostHeaderText, HostedTunnelsGlyph);
            foreach (TunnelSessionSnapshot host in activeHosts)
            {
                string statusTag = FormatTrayStatusTag(host);
                MenuFlyoutSubItem tunnelSub = CreateSubItem($"{host.DisplayName} [{statusTag}]", ResolveSessionGlyph(host));
                if (host.IsConnected)
                {
                    foreach (ActiveForwardedPort port in host.ForwardedPorts)
                    {
                        if (!string.IsNullOrWhiteSpace(port.PublicUri))
                        {
                            string uri = port.PublicUri;
                            tunnelSub.Items.Add(CreateMenuItem($"Copy Port {port.PortNumber} URL", () => ClipboardHelper.CopyText(uri), CopyGlyph));
                            tunnelSub.Items.Add(CreateMenuItem($"Open Port {port.PortNumber} in Browser", () => ClipboardHelper.OpenUrl(uri), BrowserGlyph));
                        }
                    }
                }

                string key = host.SessionKey;
                bool isCancelOrDismiss = host.Status == ConnectionStatus.Disconnected || host.IsConnecting;
                string stopLabel = host.Status == ConnectionStatus.Disconnected
                    ? "Dismiss"
                    : host.IsConnecting ? "Cancel Hosting" : "Stop Hosting";
                tunnelSub.Items.Add(CreateMenuItem(
                    stopLabel,
                    () => _ = StopSessionFromTrayAsync(key, host.DisplayName),
                    isCancelOrDismiss ? CancelGlyph : StopGlyph));
                hostHeader.Items.Add(tunnelSub);
            }

            flyout.Items.Add(hostHeader);
        }

        // Client Tunnel Sessions
        TunnelSessionSnapshot[] activeClients = sessions.Where(s => s.Kind == TunnelSessionKind.Client).ToArray();
        if (activeClients.Length > 0)
        {
            if (activeHosts.Length == 0)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
            }

            int connectedClients = activeClients.Count(s => s.IsConnected);
            string clientHeaderText = connectedClients == activeClients.Length
                ? $"Connected Tunnels ({connectedClients})"
                : $"Connected Tunnels ({connectedClients}/{activeClients.Length} connected)";
            MenuFlyoutSubItem clientHeader = CreateSubItem(clientHeaderText, ConnectedTunnelsGlyph);
            foreach (TunnelSessionSnapshot client in activeClients)
            {
                string statusTag = FormatTrayStatusTag(client);
                MenuFlyoutSubItem tunnelSub = CreateSubItem($"{client.DisplayName} [{statusTag}]", ResolveSessionGlyph(client));
                if (client.IsConnected)
                {
                    foreach (ActiveForwardedPort port in client.ForwardedPorts)
                    {
                        string endpoint = port.PrimaryEndpoint;
                        tunnelSub.Items.Add(CreateMenuItem($"Copy {endpoint} (remote :{port.PortNumber})", () => ClipboardHelper.CopyText(endpoint), CopyGlyph));
                    }
                }

                string key = client.SessionKey;
                bool isCancelOrDismiss = client.Status == ConnectionStatus.Disconnected || client.IsConnecting;
                string stopLabel = client.Status == ConnectionStatus.Disconnected
                    ? "Dismiss"
                    : client.IsConnecting ? "Cancel" : "Disconnect";
                tunnelSub.Items.Add(CreateMenuItem(
                    stopLabel,
                    () => _ = StopSessionFromTrayAsync(key, client.DisplayName),
                    isCancelOrDismiss ? CancelGlyph : StopGlyph));
                clientHeader.Items.Add(tunnelSub);
            }

            flyout.Items.Add(clientHeader);
        }

        // Pinned Quick-Host Tunnels
        List<PinnedTunnelEntry> pinned = settingsStore.Current.PinnedTunnels;
        if (pinned.Count > 0)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutSubItem quickHostSub = CreateSubItem("Quick Host (Pinned)", PinGlyph);
            foreach (PinnedTunnelEntry entry in pinned)
            {
                PinnedTunnelEntry captured = entry;
                quickHostSub.Items.Add(CreateMenuItem(
                    entry.DisplayName ?? $"{entry.TunnelId}.{entry.ClusterId}",
                    () => _ = StartPinnedHostAsync(captured),
                    PlayGlyph));
            }

            flyout.Items.Add(quickHostSub);
        }

        flyout.Items.Add(new MenuFlyoutSeparator());

        flyout.Items.Add(CreateMenuItem("Settings", () => showDashboard?.Invoke("settings"), SettingsGlyph));
        flyout.Items.Add(CreateMenuItem("Quit DevTunnel UI", () => quitAction?.Invoke(), QuitGlyph));

        return flyout;
    }

    private static string ResolveSessionGlyph(TunnelSessionSnapshot session) => session switch
    {
        { IsConnected: true } => ConnectedStatusGlyph,
        { IsConnecting: true } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => WarningStatusGlyph,
        { IsConnecting: true } => ConnectingStatusGlyph,
        { Status: ConnectionStatus.Disconnected } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => WarningStatusGlyph,
        _ => CancelGlyph,
    };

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

        if (taskbarIcon is not null)
        {
            taskbarIcon.TrayIcon.MessageWindow.KeyboardEventReceived -= OnTrayKeyboardEventReceived;
            taskbarIcon.Dispose();
            taskbarIcon = null;
        }

        contextMenuHost?.Dispose();
        contextMenuHost = null;
        currentIcon?.Dispose();
        currentIcon = null;
    }
}
