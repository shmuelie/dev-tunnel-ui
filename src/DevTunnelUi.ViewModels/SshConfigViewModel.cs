using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels;

public sealed record SshTunnelCandidate(
    string DisplayLabel,
    string DefaultHostAlias,
    string TunnelIdClusterTarget,
    string? GlobalTunnelName,
    ushort PortNumber);

public sealed partial class SshHostEntryItemViewModel : ObservableObject
{
    public SshHostEntryItemViewModel(SshConfigEntry entry)
    {
        Entry = entry;
        HostAlias = entry.HostAlias;
        string userPrefix = string.IsNullOrWhiteSpace(entry.User) ? string.Empty : $"{entry.User}@";
        Subtitle = $"{userPrefix}{entry.HostName} (port {entry.Port})";
        BadgeText = entry.IsManaged ? "Managed" : "User";
        IsManaged = entry.IsManaged;
    }

    public SshConfigEntry Entry { get; }

    [ObservableProperty]
    public partial string HostAlias { get; set; }

    [ObservableProperty]
    public partial string Subtitle { get; set; }

    [ObservableProperty]
    public partial string BadgeText { get; set; }

    [ObservableProperty]
    public partial bool IsManaged { get; set; }
}

public sealed partial class SshConfigViewModel : AsyncPageViewModelBase
{
    private readonly IDevTunnelAuthService authService;
    private readonly IDevTunnelManagementService managementService;
    private readonly IAppSettingsStore settingsStore;
    private readonly IDtsshService dtsshService;
    private readonly ISshConfigFileEditor sshConfigEditor;
    private readonly IDialogService dialogService;
    private readonly IClipboardLauncher clipboard;
    private readonly ISshTerminalLauncher sshTerminalLauncher;

    private string? editingOriginalManagedAlias;
    private bool suppressTunnelSelectionChange;

    public SshConfigViewModel(
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        IAppSettingsStore settingsStore,
        IDtsshService dtsshService,
        ISshConfigFileEditor sshConfigEditor,
        IDialogService dialogService,
        IClipboardLauncher clipboard,
        ISshTerminalLauncher sshTerminalLauncher,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        TimeProvider? timeProvider = null)
        : base(dispatcher, messenger, timeProvider)
    {
        this.authService = authService;
        this.managementService = managementService;
        this.settingsStore = settingsStore;
        this.dtsshService = dtsshService;
        this.sshConfigEditor = sshConfigEditor;
        this.dialogService = dialogService;
        this.clipboard = clipboard;
        this.sshTerminalLauncher = sshTerminalLauncher;

        ConfigFilePath = sshConfigEditor.DefaultConfigPath;
        DtsshStatusText = string.Empty;
        ShowCliCacheHint = !settingsStore.Current.ShareCliTokenCache;
        TunnelCandidatesHint = "Sign in on the Account page to quick-fill from your Dev Tunnels.";

        HostAlias = string.Empty;
        HostName = string.Empty;
        UserName = string.Empty;
        PortNumber = 22;
        IdentityFile = string.Empty;
        UseOpenSshTokens = true;
        PreviewSnippet = string.Empty;
        ValidationMessage = string.Empty;
        EditorHeaderText = "New SSH Host Entry";
        SelectedTunnelCandidateIndex = -1;

        RefreshEnvironmentStatus();
        UpdatePreview();
    }

    public ObservableCollection<SshHostEntryItemViewModel> Entries { get; } = [];
    public ObservableCollection<SshTunnelCandidate> TunnelCandidates { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDtsshMissingHint))]
    public partial bool IsDtsshAvailable { get; set; }

    public bool ShowDtsshMissingHint => !IsDtsshAvailable;

    [ObservableProperty]
    public partial string DtsshStatusText { get; set; }

    [ObservableProperty]
    public partial string ConfigFilePath { get; set; }

    [ObservableProperty]
    public partial bool ShowCliCacheHint { get; set; }

    [ObservableProperty]
    public partial bool HasEntries { get; set; }

    [ObservableProperty]
    public partial bool HasTunnelCandidates { get; set; }

    [ObservableProperty]
    public partial string TunnelCandidatesHint { get; set; }

    [ObservableProperty]
    public partial int SelectedTunnelCandidateIndex { get; set; }

    [ObservableProperty]
    public partial bool UseGlobalTunnelName { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveSelected))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedEntryCommand))]
    public partial SshHostEntryItemViewModel? SelectedEntry { get; set; }

    public bool CanRemoveSelected => SelectedEntry?.IsManaged == true;

    [ObservableProperty]
    public partial string EditorHeaderText { get; set; }

    [ObservableProperty]
    public partial bool IsEditingManagedEntry { get; set; }

    [ObservableProperty]
    public partial bool IsViewingUnmanagedEntry { get; set; }

    [ObservableProperty]
    public partial string HostAlias { get; set; }

    [ObservableProperty]
    public partial string HostName { get; set; }

    [ObservableProperty]
    public partial string UserName { get; set; }

    [ObservableProperty]
    public partial double PortNumber { get; set; }

    [ObservableProperty]
    public partial string IdentityFile { get; set; }

    [ObservableProperty]
    public partial bool UseOpenSshTokens { get; set; }

    [ObservableProperty]
    public partial string PreviewSnippet { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    public partial string ValidationMessage { get; set; }

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationMessage);

    partial void OnSelectedEntryChanged(SshHostEntryItemViewModel? value)
    {
        if (value is null)
        {
            return;
        }

        SshConfigEntry entry = value.Entry;
        editingOriginalManagedAlias = entry.IsManaged ? entry.HostAlias : null;
        IsEditingManagedEntry = entry.IsManaged;
        IsViewingUnmanagedEntry = !entry.IsManaged;
        EditorHeaderText = entry.IsManaged
            ? $"Managed Entry: {entry.HostAlias}"
            : $"Existing ~/.ssh/config Entry: {entry.HostAlias}";

        HostAlias = entry.HostAlias;
        HostName = entry.HostName;
        UserName = entry.User ?? string.Empty;
        PortNumber = entry.Port;
        IdentityFile = entry.IdentityFile ?? string.Empty;
        UseOpenSshTokens = entry.UsesOpenSshTokens;
        ValidationMessage = string.Empty;

        suppressTunnelSelectionChange = true;
        try
        {
            SelectedTunnelCandidateIndex = -1;
        }
        finally
        {
            suppressTunnelSelectionChange = false;
        }

        UpdatePreview();
    }

    partial void OnSelectedTunnelCandidateIndexChanged(int value)
    {
        if (suppressTunnelSelectionChange || value < 0 || value >= TunnelCandidates.Count)
        {
            return;
        }

        ApplyTunnelCandidate(TunnelCandidates[value]);
    }

    partial void OnUseGlobalTunnelNameChanged(bool value)
    {
        if (SelectedTunnelCandidateIndex >= 0 && SelectedTunnelCandidateIndex < TunnelCandidates.Count)
        {
            ApplyTunnelCandidate(TunnelCandidates[SelectedTunnelCandidateIndex]);
        }
    }

    partial void OnHostAliasChanged(string value) => UpdatePreview();
    partial void OnHostNameChanged(string value) => UpdatePreview();
    partial void OnUserNameChanged(string value) => UpdatePreview();
    partial void OnPortNumberChanged(double value) => UpdatePreview();
    partial void OnIdentityFileChanged(string value) => UpdatePreview();
    partial void OnUseOpenSshTokensChanged(bool value) => UpdatePreview();

    protected override void OnActivated()
    {
        RefreshEnvironmentStatus();
    }

    protected override void OnSettingsChanged(AppSettings settings)
    {
        RefreshEnvironmentStatus();
        UpdatePreview();
    }

    protected override void OnSignedOut()
    {
        base.OnSignedOut();
        TunnelCandidates.Clear();
        HasTunnelCandidates = false;
        TunnelCandidatesHint = "Sign in on the Account page to quick-fill from your Dev Tunnels.";
    }

    protected override async Task<bool> LoadDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            RefreshEnvironmentStatus();

            string? keepAlias = SelectedEntry?.HostAlias ?? editingOriginalManagedAlias;
            IReadOnlyList<SshConfigEntry> parsed = await sshConfigEditor.ReadEntriesAsync(cancellationToken: cancellationToken);

            Entries.Clear();
            SshHostEntryItemViewModel? restored = null;
            foreach (SshConfigEntry entry in parsed)
            {
                SshHostEntryItemViewModel item = new(entry);
                Entries.Add(item);
                if (keepAlias is not null && string.Equals(entry.HostAlias, keepAlias, StringComparison.OrdinalIgnoreCase))
                {
                    restored = item;
                }
            }

            HasEntries = Entries.Count > 0;
            if (restored is not null)
            {
                SelectedEntry = restored;
            }
            else if (SelectedEntry is not null && !Entries.Contains(SelectedEntry))
            {
                NewEntry();
            }

            await LoadTunnelCandidatesAsync(cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Failed to load SSH configuration", ex.Message, BannerSeverity.Error));
            return false;
        }
    }

    [RelayCommand]
    public void NewEntry()
    {
        SelectedEntry = null;
        editingOriginalManagedAlias = null;
        IsEditingManagedEntry = false;
        IsViewingUnmanagedEntry = false;
        EditorHeaderText = "New SSH Host Entry";
        HostAlias = string.Empty;
        HostName = string.Empty;
        UserName = string.Empty;
        PortNumber = 22;
        IdentityFile = string.Empty;
        UseOpenSshTokens = true;
        ValidationMessage = string.Empty;

        suppressTunnelSelectionChange = true;
        try
        {
            SelectedTunnelCandidateIndex = -1;
        }
        finally
        {
            suppressTunnelSelectionChange = false;
        }

        UpdatePreview();
    }

    [RelayCommand]
    public async Task SaveEntryAsync()
    {
        if (!TryBuildValidatedSnippet(out string alias, out string snippet))
        {
            return;
        }

        // Guard against silently creating a duplicate block for a non-managed user entry with the same alias.
        bool collidesWithUnmanaged = Entries.Any(e =>
            !e.IsManaged
            && string.Equals(e.HostAlias, alias, StringComparison.OrdinalIgnoreCase));
        if (collidesWithUnmanaged)
        {
            ValidationMessage = $"An existing user-authored Host '{alias}' already exists in ~/.ssh/config. Choose a distinct Host alias or edit the existing block directly.";
            return;
        }

        try
        {
            string savedPath = await sshConfigEditor.SaveManagedEntryAsync(
                alias,
                snippet,
                previousHostAlias: editingOriginalManagedAlias);
            editingOriginalManagedAlias = alias;
            InvalidateCache();
            await EnsureLoadedAsync(forceRefresh: true);
            Messenger.Send(new BannerMessage(
                "Saved ~/.ssh/config entry",
                $"Host '{alias}' saved to {savedPath}. Connect with: ssh {alias}",
                BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Save ~/.ssh/config failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelected))]
    public async Task RemoveSelectedEntryAsync()
    {
        if (SelectedEntry is not { IsManaged: true } item)
        {
            return;
        }

        bool confirmed = await dialogService.ConfirmAsync(
            "Remove SSH Host entry?",
            $"Remove the DevTunnel UI managed Host '{item.HostAlias}' block from {ConfigFilePath}?",
            "Remove");
        if (!confirmed)
        {
            return;
        }

        try
        {
            await sshConfigEditor.RemoveManagedEntryAsync(item.HostAlias);
            NewEntry();
            InvalidateCache();
            await EnsureLoadedAsync(forceRefresh: true);
            Messenger.Send(new BannerMessage(
                "Removed SSH Host entry",
                $"Removed Host '{item.HostAlias}' from {ConfigFilePath}.",
                BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Remove failed", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    public void OpenSshTerminal()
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

            if (SelectedEntry is not null && !IsWildcardPattern(SelectedEntry.HostAlias))
            {
                sshTerminalLauncher.LaunchSshHost(SelectedEntry.HostAlias);
                NotifyCacheHintIfNeeded(s);
                return;
            }

            if (!TryValidateCoreFields(out _, out string target, out ushort port, out string? user))
            {
                return;
            }

            string proxy = dtsshService.BuildProxyCommand(
                target,
                port,
                executablePath: s.DtsshExecutablePath,
                connectTimeoutSeconds: s.DtsshConnectTimeoutSeconds);
            string destination = string.IsNullOrWhiteSpace(user) ? target : $"{user}@{target}";
            sshTerminalLauncher.LaunchSshWithProxyCommand(proxy, destination);
            NotifyCacheHintIfNeeded(s);
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Failed to launch SSH terminal", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    public void CopySshCommand()
    {
        if (SelectedEntry is not null && !IsWildcardPattern(SelectedEntry.HostAlias))
        {
            string shortCmd = $"ssh {SelectedEntry.HostAlias}";
            clipboard.CopyText(shortCmd);
            Messenger.Send(new BannerMessage("Copied SSH command", shortCmd, BannerSeverity.Success));
            return;
        }

        if (!TryValidateCoreFields(out _, out string target, out ushort port, out string? user))
        {
            return;
        }

        AppSettings s = settingsStore.Current;
        string cmd = dtsshService.BuildSshCommand(
            target,
            port,
            user,
            s.DtsshExecutablePath,
            s.DtsshConnectTimeoutSeconds);
        clipboard.CopyText(cmd);
        Messenger.Send(new BannerMessage("Copied SSH command", cmd, BannerSeverity.Success));
    }

    [RelayCommand]
    public void CopySnippet()
    {
        if (IsViewingUnmanagedEntry && SelectedEntry is not null && !string.IsNullOrWhiteSpace(SelectedEntry.Entry.RawBlock))
        {
            clipboard.CopyText(SelectedEntry.Entry.RawBlock);
            Messenger.Send(new BannerMessage("Copied ~/.ssh/config block", $"Host {SelectedEntry.HostAlias} copied.", BannerSeverity.Success));
            return;
        }

        if (!TryBuildValidatedSnippet(out string alias, out string snippet))
        {
            return;
        }

        clipboard.CopyText(snippet);
        Messenger.Send(new BannerMessage("Copied ~/.ssh/config snippet", $"Host {alias} copied to clipboard.", BannerSeverity.Success));
    }

    [RelayCommand]
    public void OpenConfigFile()
    {
        if (!File.Exists(ConfigFilePath))
        {
            Messenger.Send(new BannerMessage(
                "No ~/.ssh/config yet",
                "Save an entry first to create ~/.ssh/config.",
                BannerSeverity.Informational));
            return;
        }

        clipboard.OpenUrl(ConfigFilePath);
    }

    [RelayCommand]
    private void OpenAccount() => Messenger.Send(new NavigateMessage("account"));

    [RelayCommand]
    private void OpenSettings() => Messenger.Send(new NavigateMessage("settings"));

    private async Task LoadTunnelCandidatesAsync(CancellationToken cancellationToken)
    {
        TunnelCandidates.Clear();
        if (!authService.CurrentAccount.IsSignedIn)
        {
            HasTunnelCandidates = false;
            TunnelCandidatesHint = "Sign in on the Account page to quick-fill from your Dev Tunnels.";
            return;
        }

        try
        {
            IReadOnlyList<Tunnel> tunnels = await managementService.ListTunnelsAsync(ownedTunnelsOnly: false, cancellationToken: cancellationToken);
            foreach (Tunnel tunnel in tunnels)
            {
                if (string.IsNullOrWhiteSpace(tunnel.TunnelId) && string.IsNullOrWhiteSpace(tunnel.Name))
                {
                    continue;
                }

                string idTarget = dtsshService.ResolveTunnelTarget(tunnel, preferGlobalName: false);
                string? globalName = string.IsNullOrWhiteSpace(tunnel.Name) ? null : tunnel.Name.Trim();
                TunnelPort[] candidatePorts = (tunnel.Ports ?? [])
                    .Where(dtsshService.IsSshPortCandidate)
                    .OrderBy(p => p.PortNumber)
                    .ToArray();

                if (candidatePorts.Length == 0)
                {
                    string alias = dtsshService.BuildDefaultHostAlias(tunnel, 22);
                    string label = !string.IsNullOrWhiteSpace(globalName)
                        ? $"{globalName} ({idTarget}) — port 22"
                        : $"{idTarget} — port 22";
                    TunnelCandidates.Add(new SshTunnelCandidate(label, alias, idTarget, globalName, 22));
                }
                else
                {
                    foreach (TunnelPort port in candidatePorts)
                    {
                        string alias = dtsshService.BuildDefaultHostAlias(tunnel, port.PortNumber);
                        string portLabel = string.IsNullOrWhiteSpace(port.Name)
                            ? $"port {port.PortNumber}"
                            : $"port {port.PortNumber} ({port.Name})";
                        string label = !string.IsNullOrWhiteSpace(globalName)
                            ? $"{globalName} ({idTarget}) — {portLabel}"
                            : $"{idTarget} — {portLabel}";
                        TunnelCandidates.Add(new SshTunnelCandidate(label, alias, idTarget, globalName, port.PortNumber));
                    }
                }
            }

            HasTunnelCandidates = TunnelCandidates.Count > 0;
            TunnelCandidatesHint = HasTunnelCandidates
                ? "Pick a Dev Tunnel port to auto-fill Host, HostName, and Port."
                : "No Dev Tunnels found for the signed-in account. You can still configure entries manually.";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            HasTunnelCandidates = false;
            TunnelCandidatesHint = "Could not load Dev Tunnels right now. You can still configure entries manually.";
        }
    }

    private void ApplyTunnelCandidate(SshTunnelCandidate candidate)
    {
        if (IsViewingUnmanagedEntry)
        {
            SelectedEntry = null;
            editingOriginalManagedAlias = null;
            IsEditingManagedEntry = false;
            IsViewingUnmanagedEntry = false;
            EditorHeaderText = "New SSH Host Entry";
        }

        HostAlias = candidate.DefaultHostAlias;
        HostName = UseGlobalTunnelName && !string.IsNullOrWhiteSpace(candidate.GlobalTunnelName)
            ? candidate.GlobalTunnelName
            : candidate.TunnelIdClusterTarget;
        PortNumber = candidate.PortNumber;
        ValidationMessage = string.Empty;
        UpdatePreview();
    }

    private void RefreshEnvironmentStatus()
    {
        AppSettings s = settingsStore.Current;
        DtsshDetectionResult detection = dtsshService.Detect(s.DtsshExecutablePath);
        IsDtsshAvailable = detection.IsAvailable;
        DtsshStatusText = detection.StatusText;
        ConfigFilePath = sshConfigEditor.DefaultConfigPath;
        ShowCliCacheHint = !s.ShareCliTokenCache && detection.Source != DtsshSourceKind.Bundled;
    }

    private void NotifyCacheHintIfNeeded(AppSettings s)
    {
        if (!s.ShareCliTokenCache)
        {
            Messenger.Send(new BannerMessage(
                "Launched dtssh terminal",
                "dtssh uses devtunnel CLI sign-in. Enable shared CLI token cache in Settings if authentication fails.",
                BannerSeverity.Informational));
        }
    }

    private bool TryValidateCoreFields(out string alias, out string target, out ushort port, out string? user)
    {
        alias = string.Empty;
        target = string.Empty;
        port = 22;
        user = null;

        try
        {
            alias = DtsshService.ValidateHostAlias(HostAlias);
        }
        catch (ArgumentException ex)
        {
            ValidationMessage = ex.Message;
            return false;
        }

        if (string.IsNullOrWhiteSpace(HostName))
        {
            ValidationMessage = "Tunnel target (HostName) is required (e.g. my-tunnel.usw2 or a global tunnel name).";
            return false;
        }

        target = HostName.Trim();

        if (double.IsNaN(PortNumber) || PortNumber < 1 || PortNumber > 65535 || Math.Floor(PortNumber) != PortNumber)
        {
            ValidationMessage = "Port must be a whole number between 1 and 65535.";
            return false;
        }

        port = (ushort)PortNumber;
        if (!string.IsNullOrWhiteSpace(UserName))
        {
            user = UserName.Trim();
            if (user.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                ValidationMessage = "Username cannot contain whitespace or control characters.";
                return false;
            }
        }

        ValidationMessage = string.Empty;
        return true;
    }

    private bool TryBuildValidatedSnippet(out string alias, out string snippet)
    {
        snippet = string.Empty;
        if (!TryValidateCoreFields(out alias, out string target, out ushort port, out string? user))
        {
            return false;
        }

        try
        {
            AppSettings s = settingsStore.Current;
            snippet = dtsshService.BuildSshConfigSnippet(
                alias,
                target,
                port,
                user,
                s.DtsshExecutablePath,
                s.DtsshConnectTimeoutSeconds,
                useOpenSshTokens: UseOpenSshTokens,
                identityFile: string.IsNullOrWhiteSpace(IdentityFile) ? null : IdentityFile.Trim());
            ValidationMessage = string.Empty;
            return true;
        }
        catch (ArgumentException ex)
        {
            ValidationMessage = ex.Message;
            return false;
        }
    }

    private void UpdatePreview()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(HostAlias) || string.IsNullOrWhiteSpace(HostName))
            {
                PreviewSnippet = "# Enter a Host alias and Tunnel target (HostName) to preview your ~/.ssh/config entry.";
                return;
            }

            ushort port = !double.IsNaN(PortNumber) && PortNumber >= 1 && PortNumber <= 65535
                ? (ushort)PortNumber
                : (ushort)22;
            AppSettings s = settingsStore.Current;
            PreviewSnippet = dtsshService.BuildSshConfigSnippet(
                HostAlias,
                HostName,
                port,
                string.IsNullOrWhiteSpace(UserName) ? null : UserName.Trim(),
                s.DtsshExecutablePath,
                s.DtsshConnectTimeoutSeconds,
                useOpenSshTokens: UseOpenSshTokens,
                identityFile: string.IsNullOrWhiteSpace(IdentityFile) ? null : IdentityFile.Trim());
        }
        catch (ArgumentException ex)
        {
            PreviewSnippet = $"# {ex.Message}";
        }
    }

    private static bool IsWildcardPattern(string alias) =>
        alias.Contains('*') || alias.Contains('?');
}
