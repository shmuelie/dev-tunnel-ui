using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Dialogs;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels;

public sealed partial class TunnelItemViewModel : ObservableObject
{
    public TunnelItemViewModel(
        Tunnel tunnel,
        string title,
        string subtitle,
        string statsLine,
        string liveBadge)
    {
        Tunnel = tunnel;
        Title = title;
        Subtitle = subtitle;
        StatsLine = statsLine;
        LiveBadge = liveBadge;
    }

    public Tunnel Tunnel { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial string Subtitle { get; set; }

    [ObservableProperty]
    public partial string StatsLine { get; set; }

    [ObservableProperty]
    public partial string LiveBadge { get; set; }
}

public sealed partial class PortItemViewModel : ObservableObject
{
    private readonly IClipboardLauncher clipboard;
    private readonly IMessenger messenger;
    private readonly Func<TunnelPort, Task> onEdit;
    private readonly Func<ushort, Task> onRemove;
    private readonly Action<TunnelPort>? onCopyDtsshCommand;
    private readonly Action<TunnelPort>? onCopyDtsshConfig;
    private readonly Action<TunnelPort>? onLaunchDtsshTerminal;
    private readonly Func<TunnelPort, Task>? onSaveDtsshConfig;

    public PortItemViewModel(
        TunnelPort port,
        TunnelEndpoint? endpoint,
        IClipboardLauncher clipboard,
        IMessenger messenger,
        Func<TunnelPort, Task> onEdit,
        Func<ushort, Task> onRemove,
        bool hasDtsshActions = false,
        bool canLaunchDtsshTerminal = false,
        Action<TunnelPort>? onCopyDtsshCommand = null,
        Action<TunnelPort>? onCopyDtsshConfig = null,
        Action<TunnelPort>? onLaunchDtsshTerminal = null,
        Func<TunnelPort, Task>? onSaveDtsshConfig = null)
    {
        Port = port;
        this.clipboard = clipboard;
        this.messenger = messenger;
        this.onEdit = onEdit;
        this.onRemove = onRemove;
        this.onCopyDtsshCommand = onCopyDtsshCommand;
        this.onCopyDtsshConfig = onCopyDtsshConfig;
        this.onLaunchDtsshTerminal = onLaunchDtsshTerminal;
        this.onSaveDtsshConfig = onSaveDtsshConfig;

        string namePart = string.IsNullOrWhiteSpace(port.Name) ? string.Empty : $" — {port.Name}";
        HeaderText = $"Port {port.PortNumber} ({port.Protocol ?? TunnelProtocol.Auto}){namePart}";
        PublicUri = port.PortForwardingUris?.FirstOrDefault()
            ?? (endpoint is not null ? TunnelEndpoint.GetPortUri(endpoint, port.PortNumber)?.ToString() : null)
            ?? string.Empty;
        InspectionUri = port.InspectionUri ?? string.Empty;
        SshCommand = (endpoint is not null ? TunnelEndpoint.GetPortSshCommand(endpoint, port.PortNumber) : null) ?? string.Empty;

        HasPublicUri = !string.IsNullOrWhiteSpace(PublicUri);
        HasInspectionUri = !string.IsNullOrWhiteSpace(InspectionUri);
        HasSshCommand = !string.IsNullOrWhiteSpace(SshCommand);
        HasDtsshActions = hasDtsshActions;
        CanLaunchDtsshTerminal = hasDtsshActions && canLaunchDtsshTerminal;
        DtsshLaunchToolTip = CanLaunchDtsshTerminal
            ? "Open SSH session in terminal using dtssh ProxyCommand"
            : "dtssh was not found on PATH. Configure a custom path in Settings or copy a snippet.";
    }

    public TunnelPort Port { get; }

    [ObservableProperty]
    public partial string HeaderText { get; set; }

    [ObservableProperty]
    public partial string PublicUri { get; set; }

    [ObservableProperty]
    public partial string InspectionUri { get; set; }

    [ObservableProperty]
    public partial string SshCommand { get; set; }

    [ObservableProperty]
    public partial bool HasPublicUri { get; set; }

    [ObservableProperty]
    public partial bool HasInspectionUri { get; set; }

    [ObservableProperty]
    public partial bool HasSshCommand { get; set; }

    [ObservableProperty]
    public partial bool HasDtsshActions { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenDtsshTerminalCommand))]
    public partial bool CanLaunchDtsshTerminal { get; set; }

    [ObservableProperty]
    public partial string DtsshLaunchToolTip { get; set; }

    [RelayCommand]
    private void CopyUrl()
    {
        if (HasPublicUri)
        {
            clipboard.CopyText(PublicUri);
            messenger.Send(new BannerMessage("Copied", PublicUri, BannerSeverity.Success));
        }
    }

    [RelayCommand]
    private void OpenUrl()
    {
        if (HasPublicUri)
        {
            clipboard.OpenUrl(PublicUri);
        }
    }

    [RelayCommand]
    private void OpenInspect()
    {
        if (HasInspectionUri)
        {
            clipboard.OpenUrl(InspectionUri);
        }
    }

    [RelayCommand]
    private void CopySsh()
    {
        if (HasSshCommand)
        {
            clipboard.CopyText(SshCommand);
            messenger.Send(new BannerMessage("Copied SSH command", SshCommand, BannerSeverity.Success));
        }
    }

    [RelayCommand]
    private void CopyDtsshCommand() => onCopyDtsshCommand?.Invoke(Port);

    [RelayCommand]
    private void CopyDtsshConfig() => onCopyDtsshConfig?.Invoke(Port);

    [RelayCommand(CanExecute = nameof(CanLaunchDtsshTerminal))]
    private void OpenDtsshTerminal() => onLaunchDtsshTerminal?.Invoke(Port);

    [RelayCommand]
    private Task SaveDtsshConfigAsync() => onSaveDtsshConfig?.Invoke(Port) ?? Task.CompletedTask;

    [RelayCommand]
    private Task EditAsync() => onEdit(Port);

    [RelayCommand]
    private Task RemoveAsync() => onRemove(Port.PortNumber);
}

public sealed partial class AccessRuleItemViewModel : ObservableObject
{
    private readonly Func<int, Task> onRemove;

    public AccessRuleItemViewModel(AccessRuleView rule, Func<int, Task> onRemove)
    {
        Index = rule.Index;
        this.onRemove = onRemove;
        string action = rule.IsDeny ? "DENY" : "ALLOW";
        Headline = $"{action} · {rule.EntryType}: {rule.SubjectsDisplay}";
        ScopesLine = $"Scopes: {rule.ScopesDisplay}{(rule.IsInherited ? " (inherited)" : string.Empty)}";
        CanRemove = !rule.IsInherited;
    }

    public int Index { get; }

    [ObservableProperty]
    public partial string Headline { get; set; }

    [ObservableProperty]
    public partial string ScopesLine { get; set; }

    [ObservableProperty]
    public partial bool CanRemove { get; set; }

    [RelayCommand]
    private Task RemoveAsync() => onRemove(Index);
}

public sealed partial class TunnelsViewModel : AsyncPageViewModelBase
{
    private readonly IDevTunnelAuthService authService;
    private readonly IDevTunnelManagementService managementService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly IAppSettingsStore settingsStore;
    private readonly IDialogService dialogService;
    private readonly IClipboardLauncher clipboard;
    private readonly IDtsshService dtsshService;
    private readonly ISshConfigFileEditor sshConfigEditor;
    private readonly ISshTerminalLauncher sshTerminalLauncher;

    private List<Tunnel> allTunnels = [];
    private string? preferredTunnelId;
    private string? preferredClusterId;
    private bool subscribed;
    private bool suppressOwnedOnlyReload;

    public TunnelsViewModel(
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        ITunnelSessionManager sessionManager,
        IAppSettingsStore settingsStore,
        IDialogService dialogService,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        TimeProvider? timeProvider = null,
        IDtsshService? dtsshService = null,
        ISshConfigFileEditor? sshConfigEditor = null,
        ISshTerminalLauncher? sshTerminalLauncher = null)
        : base(dispatcher, messenger, timeProvider)
    {
        this.authService = authService;
        this.managementService = managementService;
        this.sessionManager = sessionManager;
        this.settingsStore = settingsStore;
        this.dialogService = dialogService;
        this.clipboard = clipboard;
        this.dtsshService = dtsshService ?? new DtsshService();
        this.sshConfigEditor = sshConfigEditor ?? new SshConfigFileEditor();
        this.sshTerminalLauncher = sshTerminalLauncher ?? NullSshTerminalLauncher.Instance;

        SearchQuery = string.Empty;
        suppressOwnedOnlyReload = true;
        OwnedOnly = true;
        suppressOwnedOnlyReload = false;

        EmptyListText = "No tunnels found. Sign in or create a tunnel.";
        IsEmptyList = true;
        IsSignedOut = !authService.CurrentAccount.IsSignedIn;
        DetailTitle = string.Empty;
        DetailMeta = string.Empty;
        DetailClusterText = string.Empty;
        DetailLabelsText = string.Empty;
        DetailExpiresText = string.Empty;
        DetailConnectionsText = string.Empty;
        DetailDescription = string.Empty;
        HostButtonText = "Start Hosting";
        PinButtonText = "Pin to Tray";
        AutoHostButtonText = "Auto-host on Startup";
    }

    protected override bool RequiresAuthentication => true;

    public ObservableCollection<TunnelItemViewModel> FilteredTunnels { get; } = [];
    public ObservableCollection<PortItemViewModel> Ports { get; } = [];
    public ObservableCollection<AccessRuleItemViewModel> AccessRules { get; } = [];

    [ObservableProperty]
    public partial string SearchQuery { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeFilterTag))]
    public partial bool OwnedOnly { get; set; }

    public string ScopeFilterTag
    {
        get => OwnedOnly ? "owned" : "all";
        set => OwnedOnly = !string.Equals(value, "all", StringComparison.OrdinalIgnoreCase);
    }

    [ObservableProperty]
    public partial string EmptyListText { get; set; }

    [ObservableProperty]
    public partial bool IsEmptyList { get; set; }

    [ObservableProperty]
    public partial bool IsSignedOut { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(ToggleHostCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConnectSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(TogglePinCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleAutoHostCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyCliCommand))]
    [NotifyCanExecuteChangedFor(nameof(MintTokenCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteTunnelCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddPortCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddRuleCommand))]
    public partial TunnelItemViewModel? SelectedTunnel { get; set; }

    public bool HasSelection => SelectedTunnel is not null;

    [ObservableProperty]
    public partial string DetailTitle { get; set; }

    [ObservableProperty]
    public partial string DetailMeta { get; set; }

    [ObservableProperty]
    public partial string DetailClusterText { get; set; }

    [ObservableProperty]
    public partial string DetailLabelsText { get; set; }

    [ObservableProperty]
    public partial string DetailExpiresText { get; set; }

    [ObservableProperty]
    public partial string DetailConnectionsText { get; set; }

    [ObservableProperty]
    public partial string DetailDescription { get; set; }

    [ObservableProperty]
    public partial string HostButtonText { get; set; }

    [ObservableProperty]
    public partial string PinButtonText { get; set; }

    [ObservableProperty]
    public partial string AutoHostButtonText { get; set; }

    [ObservableProperty]
    public partial bool HasPorts { get; set; }

    [ObservableProperty]
    public partial bool HasAccessRules { get; set; }

    protected override void OnActivated()
    {
        if (!subscribed)
        {
            sessionManager.SessionsChanged += OnSessionsChanged;
            subscribed = true;
        }
    }

    protected override void OnDeactivated()
    {
        if (subscribed)
        {
            sessionManager.SessionsChanged -= OnSessionsChanged;
            subscribed = false;
        }
    }

    protected override Task<bool> HandleNavigationParameterAsync(object? parameter, CancellationToken cancellationToken)
    {
        if (parameter is string query)
        {
            SearchQuery = query.Trim();
        }

        return Task.FromResult(false);
    }

    protected override void OnSignedOut()
    {
        base.OnSignedOut();
        allTunnels = [];
        preferredTunnelId = null;
        preferredClusterId = null;
        SelectedTunnel = null;
        FilteredTunnels.Clear();
        Ports.Clear();
        AccessRules.Clear();
        HasPorts = false;
        HasAccessRules = false;
        IsEmptyList = true;
        IsSignedOut = true;
        EmptyListText = "Not signed in. Sign in with Microsoft or GitHub to manage your Dev Tunnels.";
    }

    protected override void OnAccountSessionChanged(AccountSessionChangedMessage message)
    {
        IsSignedOut = !message.IsSignedIn;
    }

    [RelayCommand]
    private void OpenAccount()
    {
        Messenger.Send(new NavigateMessage("account"));
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    partial void OnOwnedOnlyChanged(bool value)
    {
        if (!suppressOwnedOnlyReload)
        {
            InvalidateCache();
            _ = RefreshCommand.ExecuteAsync(null);
        }
    }

    partial void OnSelectedTunnelChanged(TunnelItemViewModel? value)
    {
        if (value is null)
        {
            Ports.Clear();
            AccessRules.Clear();
            HasPorts = false;
            HasAccessRules = false;
            return;
        }

        preferredTunnelId = value.Tunnel.TunnelId;
        preferredClusterId = value.Tunnel.ClusterId;
        _ = RenderDetailAsync(value.Tunnel);
    }

    protected override async Task<bool> LoadDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!authService.CurrentAccount.IsSignedIn)
            {
                AccountInfo refreshed = await authService.RefreshCurrentAccountAsync(cancellationToken);
                if (!refreshed.IsSignedIn)
                {
                    allTunnels = [];
                    IsSignedOut = true;
                    ApplyFilter();
                    EmptyListText = "Not signed in. Sign in with Microsoft or GitHub to manage your Dev Tunnels.";
                    return false;
                }
            }

            IsSignedOut = false;
            IReadOnlyList<Tunnel> tunnels = await managementService.ListTunnelsAsync(
                ownedTunnelsOnly: OwnedOnly,
                cancellationToken: cancellationToken);
            allTunnels = [.. tunnels];
            ApplyFilter();

            if (SelectedTunnel is not null)
            {
                await RenderDetailAsync(SelectedTunnel.Tunnel);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Failed to list tunnels", ex.Message, BannerSeverity.Error));
            return false;
        }
    }

    [RelayCommand]
    private async Task CreateTunnelAsync()
    {
        if (!authService.CurrentAccount.IsSignedIn)
        {
            Messenger.Send(new BannerMessage(
                "Sign in required",
                "Sign in on the Account tab before creating a tunnel.",
                BannerSeverity.Informational,
                ShowAccountAction: true));
            return;
        }

        try
        {
            IReadOnlyList<ClusterDetails> clusters = [];
            string? recommended = null;
            try
            {
                clusters = await managementService.ListClustersAsync();
                recommended = (await managementService.GetClusterRecommendationsAsync())?.RecommendedClusterId;
            }
            catch
            {
                // Cluster list is optional; Auto remains selectable.
            }

            CreateTunnelRequest? request = await dialogService.ShowCreateTunnelAsync(
                clusters,
                recommended,
                settingsStore.Current.DefaultPortProtocol);

            if (request is null)
            {
                return;
            }

            IsBusy = true;
            Tunnel created = await managementService.CreateTunnelAsync(request);
            preferredTunnelId = created.TunnelId;
            preferredClusterId = created.ClusterId;
            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Tunnel created", $"{created.TunnelId}.{created.ClusterId}", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Create tunnel failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task QuickHostAsync()
    {
        if (!authService.CurrentAccount.IsSignedIn)
        {
            Messenger.Send(new BannerMessage(
                "Sign in required",
                "Sign in on the Account tab before hosting a tunnel.",
                BannerSeverity.Informational,
                ShowAccountAction: true));
            return;
        }

        try
        {
            QuickHostResult? result = await dialogService.ShowQuickHostAsync(settingsStore.Current.DefaultPortProtocol);
            if (result is null)
            {
                return;
            }

            if (result.Ports.Length == 0)
            {
                Messenger.Send(new BannerMessage("Invalid ports", "Enter at least one valid port number (1-65535).", BannerSeverity.Warning));
                return;
            }

            IsBusy = true;
            TunnelSessionSnapshot snap = await sessionManager.QuickHostAsync(
                result.Ports,
                result.Protocol,
                result.AllowAnonymous,
                result.TunnelName,
                settingsStore.Current.AutoReconnect);

            preferredTunnelId = snap.TunnelId;
            preferredClusterId = snap.ClusterId;
            Messenger.Send(new BannerMessage("Quick host started", $"Hosting {snap.DisplayName}", BannerSeverity.Success));
            InvalidateCache();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Quick host failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task ConnectAsync() => PromptConnectAsync(null, null);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task ConnectSelectedAsync() =>
        SelectedTunnel is { } item
            ? PromptConnectAsync(item.Tunnel.TunnelId, item.Tunnel.ClusterId)
            : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ToggleHostAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel)
        {
            return;
        }

        IsBusy = true;
        try
        {
            TunnelSessionSnapshot? hostSession = FindLocalSession(tunnel, TunnelSessionKind.Host);
            if (hostSession is { IsActive: true })
            {
                await sessionManager.StopHostingAsync(tunnel.TunnelId!, tunnel.ClusterId!);
                Messenger.Send(new BannerMessage("Stopped hosting", tunnel.TunnelId!, BannerSeverity.Informational));
            }
            else
            {
                TunnelSessionSnapshot snap = await sessionManager.StartHostingAsync(tunnel, settingsStore.Current.AutoReconnect);
                Messenger.Send(new BannerMessage("Hosting started", snap.DisplayName, BannerSeverity.Success));
            }

            InvalidateCache();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Host action failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task TogglePinAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel
            || string.IsNullOrWhiteSpace(tunnel.TunnelId)
            || string.IsNullOrWhiteSpace(tunnel.ClusterId))
        {
            return;
        }

        AppSettings current = settingsStore.Current;
        List<PinnedTunnelEntry> pinned = [.. current.PinnedTunnels];
        int existingIndex = pinned.FindIndex(p =>
            string.Equals(p.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));

        if (existingIndex >= 0)
        {
            pinned.RemoveAt(existingIndex);
        }
        else
        {
            pinned.Add(new PinnedTunnelEntry
            {
                TunnelId = tunnel.TunnelId,
                ClusterId = tunnel.ClusterId,
                DisplayName = tunnel.Name ?? $"{tunnel.TunnelId}.{tunnel.ClusterId}",
                DefaultPorts = (tunnel.Ports ?? []).Select(p => p.PortNumber).ToArray(),
            });
        }

        AppSettings updated = current with { PinnedTunnels = pinned };
        await settingsStore.SaveAsync(updated);
        Messenger.Send(new SettingsChangedMessage(updated));
        await RenderDetailAsync(tunnel);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ToggleAutoHostAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel
            || string.IsNullOrWhiteSpace(tunnel.TunnelId)
            || string.IsNullOrWhiteSpace(tunnel.ClusterId))
        {
            return;
        }

        AppSettings current = settingsStore.Current;
        List<PinnedTunnelEntry> pinned = [.. current.PinnedTunnels];
        int existingIndex = pinned.FindIndex(p =>
            string.Equals(p.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));

        bool enabledNow;
        if (existingIndex >= 0)
        {
            enabledNow = !pinned[existingIndex].AutoHostOnStartup;
            pinned[existingIndex] = pinned[existingIndex] with { AutoHostOnStartup = enabledNow };
        }
        else
        {
            enabledNow = true;
            pinned.Add(new PinnedTunnelEntry
            {
                TunnelId = tunnel.TunnelId,
                ClusterId = tunnel.ClusterId,
                DisplayName = tunnel.Name ?? $"{tunnel.TunnelId}.{tunnel.ClusterId}",
                DefaultPorts = (tunnel.Ports ?? []).Select(p => p.PortNumber).ToArray(),
                AutoHostOnStartup = true,
            });
        }

        AppSettings updated = current with { PinnedTunnels = pinned };
        await settingsStore.SaveAsync(updated);
        Messenger.Send(new SettingsChangedMessage(updated));
        Messenger.Send(new BannerMessage(
            enabledNow ? "Auto-host enabled" : "Auto-host disabled",
            enabledNow
                ? $"{tunnel.Name ?? tunnel.TunnelId} will start hosting automatically when DevTunnel UI launches."
                : $"{tunnel.Name ?? tunnel.TunnelId} will no longer auto-host on startup.",
            BannerSeverity.Informational));
        await RenderDetailAsync(tunnel);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopyCli()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel)
        {
            return;
        }

        string cmd = $"devtunnel connect {tunnel.TunnelId}.{tunnel.ClusterId}";
        clipboard.CopyText(cmd);
        Messenger.Send(new BannerMessage("Copied CLI command", cmd, BannerSeverity.Success));
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task MintTokenAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel)
        {
            return;
        }

        string[]? scopes = await dialogService.ShowMintTokenScopesAsync();
        if (scopes is null || scopes.Length == 0)
        {
            return;
        }

        try
        {
            IReadOnlyList<MintedAccessToken> minted = await managementService.MintAccessTokensAsync(tunnel, scopes);
            if (minted.Count == 0)
            {
                Messenger.Send(new BannerMessage("No token returned", "The service did not return an access token.", BannerSeverity.Warning));
                return;
            }

            clipboard.CopyText(minted[0].Token);
            Messenger.Send(new BannerMessage(
                $"Copied '{minted[0].Scope}' token",
                minted[0].Expiration is { } exp ? $"Expires {exp.ToLocalTime():g}" : "Copied to clipboard.",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Mint token failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteTunnelAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel)
        {
            return;
        }

        bool confirmed = await dialogService.ConfirmAsync(
            "Delete tunnel?",
            $"Permanently delete tunnel '{tunnel.Name ?? tunnel.TunnelId}' ({tunnel.TunnelId}.{tunnel.ClusterId})?",
            "Delete");

        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (FindLocalSession(tunnel, TunnelSessionKind.Host) is not null)
            {
                await sessionManager.StopHostingAsync(tunnel.TunnelId!, tunnel.ClusterId!);
            }

            await managementService.DeleteTunnelAsync(tunnel.TunnelId!, tunnel.ClusterId!);
            preferredTunnelId = null;
            preferredClusterId = null;
            SelectedTunnel = null;
            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Tunnel deleted", "The tunnel has been removed.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Delete failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task AddPortAsync()
    {
        if (SelectedTunnel?.Tunnel is { } tunnel)
        {
            await EditPortAsync(tunnel, existing: null);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task AddRuleAsync()
    {
        if (SelectedTunnel?.Tunnel is not { } tunnel)
        {
            return;
        }

        AccessRuleInput? input = await dialogService.ShowAddAccessRuleAsync();
        if (input is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await managementService.AddAccessRuleAsync(tunnel, input);
            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Access rule added", "Tunnel access control updated.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Add rule failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task PromptConnectAsync(string? tunnelId, string? clusterId)
    {
        try
        {
            ConnectTunnelResult? result = await dialogService.ShowConnectTunnelAsync(tunnelId, clusterId);
            if (result is null || string.IsNullOrWhiteSpace(result.TunnelId))
            {
                return;
            }

            IsBusy = true;
            TunnelSessionSnapshot snap = await sessionManager.StartConnectingAsync(
                result.TunnelId,
                result.ClusterId,
                result.AccessToken,
                settingsStore.Current.AutoReconnect);
            Messenger.Send(new BannerMessage("Connected", $"Connected to {snap.DisplayName}", BannerSeverity.Success));
            Messenger.Send(new NavigateMessage("sessions"));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Connect failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task EditPortAsync(Tunnel tunnel, TunnelPort? existing)
    {
        UpsertPortRequest? request = await dialogService.ShowUpsertPortAsync(existing, settingsStore.Current.DefaultPortProtocol);
        if (request is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await managementService.UpsertPortAsync(tunnel, request);
            if (IsHostingLocally(tunnel))
            {
                await sessionManager.RefreshHostedPortsAsync(tunnel.TunnelId!, tunnel.ClusterId!);
            }

            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Port saved", "Port configuration updated.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Save port failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeletePortAsync(Tunnel tunnel, ushort portNumber)
    {
        IsBusy = true;
        try
        {
            await managementService.DeletePortAsync(tunnel, portNumber);
            if (IsHostingLocally(tunnel))
            {
                await sessionManager.RefreshHostedPortsAsync(tunnel.TunnelId!, tunnel.ClusterId!);
            }

            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Port removed", $"Removed port {portNumber}.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Remove port failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RemoveAccessRuleAsync(Tunnel tunnel, int ruleIndex)
    {
        IsBusy = true;
        try
        {
            await managementService.RemoveAccessRuleAsync(tunnel, ruleIndex);
            InvalidateCache();
            await RefreshAsync();
            Messenger.Send(new BannerMessage("Access rule removed", "Tunnel access control updated.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Remove rule failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        string query = SearchQuery?.Trim() ?? string.Empty;
        IReadOnlyList<TunnelSessionSnapshot> activeSessions = sessionManager.Sessions;

        IEnumerable<Tunnel> filtered = allTunnels;
        if (!string.IsNullOrWhiteSpace(query))
        {
            filtered = filtered.Where(t =>
                (t.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                || (t.TunnelId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                || (t.ClusterId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                || (t.Labels?.Any(l => l.Contains(query, StringComparison.OrdinalIgnoreCase)) == true));
        }

        string? keepId = SelectedTunnel?.Tunnel.TunnelId ?? preferredTunnelId;
        string? keepCluster = SelectedTunnel?.Tunnel.ClusterId ?? preferredClusterId;

        FilteredTunnels.Clear();
        TunnelItemViewModel? restoredSelection = null;

        foreach (Tunnel t in filtered)
        {
            TunnelSessionSnapshot? hostSession = activeSessions.FirstOrDefault(s =>
                s.Kind == TunnelSessionKind.Host
                && string.Equals(s.TunnelId, t.TunnelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.ClusterId, t.ClusterId, StringComparison.OrdinalIgnoreCase));
            TunnelSessionSnapshot? clientSession = activeSessions.FirstOrDefault(s =>
                s.Kind == TunnelSessionKind.Client
                && string.Equals(s.TunnelId, t.TunnelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.ClusterId, t.ClusterId, StringComparison.OrdinalIgnoreCase));

            string badge = FormatSessionBadge(hostSession, clientSession, t);

            string labels = t.Labels is { Length: > 0 } ? $" · {string.Join(", ", t.Labels)}" : string.Empty;
            ulong portCount = t.Ports is not null ? (ulong)t.Ports.Length : (t.Status?.PortCount?.Current ?? 0);
            ulong hosts = t.Status?.HostConnectionCount?.Current ?? 0;
            ulong clients = t.Status?.ClientConnectionCount?.Current ?? 0;

            TunnelItemViewModel vm = new(
                t,
                !string.IsNullOrWhiteSpace(t.Name) ? t.Name : t.TunnelId ?? "(unnamed)",
                $"{t.TunnelId}.{t.ClusterId}{labels}",
                $"{portCount} port(s) · {hosts} host(s) · {clients} client(s)",
                badge);

            FilteredTunnels.Add(vm);

            if (keepId is not null
                && string.Equals(t.TunnelId, keepId, StringComparison.OrdinalIgnoreCase)
                && (string.IsNullOrWhiteSpace(keepCluster) || string.Equals(t.ClusterId, keepCluster, StringComparison.OrdinalIgnoreCase)))
            {
                restoredSelection = vm;
            }
        }

        IsEmptyList = FilteredTunnels.Count == 0;
        if (IsEmptyList && authService.CurrentAccount.IsSignedIn)
        {
            EmptyListText = "No tunnels match the current filter.";
        }

        SelectedTunnel = restoredSelection;
    }

    private async Task RenderDetailAsync(Tunnel tunnel)
    {
        DetailTitle = !string.IsNullOrWhiteSpace(tunnel.Name)
            ? $"{tunnel.Name} ({tunnel.TunnelId}.{tunnel.ClusterId})"
            : $"{tunnel.TunnelId}.{tunnel.ClusterId}";

        string exp = tunnel.Expiration is { } dt ? dt.ToLocalTime().ToString("g") : "Default";
        string labels = tunnel.Labels is { Length: > 0 } ? string.Join(", ", tunnel.Labels) : "None";
        ulong hostCount = tunnel.Status?.HostConnectionCount?.Current ?? 0;
        ulong clientCount = tunnel.Status?.ClientConnectionCount?.Current ?? 0;
        DetailClusterText = $"Cluster: {tunnel.ClusterId}";
        DetailLabelsText = $"Labels: {labels}";
        DetailExpiresText = $"Expires: {exp}";
        DetailConnectionsText = $"Hosts: {hostCount} · Clients: {clientCount}";
        DetailMeta = $"{DetailClusterText}  ·  {DetailLabelsText}  ·  {DetailExpiresText}  ·  {DetailConnectionsText}";
        DetailDescription = string.IsNullOrWhiteSpace(tunnel.Description) ? "No description." : tunnel.Description;

        TunnelSessionSnapshot? hostSession = FindLocalSession(tunnel, TunnelSessionKind.Host);
        HostButtonText = hostSession switch
        {
            { IsConnected: true } => "Stop Hosting",
            { IsConnecting: true } => "Cancel Hosting",
            { Status: ConnectionStatus.Disconnected } => "Retry Hosting",
            _ => "Start Hosting",
        };

        PinnedTunnelEntry? pinnedEntry = settingsStore.Current.PinnedTunnels.FirstOrDefault(p =>
            string.Equals(p.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));
        PinButtonText = pinnedEntry is not null ? "Unpin from Tray" : "Pin to Tray";
        AutoHostButtonText = pinnedEntry?.AutoHostOnStartup == true ? "Auto-host: On" : "Auto-host on Startup";

        TunnelEndpoint? endpoint = tunnel.Endpoints?.FirstOrDefault();
        DtsshDetectionResult dtsshDetection = dtsshService.Detect(settingsStore.Current.DtsshExecutablePath);
        Ports.Clear();
        foreach (TunnelPort port in (tunnel.Ports ?? []).OrderBy(p => p.PortNumber))
        {
            bool isSshCandidate = dtsshService.IsSshPortCandidate(port);
            Ports.Add(new PortItemViewModel(
                port,
                endpoint,
                clipboard,
                Messenger,
                p => EditPortAsync(tunnel, p),
                portNum => DeletePortAsync(tunnel, portNum),
                hasDtsshActions: isSshCandidate,
                canLaunchDtsshTerminal: dtsshDetection.IsAvailable,
                onCopyDtsshCommand: p => CopyDtsshSshCommand(tunnel, p),
                onCopyDtsshConfig: p => CopyDtsshConfigSnippet(tunnel, p),
                onLaunchDtsshTerminal: p => LaunchDtsshTerminal(tunnel, p),
                onSaveDtsshConfig: p => SaveDtsshConfigAsync(tunnel, p)));
        }

        HasPorts = Ports.Count > 0;

        AccessRules.Clear();
        IReadOnlyList<AccessRuleView> rules = await managementService.GetAccessRulesAsync(tunnel);
        foreach (AccessRuleView rule in rules)
        {
            AccessRules.Add(new AccessRuleItemViewModel(rule, idx => RemoveAccessRuleAsync(tunnel, idx)));
        }

        HasAccessRules = AccessRules.Count > 0;
    }

    protected override void OnSettingsChanged(AppSettings settings)
    {
        if (IsActiveView && SelectedTunnel is not null)
        {
            _ = RenderDetailAsync(SelectedTunnel.Tunnel);
        }
    }

    private void CopyDtsshSshCommand(Tunnel tunnel, TunnelPort port)
    {
        try
        {
            AppSettings s = settingsStore.Current;
            string target = dtsshService.ResolveTunnelTarget(tunnel);
            string command = dtsshService.BuildSshCommand(
                target,
                port.PortNumber,
                executablePath: s.DtsshExecutablePath,
                connectTimeoutSeconds: s.DtsshConnectTimeoutSeconds);
            clipboard.CopyText(command);

            string note = s.ShareCliTokenCache
                ? command
                : $"{command} (Note: dtssh uses devtunnel CLI sign-in; enable shared CLI cache in Settings.)";
            Messenger.Send(new BannerMessage("Copied dtssh SSH command", note, BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("dtssh command failed", ex.Message, BannerSeverity.Error));
        }
    }

    private void CopyDtsshConfigSnippet(Tunnel tunnel, TunnelPort port)
    {
        try
        {
            AppSettings s = settingsStore.Current;
            string target = dtsshService.ResolveTunnelTarget(tunnel);
            string alias = dtsshService.BuildDefaultHostAlias(tunnel, port.PortNumber);
            string snippet = dtsshService.BuildSshConfigSnippet(
                alias,
                target,
                port.PortNumber,
                executablePath: s.DtsshExecutablePath,
                connectTimeoutSeconds: s.DtsshConnectTimeoutSeconds);
            clipboard.CopyText(snippet);
            Messenger.Send(new BannerMessage("Copied ~/.ssh/config snippet", $"Host {alias} copied to clipboard.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("SSH config snippet failed", ex.Message, BannerSeverity.Error));
        }
    }

    private void LaunchDtsshTerminal(Tunnel tunnel, TunnelPort port)
    {
        try
        {
            AppSettings s = settingsStore.Current;
            DtsshDetectionResult detection = dtsshService.Detect(s.DtsshExecutablePath);
            if (!detection.IsAvailable)
            {
                Messenger.Send(new BannerMessage("dtssh not found", detection.StatusText, BannerSeverity.Warning));
                return;
            }

            string target = dtsshService.ResolveTunnelTarget(tunnel);
            string proxyCommand = dtsshService.BuildProxyCommand(
                target,
                port.PortNumber,
                executablePath: s.DtsshExecutablePath,
                connectTimeoutSeconds: s.DtsshConnectTimeoutSeconds);
            sshTerminalLauncher.LaunchSshWithProxyCommand(proxyCommand, target);

            if (!s.ShareCliTokenCache)
            {
                Messenger.Send(new BannerMessage(
                    "Launched dtssh terminal",
                    "dtssh uses devtunnel CLI sign-in. Enable shared CLI token cache in Settings if authentication fails.",
                    BannerSeverity.Informational));
            }
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Failed to launch SSH terminal", ex.Message, BannerSeverity.Error));
        }
    }

    private async Task SaveDtsshConfigAsync(Tunnel tunnel, TunnelPort port)
    {
        try
        {
            AppSettings s = settingsStore.Current;
            string target = dtsshService.ResolveTunnelTarget(tunnel);
            string defaultAlias = dtsshService.BuildDefaultHostAlias(tunnel, port.PortNumber);

            SshConfigSaveResult? result = await dialogService.ShowSshConfigPreviewAsync(
                defaultAlias,
                target,
                port.PortNumber,
                sshConfigEditor.DefaultConfigPath,
                s.DtsshExecutablePath,
                s.DtsshConnectTimeoutSeconds);

            if (result is null)
            {
                return;
            }

            if (result.CopyOnly)
            {
                clipboard.CopyText(result.Snippet);
                Messenger.Send(new BannerMessage("Copied ~/.ssh/config snippet", $"Host {result.HostAlias} copied to clipboard.", BannerSeverity.Success));
                return;
            }

            string savedPath = await sshConfigEditor.SaveManagedEntryAsync(result.HostAlias, result.Snippet);
            Messenger.Send(new BannerMessage("Saved ~/.ssh/config entry", $"Updated Host '{result.HostAlias}' in {savedPath}.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Save ~/.ssh/config failed", ex.Message, BannerSeverity.Error));
        }
    }

    private sealed class NullSshTerminalLauncher : ISshTerminalLauncher
    {
        public static NullSshTerminalLauncher Instance { get; } = new();
        public void LaunchSshWithProxyCommand(string proxyCommand, string destination) { }
        public void LaunchSshHost(string hostAlias) { }
    }

    private bool IsHostingLocally(Tunnel tunnel) =>
        FindLocalSession(tunnel, TunnelSessionKind.Host) is { IsConnected: true };

    private TunnelSessionSnapshot? FindLocalSession(Tunnel tunnel, TunnelSessionKind kind) =>
        sessionManager.Sessions.FirstOrDefault(s =>
            s.Kind == kind
            && string.Equals(s.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));

    private static string FormatSessionBadge(
        TunnelSessionSnapshot? hostSession,
        TunnelSessionSnapshot? clientSession,
        Tunnel tunnel)
    {
        if (hostSession is { IsConnected: true } && clientSession is { IsConnected: true })
        {
            return "HOSTING · CLIENT";
        }

        string? hostBadge = hostSession switch
        {
            { IsConnected: true } => "HOSTING",
            { IsConnecting: true } when !string.IsNullOrWhiteSpace(hostSession.ErrorMessage) => "HOSTING (RETRYING)",
            { IsConnecting: true } => "CONNECTING",
            { Status: ConnectionStatus.Disconnected } when !string.IsNullOrWhiteSpace(hostSession.ErrorMessage) => "HOST FAILED",
            { Status: ConnectionStatus.Disconnected } => "HOST DISCONNECTED",
            _ => null,
        };

        string? clientBadge = clientSession switch
        {
            { IsConnected: true } => "CONNECTED",
            { IsConnecting: true } when !string.IsNullOrWhiteSpace(clientSession.ErrorMessage) => "CLIENT (RETRYING)",
            { IsConnecting: true } => "CLIENT CONNECTING",
            { Status: ConnectionStatus.Disconnected } when !string.IsNullOrWhiteSpace(clientSession.ErrorMessage) => "CLIENT FAILED",
            { Status: ConnectionStatus.Disconnected } => "CLIENT DISCONNECTED",
            _ => null,
        };

        return (hostBadge, clientBadge) switch
        {
            (not null, not null) => $"{hostBadge} · {clientBadge}",
            (not null, null) => hostBadge,
            (null, not null) => clientBadge,
            _ => (tunnel.Status?.HostConnectionCount?.Current ?? 0) > 0 ? "REMOTE HOST" : string.Empty,
        };
    }

    private void OnSessionsChanged(object? sender, EventArgs e) =>
        Dispatcher.TryEnqueue(() =>
        {
            ApplyFilter();
            if (SelectedTunnel is not null)
            {
                _ = RenderDetailAsync(SelectedTunnel.Tunnel);
            }
        });
}
