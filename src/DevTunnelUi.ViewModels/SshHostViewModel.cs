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
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels;

public sealed record MachineTunnelOption(
    Tunnel Tunnel,
    string DisplayLabel);

public sealed partial class SshHostViewModel
    : ObservableObject,
      IRecipient<AccountSessionChangedMessage>,
      IRecipient<SettingsChangedMessage>
{
    private readonly IDevTunnelAuthService authService;
    private readonly IDevTunnelManagementService managementService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly ILocalSshServerService localSshService;
    private readonly IUserModeSshServerManager userModeSshManager;
    private readonly IDtsshService dtsshService;
    private readonly IAppSettingsStore settingsStore;
    private readonly IClipboardLauncher clipboard;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;
    private readonly ILocalSshServerSetupLauncher? setupLauncher;
    private readonly Func<string> getMachineName;

    private bool subscribed;
    private bool suppressCallbacks;
    private LocalSshServerStatus? lastSystemStatus;
    private UserModeSshStatus? lastUserModeStatus;

    public SshHostViewModel(
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        ITunnelSessionManager sessionManager,
        ILocalSshServerService localSshService,
        IUserModeSshServerManager userModeSshManager,
        IDtsshService dtsshService,
        IAppSettingsStore settingsStore,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        ILocalSshServerSetupLauncher? setupLauncher = null,
        Func<string>? getMachineName = null)
    {
        this.authService = authService;
        this.managementService = managementService;
        this.sessionManager = sessionManager;
        this.localSshService = localSshService;
        this.userModeSshManager = userModeSshManager;
        this.dtsshService = dtsshService;
        this.settingsStore = settingsStore;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.messenger = messenger;
        this.setupLauncher = setupLauncher;
        this.getMachineName = getMachineName ?? (() => Environment.MachineName);

        NewTunnelName = SshHostSetupSnippetBuilder.SanitizeMachineTunnelName(this.getMachineName());
        UserModePortText = settingsStore.Current.UserModeSshPort.ToString();
        ClientUserName = Environment.UserName;
        NewPublicKeyText = string.Empty;
        SystemSshdSummaryText = "Checking local OpenSSH Server...";
        SystemServiceStateText = string.Empty;
        SystemConfigPortText = "Port 22";
        AuthorizedKeysPathText = string.Empty;
        UserModeSshdStatusText = "Not running";
        StaleTunnelWarningText = string.Empty;
        AccessControlWarningTitle = string.Empty;
        AccessControlWarningText = string.Empty;
        HostKeyFingerprintsText = string.Empty;
        HostingStatusText = "Not hosted";
        HostActionButtonText = "Start Hosting";
        DtsshConfigSnippet = string.Empty;
        DtsshOneLiner = string.Empty;
        DevTunnelCliSnippet = string.Empty;
        VsCodeRemoteSnippet = string.Empty;
        SelectedMachineTunnelIndex = -1;

        suppressCallbacks = true;
        HostModeIndex = settingsStore.Current.MachineSshHostMode == MachineSshHostMode.SystemService ? 1 : 0;
        suppressCallbacks = false;

        IsSignedOut = !authService.CurrentAccount.IsSignedIn;
    }

    public ObservableCollection<MachineTunnelOption> AvailableTunnels { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveAnonymousAccessCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsSignedOut { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUserModeSelected))]
    [NotifyPropertyChangedFor(nameof(IsSystemServiceModeSelected))]
    [NotifyPropertyChangedFor(nameof(ActiveAuthorizedKeysDisplay))]
    [NotifyPropertyChangedFor(nameof(RequiresAdminKeyAppend))]
    public partial int HostModeIndex { get; set; }

    public bool IsLocalSshManagementSupported => localSshService.IsSupported && userModeSshManager.IsSupported;

    public bool IsUserModeSelected => HostModeIndex == 0;
    public bool IsSystemServiceModeSelected => HostModeIndex == 1;

    // User-mode sshd (#41)
    [ObservableProperty]
    public partial string UserModePortText { get; set; }

    [ObservableProperty]
    public partial bool IsUserModeSshdFound { get; set; }

    [ObservableProperty]
    public partial bool IsUserModeSshdRunning { get; set; }

    [ObservableProperty]
    public partial string UserModeSshdStatusText { get; set; }

    // System sshd (#37)
    [ObservableProperty]
    public partial string SystemSshdSummaryText { get; set; }

    [ObservableProperty]
    public partial bool IsOpenSshInstalled { get; set; }

    [ObservableProperty]
    public partial bool IsSystemSshdReady { get; set; }

    [ObservableProperty]
    public partial string SystemServiceStateText { get; set; }

    [ObservableProperty]
    public partial string SystemConfigPortText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveAuthorizedKeysDisplay))]
    public partial string AuthorizedKeysPathText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RequiresAdminKeyAppend))]
    public partial bool RequiresAdminKeysAcl { get; set; }

    public bool RequiresAdminKeyAppend => IsSystemServiceModeSelected && RequiresAdminKeysAcl;

    public string ActiveAuthorizedKeysDisplay => IsUserModeSelected
        ? UserSshdConfigGenerator.GetDefaultAuthorizedKeysPath()
        : AuthorizedKeysPathText;

    [ObservableProperty]
    public partial string NewPublicKeyText { get; set; }

    // Machine Dev Tunnel (#39 + #38)
    [ObservableProperty]
    public partial string NewTunnelName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTunnel))]
    [NotifyPropertyChangedFor(nameof(CanEnableAutoHost))]
    [NotifyCanExecuteChangedFor(nameof(ToggleHostingCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshHostedPortsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ManageAccessControlCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveAnonymousAccessCommand))]
    public partial int SelectedMachineTunnelIndex { get; set; }

    public bool HasSelectedTunnel =>
        SelectedMachineTunnelIndex >= 0 && SelectedMachineTunnelIndex < AvailableTunnels.Count;

    public Tunnel? SelectedMachineTunnel =>
        HasSelectedTunnel ? AvailableTunnels[SelectedMachineTunnelIndex].Tunnel : null;

    [ObservableProperty]
    public partial bool HasStaleTunnelWarning { get; set; }

    [ObservableProperty]
    public partial string StaleTunnelWarningText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccessControlWarning))]
    [NotifyPropertyChangedFor(nameof(IsSelectedTunnelBlockedForSsh))]
    [NotifyPropertyChangedFor(nameof(IsSharedAccessWarning))]
    [NotifyPropertyChangedFor(nameof(CanEnableAutoHost))]
    [NotifyCanExecuteChangedFor(nameof(ToggleHostingCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveAnonymousAccessCommand))]
    public partial SshTunnelAccessLevel SelectedTunnelAccessLevel { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveAnonymousAccessCommand))]
    public partial bool CanRemoveTunnelAnonymousRule { get; set; }

    [ObservableProperty]
    public partial string AccessControlWarningTitle { get; set; }

    [ObservableProperty]
    public partial string AccessControlWarningText { get; set; }

    public bool HasAccessControlWarning => SelectedTunnelAccessLevel != SshTunnelAccessLevel.OwnerOnly;
    public bool IsSelectedTunnelBlockedForSsh => SelectedTunnelAccessLevel == SshTunnelAccessLevel.Anonymous;
    public bool IsSharedAccessWarning => SelectedTunnelAccessLevel == SshTunnelAccessLevel.Shared;
    public bool CanEnableAutoHost => HasSelectedTunnel && !IsSelectedTunnelBlockedForSsh;

    [ObservableProperty]
    public partial bool AutoHostOnStartup { get; set; }

    [ObservableProperty]
    public partial string HostingStatusText { get; set; }

    [ObservableProperty]
    public partial string HostActionButtonText { get; set; }

    [ObservableProperty]
    public partial bool ShowNotHostedHint { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleHostingCommand))]
    public partial bool IsMachineTunnelHosted { get; set; }

    // Host key fingerprints & Client snippets
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyHostKeyFingerprintsCommand))]
    public partial bool HasHostKeyFingerprints { get; set; }

    [ObservableProperty]
    public partial string HostKeyFingerprintsText { get; set; }

    [ObservableProperty]
    public partial string ClientUserName { get; set; }

    [ObservableProperty]
    public partial bool PreferGlobalTunnelName { get; set; }

    [ObservableProperty]
    public partial ushort ActiveSshPort { get; set; }

    [ObservableProperty]
    public partial string DtsshConfigSnippet { get; set; }

    [ObservableProperty]
    public partial string DtsshOneLiner { get; set; }

    [ObservableProperty]
    public partial string DevTunnelCliSnippet { get; set; }

    [ObservableProperty]
    public partial string VsCodeRemoteSnippet { get; set; }

    public async Task ActivateAsync(CancellationToken cancellationToken = default)
    {
        if (!subscribed)
        {
            sessionManager.SessionsChanged += OnSessionsChanged;
            userModeSshManager.StatusChanged += OnUserModeSshdChanged;
            messenger.Register<AccountSessionChangedMessage>(this);
            messenger.Register<SettingsChangedMessage>(this);
            subscribed = true;
        }

        InspectLocalSsh();
        await LoadTunnelsAsync(cancellationToken);
    }

    public void Deactivate()
    {
        if (subscribed)
        {
            sessionManager.SessionsChanged -= OnSessionsChanged;
            userModeSshManager.StatusChanged -= OnUserModeSshdChanged;
            messenger.UnregisterAll(this);
            subscribed = false;
        }
    }

    public void Receive(AccountSessionChangedMessage message)
    {
        dispatcher.TryEnqueue(() =>
        {
            IsSignedOut = !message.IsSignedIn;
            _ = LoadTunnelsAsync();
        });
    }

    public void Receive(SettingsChangedMessage message)
    {
        dispatcher.TryEnqueue(() =>
        {
            SyncAutoHostToggle();
            RebuildSnippets();
        });
    }

    partial void OnHostModeIndexChanged(int value)
    {
        if (suppressCallbacks)
        {
            return;
        }

        MachineSshHostMode nextMode = value == 1 ? MachineSshHostMode.SystemService : MachineSshHostMode.UserMode;
        _ = PersistSettingsAsync(settingsStore.Current with { MachineSshHostMode = nextMode });
        UpdateEffectivePortAndSnippets();
    }

    partial void OnUserModePortTextChanged(string value)
    {
        if (suppressCallbacks)
        {
            return;
        }

        if (ushort.TryParse(value?.Trim(), out ushort parsed) && parsed >= UserSshdConfigGenerator.MinUnprivilegedPort)
        {
            _ = PersistSettingsAsync(settingsStore.Current with { UserModeSshPort = parsed });
        }

        UpdateEffectivePortAndSnippets();
    }

    partial void OnSelectedMachineTunnelIndexChanged(int value)
    {
        if (suppressCallbacks)
        {
            return;
        }

        Tunnel? selected = SelectedMachineTunnel;
        if (selected is not null)
        {
            HasStaleTunnelWarning = false;
            StaleTunnelWarningText = string.Empty;
            _ = PersistSettingsAsync(settingsStore.Current with
            {
                MachineSshTunnelId = selected.TunnelId,
                MachineSshClusterId = selected.ClusterId,
            });
        }

        SyncAutoHostToggle();
        UpdateAccessControlAssessment();
        UpdateHostingState();
        RebuildSnippets();
    }

    partial void OnAutoHostOnStartupChanged(bool value)
    {
        if (suppressCallbacks || SelectedMachineTunnel is not { } tunnel)
        {
            return;
        }

        _ = ApplyAutoHostOnStartupAsync(tunnel, value);
    }

    partial void OnClientUserNameChanged(string value) => RebuildSnippets();

    partial void OnPreferGlobalTunnelNameChanged(bool value) => RebuildSnippets();

    [RelayCommand]
    public void RecheckLocalSsh() => InspectLocalSsh();

    [RelayCommand]
    public async Task RefreshTunnelsAsync() => await LoadTunnelsAsync();

    [RelayCommand]
    public async Task StartUserModeSshdAsync()
    {
        if (!TryParseUserModePort(out ushort port, out string? error))
        {
            messenger.Send(new BannerMessage("Invalid port", error!, BannerSeverity.Warning));
            return;
        }

        IsBusy = true;
        try
        {
            await PersistSettingsAsync(settingsStore.Current with { UserModeSshPort = port });
            UserModeSshStatus status = await userModeSshManager.StartAsync(
                preferredPort: port,
                configuredSshdPath: settingsStore.Current.UserModeSshdExecutablePath);
            InspectLocalSsh();
            messenger.Send(new BannerMessage(
                "User-mode sshd started",
                $"Listening on 127.0.0.1:{status.Port} (PID {status.ProcessId}) without elevation.",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            InspectLocalSsh();
            messenger.Send(new BannerMessage("Failed to start user-mode sshd", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task StopUserModeSshdAsync()
    {
        IsBusy = true;
        try
        {
            await userModeSshManager.StopAsync();
            InspectLocalSsh();
            messenger.Send(new BannerMessage("User-mode sshd stopped", "Local user-mode SSH server stopped.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Failed to stop user-mode sshd", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public Task InstallOpenSshAsync() =>
        RunElevatedSetupCommandAsync("Install OpenSSH Server", LocalSshSetupCommandBuilder.BuildInstallOpenSshServerCommand());

    [RelayCommand]
    public void CopyInstallOpenSsh() =>
        CopyCommand("Copied install command", LocalSshSetupCommandBuilder.BuildInstallOpenSshServerCommand());

    [RelayCommand]
    public Task EnableStartSshdAsync() =>
        RunElevatedSetupCommandAsync("Enable & start sshd", LocalSshSetupCommandBuilder.BuildEnableAndStartSshdCommand());

    [RelayCommand]
    public void CopyEnableStartSshd() =>
        CopyCommand("Copied start command", LocalSshSetupCommandBuilder.BuildEnableAndStartSshdCommand());

    [RelayCommand]
    public Task HardenAdminKeysAclAsync() =>
        RunElevatedSetupCommandAsync("Harden administrators_authorized_keys ACL", LocalSshSetupCommandBuilder.BuildHardenAdminAuthorizedKeysAclCommand());

    [RelayCommand]
    public void CopyHardenAdminKeysAcl() =>
        CopyCommand("Copied ACL command", LocalSshSetupCommandBuilder.BuildHardenAdminAuthorizedKeysAclCommand());

    [RelayCommand]
    public void OpenOptionalFeatures()
    {
        try
        {
            setupLauncher?.OpenOptionalFeaturesSettings();
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Could not open Settings", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    public async Task AddPublicKeyAsync()
    {
        if (!OpenSshPublicKeyValidator.TryValidate(NewPublicKeyText, out string normalized, out string? error))
        {
            messenger.Send(new BannerMessage("Invalid OpenSSH public key", error!, BannerSeverity.Warning));
            return;
        }

        if (RequiresAdminKeyAppend)
        {
            string cmd = LocalSshSetupCommandBuilder.BuildAppendAdminAuthorizedKeyCommand(normalized);
            await RunElevatedSetupCommandAsync("Add administrator SSH key", cmd);
            NewPublicKeyText = string.Empty;
            return;
        }

        try
        {
            string path = await localSshService.AppendStandardUserAuthorizedKeyAsync(normalized);
            NewPublicKeyText = string.Empty;
            InspectLocalSsh();
            messenger.Send(new BannerMessage("Authorized key added", $"Appended public key to {path}.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Failed to add public key", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    public void CopyAddAdminPublicKey()
    {
        if (!OpenSshPublicKeyValidator.TryValidate(NewPublicKeyText, out string normalized, out string? error))
        {
            messenger.Send(new BannerMessage("Invalid OpenSSH public key", error!, BannerSeverity.Warning));
            return;
        }

        CopyCommand("Copied admin key command", LocalSshSetupCommandBuilder.BuildAppendAdminAuthorizedKeyCommand(normalized));
    }

    [RelayCommand]
    public async Task CreateMachineTunnelAsync()
    {
        if (!authService.CurrentAccount.IsSignedIn)
        {
            messenger.Send(new BannerMessage("Sign in required", "Sign in on the Account page to create a Dev Tunnel.", BannerSeverity.Informational, ShowAccountAction: true));
            return;
        }

        ushort port = ComputeEffectivePort();
        string desiredName = string.IsNullOrWhiteSpace(NewTunnelName)
            ? SshHostSetupSnippetBuilder.SanitizeMachineTunnelName(getMachineName())
            : NewTunnelName.Trim();

        IsBusy = true;
        try
        {
            // Owner-only access by design — never enable AllowAnonymous for SSH host setup.
            CreateTunnelRequest req = new()
            {
                Name = desiredName,
                Description = $"SSH host tunnel for {getMachineName()}",
                AllowAnonymous = false,
                InitialPorts =
                [
                    new UpsertPortRequest
                    {
                        PortNumber = port,
                        Protocol = "ssh",
                        Name = "ssh",
                    },
                ],
            };

            Tunnel created = await managementService.CreateTunnelAsync(req);
            await PersistSettingsAsync(settingsStore.Current with
            {
                MachineSshTunnelId = created.TunnelId,
                MachineSshClusterId = created.ClusterId,
            });
            HasStaleTunnelWarning = false;
            StaleTunnelWarningText = string.Empty;
            await LoadTunnelsAsync();
            messenger.Send(new BannerMessage(
                "Machine SSH tunnel created",
                $"Created private owner-only tunnel '{created.Name ?? created.TunnelId}' on port {port}.",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Create tunnel failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanToggleHosting() =>
        HasSelectedTunnel
        && (!IsSelectedTunnelBlockedForSsh
            || (SelectedMachineTunnel is { } tunnel && FindHostSession(tunnel) is { IsActive: true }));

    [RelayCommand(CanExecute = nameof(CanToggleHosting))]
    public async Task ToggleHostingAsync()
    {
        if (SelectedMachineTunnel is not { } tunnel || string.IsNullOrWhiteSpace(tunnel.TunnelId))
        {
            return;
        }

        IsBusy = true;
        try
        {
            TunnelSessionSnapshot? existing = FindHostSession(tunnel);
            if (existing is { IsActive: true })
            {
                await sessionManager.StopHostingAsync(tunnel.TunnelId, tunnel.ClusterId ?? "default");
                if (IsUserModeSelected && userModeSshManager.IsSupported && userModeSshManager.CurrentStatus.IsRunning)
                {
                    await userModeSshManager.StopAsync();
                }

                InspectLocalSsh();
                messenger.Send(new BannerMessage("Stopped SSH hosting", tunnel.Name ?? tunnel.TunnelId, BannerSeverity.Informational));
                return;
            }

            ushort port = ComputeEffectivePort();
            if (IsUserModeSelected && userModeSshManager.IsSupported)
            {
                if (!TryParseUserModePort(out ushort parsedPort, out string? portError))
                {
                    messenger.Send(new BannerMessage("Invalid port", portError!, BannerSeverity.Warning));
                    return;
                }

                port = parsedPort;
            }

            // Re-fetch live tunnel metadata before starting local sshd or hosting so recent ACL changes cannot bypass enforcement.
            Tunnel liveTunnel = await managementService.GetTunnelAsync(
                tunnel.TunnelId,
                tunnel.ClusterId,
                includePorts: true,
                includeAccessControl: true) ?? tunnel;

            SshTunnelAccessAssessment accessAssessment = SshTunnelAccessEvaluator.Evaluate(
                liveTunnel,
                activeSshPort: port,
                isSystemServiceMode: IsSystemServiceModeSelected,
                passwordAuthentication: lastSystemStatus?.Config.PasswordAuthentication);

            ApplyAccessControlAssessment(accessAssessment);
            if (accessAssessment.BlocksSshHosting)
            {
                await LoadTunnelsAsync();
                messenger.Send(new BannerMessage(accessAssessment.Title, accessAssessment.Message, BannerSeverity.Error));
                return;
            }

            if (IsUserModeSelected && userModeSshManager.IsSupported)
            {
                await PersistSettingsAsync(settingsStore.Current with { UserModeSshPort = port });
                await userModeSshManager.StartAsync(
                    preferredPort: port,
                    configuredSshdPath: settingsStore.Current.UserModeSshdExecutablePath);
            }

            bool hasPort = (liveTunnel.Ports ?? []).Any(p => p.PortNumber == port);
            if (!hasPort)
            {
                await managementService.UpsertPortAsync(liveTunnel, new UpsertPortRequest
                {
                    PortNumber = port,
                    Protocol = "ssh",
                    Name = "ssh",
                });
            }

            TunnelSessionSnapshot snap = await sessionManager.StartHostingAsync(liveTunnel, settingsStore.Current.AutoReconnect);
            InspectLocalSsh();
            await LoadTunnelsAsync();
            messenger.Send(new BannerMessage(
                "SSH hosting started",
                $"Hosting {snap.DisplayName} forwarding port {port}.",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            InspectLocalSsh();
            messenger.Send(new BannerMessage("SSH hosting failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRemoveAnonymousAccess() =>
        HasSelectedTunnel && IsSelectedTunnelBlockedForSsh && CanRemoveTunnelAnonymousRule && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRemoveAnonymousAccess))]
    public async Task RemoveAnonymousAccessAsync()
    {
        if (SelectedMachineTunnel is not { } tunnel || string.IsNullOrWhiteSpace(tunnel.TunnelId))
        {
            return;
        }

        IsBusy = true;
        try
        {
            Tunnel liveTunnel = await managementService.GetTunnelAsync(
                tunnel.TunnelId,
                tunnel.ClusterId,
                includePorts: true,
                includeAccessControl: true) ?? tunnel;

            SshTunnelAccessAssessment assessment = SshTunnelAccessEvaluator.Evaluate(
                liveTunnel,
                activeSshPort: ComputeEffectivePort(),
                isSystemServiceMode: IsSystemServiceModeSelected,
                passwordAuthentication: lastSystemStatus?.Config.PasswordAuthentication);

            if (!assessment.CanRemoveTunnelAnonymousRule)
            {
                await LoadTunnelsAsync();
                messenger.Send(new BannerMessage(
                    "Manage access rules on Tunnels page",
                    "Anonymous access is inherited or configured on a specific port and cannot be removed here. Use Manage Access Control to update it.",
                    BannerSeverity.Warning));
                return;
            }

            TunnelAccessControlEntry[] remainingEntries = SshTunnelAccessEvaluator.RemoveRemovableTunnelAnonymousEntries(liveTunnel);
            Tunnel patch = new()
            {
                TunnelId = liveTunnel.TunnelId,
                ClusterId = liveTunnel.ClusterId,
                Domain = liveTunnel.Domain,
                AccessControl = new TunnelAccessControl(remainingEntries),
            };

            await managementService.UpdateTunnelAsync(patch);
            await LoadTunnelsAsync();
            messenger.Send(new BannerMessage(
                "Anonymous access removed",
                $"Removed anonymous access rule from '{liveTunnel.Name ?? liveTunnel.TunnelId}'.",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Failed to remove anonymous access", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTunnel))]
    public async Task RefreshHostedPortsAsync()
    {
        if (SelectedMachineTunnel is not { } tunnel || string.IsNullOrWhiteSpace(tunnel.TunnelId))
        {
            return;
        }

        try
        {
            await sessionManager.RefreshHostedPortsAsync(tunnel.TunnelId, tunnel.ClusterId ?? "default");
            messenger.Send(new BannerMessage("Ports refreshed", "Updated forwarded SSH ports on the live host session.", BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Refresh failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelectedTunnel))]
    public void ManageAccessControl()
    {
        if (SelectedMachineTunnel is { TunnelId: { } tid })
        {
            messenger.Send(new NavigateMessage("tunnels", tid));
        }
    }

    [RelayCommand]
    public void OpenAccount() => messenger.Send(new NavigateMessage("account"));

    [RelayCommand(CanExecute = nameof(HasHostKeyFingerprints))]
    public void CopyHostKeyFingerprints() => CopyCommand("Copied SSH host key fingerprint", HostKeyFingerprintsText);

    [RelayCommand]
    public void CopyDtsshConfig() => CopyCommand("Copied ~/.ssh/config snippet", DtsshConfigSnippet);

    [RelayCommand]
    public void CopyDtsshOneLiner() => CopyCommand("Copied SSH command", DtsshOneLiner);

    [RelayCommand]
    public void CopyDevTunnelCli() => CopyCommand("Copied devtunnel CLI steps", DevTunnelCliSnippet);

    [RelayCommand]
    public void CopyVsCodeRemote() => CopyCommand("Copied VS Code Remote-SSH command", VsCodeRemoteSnippet);

    private void InspectLocalSsh()
    {
        LocalSshServerStatus sys = localSshService.Inspect();
        lastSystemStatus = sys;
        IsOpenSshInstalled = sys.IsOpenSshServerInstalled;
        IsSystemSshdReady = sys.IsReadyForSystemHosting;
        SystemSshdSummaryText = sys.SummaryText;
        SystemServiceStateText = $"{sys.ServiceState} (Startup: {sys.ServiceStartType})";
        SystemConfigPortText = sys.Config.ConfigReadable
            ? $"Port {sys.Config.EffectivePort}"
            : $"Port {sys.Config.EffectivePort} (default; config unreadable or missing)";
        AuthorizedKeysPathText = sys.ActiveAuthorizedKeysPath;
        RequiresAdminKeysAcl = sys.RequiresAdminAuthorizedKeysAcl;

        if (string.IsNullOrWhiteSpace(ClientUserName) && sys.SuggestedUsernames.Count > 0)
        {
            ClientUserName = sys.SuggestedUsernames[0];
        }

        UserModeSshStatus userStatus = userModeSshManager.CurrentStatus;
        lastUserModeStatus = userStatus;
        string? detectedUserSshd = userModeSshManager.DetectSshdExecutable(settingsStore.Current.UserModeSshdExecutablePath);
        IsUserModeSshdFound = !string.IsNullOrWhiteSpace(detectedUserSshd);
        IsUserModeSshdRunning = userStatus.IsRunning;
        UserModeSshdStatusText = userStatus.IsRunning
            ? $"Running on 127.0.0.1:{userStatus.Port} (PID {userStatus.ProcessId}, no elevation)"
            : !string.IsNullOrWhiteSpace(userStatus.LastError)
                ? $"Stopped — {userStatus.LastError}"
                : IsUserModeSshdFound
                    ? $"Ready (unprivileged loopback mode using {detectedUserSshd})"
                    : "sshd.exe not found — install OpenSSH Server optional feature to use user-mode or system sshd.";

        OnPropertyChanged(nameof(ActiveAuthorizedKeysDisplay));
        OnPropertyChanged(nameof(RequiresAdminKeyAppend));
        UpdateEffectivePortAndSnippets();
    }

    private async Task LoadTunnelsAsync(CancellationToken cancellationToken = default)
    {
        if (!authService.CurrentAccount.IsSignedIn)
        {
            IsSignedOut = true;
            AvailableTunnels.Clear();
            suppressCallbacks = true;
            SelectedMachineTunnelIndex = -1;
            suppressCallbacks = false;
            HasStaleTunnelWarning = false;
            StaleTunnelWarningText = string.Empty;
            UpdateAccessControlAssessment();
            UpdateHostingState();
            RebuildSnippets();
            return;
        }

        IsSignedOut = false;
        IsBusy = true;
        try
        {
            IReadOnlyList<Tunnel> tunnels = await managementService.ListTunnelsAsync(
                ownedTunnelsOnly: true,
                cancellationToken: cancellationToken);

            string? savedId = settingsStore.Current.MachineSshTunnelId;
            string? savedCluster = settingsStore.Current.MachineSshClusterId;
            ushort effectivePort = ComputeEffectivePort();

            suppressCallbacks = true;
            try
            {
                AvailableTunnels.Clear();
                int matchIndex = -1;
                for (int i = 0; i < tunnels.Count; i++)
                {
                    Tunnel t = tunnels[i];
                    string baseLabel = !string.IsNullOrWhiteSpace(t.Name)
                        ? $"{t.Name} ({t.TunnelId}.{t.ClusterId})"
                        : $"{t.TunnelId}.{t.ClusterId}";
                    SshTunnelAccessAssessment itemAccess = SshTunnelAccessEvaluator.Evaluate(
                        t,
                        activeSshPort: effectivePort,
                        isSystemServiceMode: IsSystemServiceModeSelected,
                        passwordAuthentication: lastSystemStatus?.Config.PasswordAuthentication);
                    string label = baseLabel + SshTunnelAccessEvaluator.FormatPickerSuffix(itemAccess);
                    AvailableTunnels.Add(new MachineTunnelOption(t, label));

                    if (!string.IsNullOrWhiteSpace(savedId)
                        && string.Equals(t.TunnelId, savedId, StringComparison.OrdinalIgnoreCase)
                        && (string.IsNullOrWhiteSpace(savedCluster)
                            || string.Equals(t.ClusterId, savedCluster, StringComparison.OrdinalIgnoreCase)))
                    {
                        matchIndex = i;
                    }
                }

                if (!string.IsNullOrWhiteSpace(savedId) && matchIndex < 0)
                {
                    HasStaleTunnelWarning = true;
                    StaleTunnelWarningText = $"Saved machine SSH tunnel '{savedId}' was not found. Select an existing tunnel or create a new one.";
                    SelectedMachineTunnelIndex = -1;
                }
                else
                {
                    HasStaleTunnelWarning = false;
                    StaleTunnelWarningText = string.Empty;
                    SelectedMachineTunnelIndex = matchIndex;
                }
            }
            finally
            {
                suppressCallbacks = false;
            }

            SyncAutoHostToggle();
            UpdateAccessControlAssessment();
            UpdateHostingState();
            RebuildSnippets();
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Failed to load tunnels", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpdateEffectivePortAndSnippets()
    {
        ActiveSshPort = ComputeEffectivePort();
        UpdateHostKeyFingerprints();
        UpdateAccessControlAssessment();
        RebuildSnippets();
    }

    private void UpdateHostKeyFingerprints()
    {
        IReadOnlyList<SshHostKeyFingerprint> fingerprints = IsUserModeSelected
            ? lastUserModeStatus?.HostKeyFingerprints ?? []
            : lastSystemStatus?.HostKeyFingerprints ?? [];

        if (fingerprints.Count > 0)
        {
            HasHostKeyFingerprints = true;
            HostKeyFingerprintsText = OpenSshHostKeyFingerprintReader.FormatDisplayBlock(fingerprints);
        }
        else
        {
            HasHostKeyFingerprints = false;
            HostKeyFingerprintsText = IsUserModeSelected
                ? "Host key will be generated automatically when user-mode sshd starts for the first time."
                : "No host public keys found yet — start the OpenSSH Server (sshd) service once to generate host keys.";
        }
    }

    private void UpdateAccessControlAssessment()
    {
        if (SelectedMachineTunnel is not { } tunnel)
        {
            SelectedTunnelAccessLevel = SshTunnelAccessLevel.OwnerOnly;
            CanRemoveTunnelAnonymousRule = false;
            AccessControlWarningTitle = string.Empty;
            AccessControlWarningText = string.Empty;
            return;
        }

        SshTunnelAccessAssessment assessment = SshTunnelAccessEvaluator.Evaluate(
            tunnel,
            activeSshPort: ComputeEffectivePort(),
            isSystemServiceMode: IsSystemServiceModeSelected,
            passwordAuthentication: lastSystemStatus?.Config.PasswordAuthentication);

        ApplyAccessControlAssessment(assessment);
    }

    private void ApplyAccessControlAssessment(SshTunnelAccessAssessment assessment)
    {
        SelectedTunnelAccessLevel = assessment.Level;
        CanRemoveTunnelAnonymousRule = assessment.CanRemoveTunnelAnonymousRule;
        AccessControlWarningTitle = assessment.Title;
        AccessControlWarningText = assessment.Message;
    }

    private ushort ComputeEffectivePort()
    {
        if (IsUserModeSelected)
        {
            if (userModeSshManager.CurrentStatus.IsRunning && userModeSshManager.CurrentStatus.Port >= UserSshdConfigGenerator.MinUnprivilegedPort)
            {
                return userModeSshManager.CurrentStatus.Port;
            }

            if (ushort.TryParse(UserModePortText?.Trim(), out ushort parsed) && parsed >= UserSshdConfigGenerator.MinUnprivilegedPort)
            {
                return parsed;
            }

            return settingsStore.Current.UserModeSshPort >= UserSshdConfigGenerator.MinUnprivilegedPort
                ? settingsStore.Current.UserModeSshPort
                : UserSshdConfigGenerator.DefaultUserModePort;
        }

        return lastSystemStatus?.Config.EffectivePort ?? SshdConfigParser.DefaultPort;
    }

    private bool TryParseUserModePort(out ushort port, out string? error)
    {
        if (!ushort.TryParse(UserModePortText?.Trim(), out port) || port < UserSshdConfigGenerator.MinUnprivilegedPort)
        {
            error = $"Enter an unprivileged port between {UserSshdConfigGenerator.MinUnprivilegedPort} and 65535.";
            return false;
        }

        error = null;
        return true;
    }

    private void UpdateHostingState()
    {
        Tunnel? tunnel = SelectedMachineTunnel;
        if (tunnel is null)
        {
            IsMachineTunnelHosted = false;
            ShowNotHostedHint = !IsSignedOut;
            HostingStatusText = IsSignedOut ? "Sign in to create or host an SSH tunnel." : "No machine SSH tunnel selected.";
            HostActionButtonText = "Start Hosting";
            return;
        }

        TunnelSessionSnapshot? session = FindHostSession(tunnel);
        IsMachineTunnelHosted = session is { IsConnected: true };
        ShowNotHostedHint = !IsMachineTunnelHosted;

        HostActionButtonText = session switch
        {
            { IsConnected: true } => "Stop Hosting",
            { IsConnecting: true } => "Cancel Hosting",
            { Status: ConnectionStatus.Disconnected } => "Retry Hosting",
            _ => "Start Hosting",
        };

        HostingStatusText = session switch
        {
            { IsConnected: true } => $"Actively hosting {session.DisplayName} (port {ActiveSshPort})",
            { IsConnecting: true } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => $"Retrying: {session.ErrorMessage}",
            { IsConnecting: true } => "Connecting host to Dev Tunnels relay...",
            { Status: ConnectionStatus.Disconnected } when !string.IsNullOrWhiteSpace(session.ErrorMessage) => $"Disconnected: {session.ErrorMessage}",
            { Status: ConnectionStatus.Disconnected } => "Host disconnected",
            _ => "Not currently hosted — click Start Hosting before connecting from another device.",
        };
    }

    private void RebuildSnippets()
    {
        Tunnel? tunnel = SelectedMachineTunnel;
        if (tunnel is null)
        {
            DtsshConfigSnippet = "# Select or create a Dev Tunnel for this machine to generate client snippets.";
            DtsshOneLiner = string.Empty;
            DevTunnelCliSnippet = string.Empty;
            VsCodeRemoteSnippet = string.Empty;
            return;
        }

        string target = dtsshService.ResolveTunnelTarget(tunnel, preferGlobalName: PreferGlobalTunnelName);
        ushort port = ComputeEffectivePort();
        SshHostClientSnippets snippets = SshHostSetupSnippetBuilder.BuildClientSnippets(
            dtsshService,
            target,
            port,
            ClientUserName);

        DtsshConfigSnippet = snippets.DtsshConfigBlock;
        DtsshOneLiner = snippets.DtsshOneLiner;
        DevTunnelCliSnippet = snippets.DevTunnelCliSteps;
        VsCodeRemoteSnippet = snippets.VsCodeRemoteCommand;
    }

    private void SyncAutoHostToggle()
    {
        suppressCallbacks = true;
        try
        {
            Tunnel? tunnel = SelectedMachineTunnel;
            if (tunnel is null)
            {
                AutoHostOnStartup = false;
                return;
            }

            PinnedTunnelEntry? pinned = settingsStore.Current.PinnedTunnels.FirstOrDefault(p =>
                string.Equals(p.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(p.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));
            AutoHostOnStartup = pinned?.AutoHostOnStartup == true;
        }
        finally
        {
            suppressCallbacks = false;
        }
    }

    private async Task ApplyAutoHostOnStartupAsync(Tunnel tunnel, bool enable)
    {
        if (string.IsNullOrWhiteSpace(tunnel.TunnelId) || string.IsNullOrWhiteSpace(tunnel.ClusterId))
        {
            return;
        }

        if (enable)
        {
            SshTunnelAccessAssessment assessment = SshTunnelAccessEvaluator.Evaluate(
                tunnel,
                activeSshPort: ComputeEffectivePort(),
                isSystemServiceMode: IsSystemServiceModeSelected,
                passwordAuthentication: lastSystemStatus?.Config.PasswordAuthentication);
            if (assessment.BlocksSshHosting)
            {
                suppressCallbacks = true;
                AutoHostOnStartup = false;
                suppressCallbacks = false;
                messenger.Send(new BannerMessage(assessment.Title, assessment.Message, BannerSeverity.Error));
                return;
            }
        }

        AppSettings current = settingsStore.Current;
        List<PinnedTunnelEntry> pinned = [.. current.PinnedTunnels];
        int idx = pinned.FindIndex(p =>
            string.Equals(p.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));

        if (idx >= 0)
        {
            pinned[idx] = pinned[idx] with { AutoHostOnStartup = enable };
        }
        else if (enable)
        {
            pinned.Add(new PinnedTunnelEntry
            {
                TunnelId = tunnel.TunnelId,
                ClusterId = tunnel.ClusterId,
                DisplayName = tunnel.Name ?? $"{tunnel.TunnelId}.{tunnel.ClusterId}",
                DefaultPorts = [ComputeEffectivePort()],
                AutoHostOnStartup = true,
            });
        }

        await PersistSettingsAsync(current with { PinnedTunnels = pinned });
    }

    private async Task PersistSettingsAsync(AppSettings next)
    {
        try
        {
            await settingsStore.SaveAsync(next);
            messenger.Send(new SettingsChangedMessage(next));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Failed to save SSH settings", ex.Message, BannerSeverity.Error));
        }
    }

    private async Task RunElevatedSetupCommandAsync(string actionTitle, string command)
    {
        if (setupLauncher is null)
        {
            CopyCommand($"Copied command for {actionTitle}", command);
            return;
        }

        IsBusy = true;
        try
        {
            ElevatedCommandResult result = await setupLauncher.LaunchElevatedCommandAsync(command);
            InspectLocalSsh();
            if (result.Cancelled)
            {
                messenger.Send(new BannerMessage(actionTitle, result.Message, BannerSeverity.Informational));
            }
            else if (result.Succeeded)
            {
                messenger.Send(new BannerMessage(actionTitle, result.Message, BannerSeverity.Success));
            }
            else
            {
                messenger.Send(new BannerMessage($"{actionTitle} failed", result.Message, BannerSeverity.Warning));
            }
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage($"{actionTitle} failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void CopyCommand(string title, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        clipboard.CopyText(text);
        messenger.Send(new BannerMessage(title, "Copied to clipboard.", BannerSeverity.Success));
    }

    private TunnelSessionSnapshot? FindHostSession(Tunnel tunnel) =>
        sessionManager.Sessions.FirstOrDefault(s =>
            s.Kind == TunnelSessionKind.Host
            && string.Equals(s.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(s.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));

    private void OnSessionsChanged(object? sender, EventArgs e) =>
        dispatcher.TryEnqueue(UpdateHostingState);

    private void OnUserModeSshdChanged(object? sender, EventArgs e) =>
        dispatcher.TryEnqueue(InspectLocalSsh);
}
