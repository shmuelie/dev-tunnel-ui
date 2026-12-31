using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class SshTabView : View, ITuiTabView
{
    private readonly SshConfigViewModel configVm;
    private readonly SshHostViewModel hostVm;
    private readonly TuiAppContext appContext;

    private readonly OptionSelector sectionSelector;
    private readonly View clientSectionView;
    private readonly View hostSectionView;

    // Client (~/.ssh/config) controls
    private readonly Label dtsshStatusLabel;
    private readonly ListView entriesList;
    private readonly ListView candidatesList;
    private readonly TextField aliasField;
    private readonly TextField hostNameField;
    private readonly TextField userField;
    private readonly TextField portField;
    private readonly TextField identityField;
    private readonly CheckBox tokensCheck;
    private readonly ReadOnlyLinesView previewView;
    private readonly Label validationLabel;
    private readonly Button removeEntryBtn;
    private readonly ObservableCollection<string> entryLabels = [];
    private readonly ObservableCollection<string> candidateLabels = [];

    // Host (This Machine) controls
    private readonly Label hostLocalSshSummaryLabel;
    private readonly ListView machineTunnelList;
    private readonly TextField newTunnelNameField;
    private readonly TextField clientUserField;
    private readonly CheckBox autoHostCheck;
    private readonly Label accessWarningLabel;
    private readonly Label hostingStatusLabel;
    private readonly Button toggleHostingBtn;
    private readonly Button removeAnonBtn;
    private readonly ReadOnlyLinesView hostSnippetView;
    private readonly Button startUserSshdBtn;
    private readonly Button stopUserSshdBtn;
    private readonly ObservableCollection<string> machineTunnelLabels = [];

    private bool suppressConfigEvents;
    private bool suppressHostEvents;

    public SshTabView(SshConfigViewModel configVm, SshHostViewModel hostVm, TuiAppContext appContext)
    {
        this.configVm = configVm;
        this.hostVm = hostVm;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        sectionSelector = new()
        {
            X = 0,
            Y = 0,
            Orientation = Orientation.Horizontal,
            Labels = ["SSH Client (~/.ssh/config)", "This Machine (SSH Host)"],
            Value = 0,
        };
        Add(sectionSelector);

        // ============================================================
        // Section 1: SSH Client (~/.ssh/config)
        // ============================================================
        clientSectionView = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill() };

        dtsshStatusLabel = new() { X = 0, Y = 0, Width = Dim.Fill(), Text = configVm.DtsshStatusText };

        FrameView entriesPane = new()
        {
            Title = "~/.ssh/config Entries",
            X = 0,
            Y = 1,
            Width = Dim.Percent(35),
            Height = Dim.Percent(52),
        };
        entriesList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        entriesList.SetSource(entryLabels);
        Button newEntryBtn = new() { Text = "New", X = 0, Y = Pos.AnchorEnd(1) };
        removeEntryBtn = new() { Text = "Remove", X = Pos.Right(newEntryBtn) + 1, Y = Pos.AnchorEnd(1) };
        entriesPane.Add(entriesList, newEntryBtn, removeEntryBtn);

        FrameView candidatesPane = new()
        {
            Title = "Quick-Fill from Dev Tunnels",
            X = 0,
            Y = Pos.Bottom(entriesPane),
            Width = Dim.Percent(35),
            Height = Dim.Fill(),
        };
        candidatesList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        candidatesList.SetSource(candidateLabels);
        candidatesPane.Add(candidatesList);

        FrameView editorPane = new()
        {
            Title = "Entry Editor & Preview",
            X = Pos.Right(entriesPane),
            Y = 1,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        Label aliasLbl = new() { Text = "Host Alias:", X = 1, Y = 0 };
        aliasField = new() { X = 15, Y = 0, Width = Dim.Fill(2), Text = configVm.HostAlias };
        Label hostLbl = new() { Text = "Tunnel Target:", X = 1, Y = 1 };
        hostNameField = new() { X = 15, Y = 1, Width = Dim.Fill(2), Text = configVm.HostName };
        Label userLbl = new() { Text = "User (opt):", X = 1, Y = 2 };
        userField = new() { X = 15, Y = 2, Width = 22, Text = configVm.UserName };
        Label portLbl = new() { Text = "Port:", X = 39, Y = 2 };
        portField = new() { X = 45, Y = 2, Width = 8, Text = ((int)configVm.PortNumber).ToString() };
        Label idLbl = new() { Text = "IdentityFile:", X = 1, Y = 3 };
        identityField = new() { X = 15, Y = 3, Width = Dim.Fill(2), Text = configVm.IdentityFile };
        tokensCheck = new() { Text = "Use OpenSSH %h/%p tokens", X = 15, Y = 4, Value = CheckState.Checked };

        validationLabel = new() { X = 1, Y = 5, Width = Dim.Fill(2), Text = string.Empty };

        previewView = new()
        {
            X = 1,
            Y = 6,
            Width = Dim.Fill(2),
            Height = Dim.Fill(3),
        };
        previewView.SetText(configVm.PreviewSnippet);

        Button saveEntryBtn = new() { Text = "Save Entry", X = 1, Y = Pos.AnchorEnd(1) };
        Button openSshBtn = new() { Text = "Open SSH", X = Pos.Right(saveEntryBtn) + 1, Y = Pos.AnchorEnd(1) };
        Button copySshBtn = new() { Text = "Copy SSH", X = Pos.Right(openSshBtn) + 1, Y = Pos.AnchorEnd(1) };
        Button copySnippetBtn = new() { Text = "Copy Snippet", X = Pos.Right(copySshBtn) + 1, Y = Pos.AnchorEnd(1) };

        editorPane.Add(
            aliasLbl, aliasField, hostLbl, hostNameField, userLbl, userField, portLbl, portField,
            idLbl, identityField, tokensCheck, validationLabel, previewView,
            saveEntryBtn, openSshBtn, copySshBtn, copySnippetBtn);

        clientSectionView.Add(dtsshStatusLabel, entriesPane, candidatesPane, editorPane);

        // ============================================================
        // Section 2: This Machine (SSH Host & Client Snippets)
        // ============================================================
        hostSectionView = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false };

        hostLocalSshSummaryLabel = new() { X = 0, Y = 0, Width = Dim.Fill(), Text = hostVm.SystemSshdSummaryText };

        FrameView machinePane = new()
        {
            Title = "Machine SSH Tunnel",
            X = 0,
            Y = 2,
            Width = Dim.Percent(45),
            Height = Dim.Fill(),
        };

        Label newNameLbl = new() { Text = "New Name:", X = 1, Y = 0 };
        newTunnelNameField = new() { X = 11, Y = 0, Width = Dim.Fill(12), Text = hostVm.NewTunnelName };
        Button createMachineBtn = new() { Text = "Create", X = Pos.AnchorEnd(10), Y = 0 };

        machineTunnelList = new() { X = 1, Y = 2, Width = Dim.Fill(1), Height = Dim.Fill(9) };
        machineTunnelList.SetSource(machineTunnelLabels);

        accessWarningLabel = new() { X = 1, Y = Pos.AnchorEnd(7), Width = Dim.Fill(1), Text = string.Empty };
        hostingStatusLabel = new() { X = 1, Y = Pos.AnchorEnd(6), Width = Dim.Fill(1), Text = hostVm.HostingStatusText };
        autoHostCheck = new() { Text = "Auto-host on startup", X = 1, Y = Pos.AnchorEnd(5), Value = CheckState.UnChecked };
        Label clientUserLbl = new() { Text = "SSH User:", X = 1, Y = Pos.AnchorEnd(4) };
        clientUserField = new() { X = 11, Y = Pos.AnchorEnd(4), Width = Dim.Fill(2), Text = hostVm.ClientUserName };

        toggleHostingBtn = new() { Text = hostVm.HostActionButtonText, X = 1, Y = Pos.AnchorEnd(2) };
        Button manageAclBtn = new() { Text = "ACLs", X = Pos.Right(toggleHostingBtn) + 1, Y = Pos.AnchorEnd(2) };
        removeAnonBtn = new() { Text = "Remove Anon", X = Pos.Right(manageAclBtn) + 1, Y = Pos.AnchorEnd(2), Visible = false };

        startUserSshdBtn = new()
        {
            Text = "Start sshd",
            X = 1,
            Y = Pos.AnchorEnd(1),
            Visible = hostVm.IsLocalSshManagementSupported,
        };
        stopUserSshdBtn = new()
        {
            Text = "Stop sshd",
            X = Pos.Right(startUserSshdBtn) + 1,
            Y = Pos.AnchorEnd(1),
            Visible = hostVm.IsLocalSshManagementSupported,
        };

        machinePane.Add(
            newNameLbl, newTunnelNameField, createMachineBtn,
            machineTunnelList, accessWarningLabel, hostingStatusLabel, autoHostCheck,
            clientUserLbl, clientUserField, toggleHostingBtn, manageAclBtn, removeAnonBtn,
            startUserSshdBtn, stopUserSshdBtn);

        FrameView snippetsPane = new()
        {
            Title = "Client Connection Snippets",
            X = Pos.Right(machinePane),
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        hostSnippetView = new()
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Height = Dim.Fill(3),
        };

        Button copyHostConfigBtn = new() { Text = "Copy Config", X = 1, Y = Pos.AnchorEnd(1) };
        Button copyOneLinerBtn = new() { Text = "Copy One-Liner", X = Pos.Right(copyHostConfigBtn) + 1, Y = Pos.AnchorEnd(1) };
        Button copyVsCodeBtn = new() { Text = "Copy VS Code", X = Pos.Right(copyOneLinerBtn) + 1, Y = Pos.AnchorEnd(1) };
        snippetsPane.Add(hostSnippetView, copyHostConfigBtn, copyOneLinerBtn, copyVsCodeBtn);

        hostSectionView.Add(hostLocalSshSummaryLabel, machinePane, snippetsPane);

        Add(clientSectionView, hostSectionView);

        // Wire section switch
        sectionSelector.ValueChanged += (_, e) =>
        {
            bool showClient = (e.NewValue ?? 0) == 0;
            clientSectionView.Visible = showClient;
            hostSectionView.Visible = !showClient;
        };

        // Wire Client section events
        entriesList.ValueChanged += (_, e) =>
        {
            if (suppressConfigEvents) return;
            int idx = e.NewValue ?? -1;
            configVm.SelectedEntry = idx >= 0 && idx < configVm.Entries.Count ? configVm.Entries[idx] : null;
        };
        candidatesList.ValueChanged += (_, e) =>
        {
            if (suppressConfigEvents) return;
            int idx = e.NewValue ?? -1;
            if (idx >= 0 && idx < configVm.TunnelCandidates.Count)
            {
                configVm.SelectedTunnelCandidateIndex = idx;
            }
        };

        aliasField.TextChanged += (_, _) => { if (!suppressConfigEvents) configVm.HostAlias = aliasField.Text ?? string.Empty; };
        hostNameField.TextChanged += (_, _) => { if (!suppressConfigEvents) configVm.HostName = hostNameField.Text ?? string.Empty; };
        userField.TextChanged += (_, _) => { if (!suppressConfigEvents) configVm.UserName = userField.Text ?? string.Empty; };
        portField.TextChanged += (_, _) =>
        {
            if (!suppressConfigEvents && ushort.TryParse(portField.Text?.Trim(), out ushort p))
            {
                configVm.PortNumber = p;
            }
        };
        identityField.TextChanged += (_, _) => { if (!suppressConfigEvents) configVm.IdentityFile = identityField.Text ?? string.Empty; };
        tokensCheck.ValueChanged += (_, _) => { if (!suppressConfigEvents) configVm.UseOpenSshTokens = tokensCheck.Value == CheckState.Checked; };

        newEntryBtn.Accepting += (_, e) => { e.Handled = true; configVm.NewEntryCommand.Execute(null); };
        removeEntryBtn.Accepting += (_, e) => { e.Handled = true; _ = configVm.RemoveSelectedEntryCommand.ExecuteAsync(null); };
        saveEntryBtn.Accepting += (_, e) => { e.Handled = true; _ = configVm.SaveEntryCommand.ExecuteAsync(null); };
        openSshBtn.Accepting += (_, e) => { e.Handled = true; configVm.OpenSshTerminalCommand.Execute(null); };
        copySshBtn.Accepting += (_, e) => { e.Handled = true; configVm.CopySshCommandCommand.Execute(null); };
        copySnippetBtn.Accepting += (_, e) => { e.Handled = true; configVm.CopySnippetCommand.Execute(null); };

        // Wire Host section events
        newTunnelNameField.TextChanged += (_, _) => { if (!suppressHostEvents) hostVm.NewTunnelName = newTunnelNameField.Text ?? string.Empty; };
        clientUserField.TextChanged += (_, _) => { if (!suppressHostEvents) hostVm.ClientUserName = clientUserField.Text ?? string.Empty; };
        autoHostCheck.ValueChanged += (_, _) => { if (!suppressHostEvents) hostVm.AutoHostOnStartup = autoHostCheck.Value == CheckState.Checked; };
        machineTunnelList.ValueChanged += (_, e) =>
        {
            if (!suppressHostEvents && e.NewValue is int idx && idx >= 0 && idx < hostVm.AvailableTunnels.Count)
            {
                hostVm.SelectedMachineTunnelIndex = idx;
            }
        };

        createMachineBtn.Accepting += (_, e) => { e.Handled = true; _ = hostVm.CreateMachineTunnelCommand.ExecuteAsync(null); };
        toggleHostingBtn.Accepting += (_, e) => { e.Handled = true; _ = hostVm.ToggleHostingCommand.ExecuteAsync(null); };
        manageAclBtn.Accepting += (_, e) => { e.Handled = true; hostVm.ManageAccessControlCommand.Execute(null); };
        removeAnonBtn.Accepting += (_, e) => { e.Handled = true; _ = hostVm.RemoveAnonymousAccessCommand.ExecuteAsync(null); };
        startUserSshdBtn.Accepting += (_, e) => { e.Handled = true; _ = hostVm.StartUserModeSshdCommand.ExecuteAsync(null); };
        stopUserSshdBtn.Accepting += (_, e) => { e.Handled = true; _ = hostVm.StopUserModeSshdCommand.ExecuteAsync(null); };

        copyHostConfigBtn.Accepting += (_, e) => { e.Handled = true; hostVm.CopyDtsshConfigCommand.Execute(null); };
        copyOneLinerBtn.Accepting += (_, e) => { e.Handled = true; hostVm.CopyDtsshOneLinerCommand.Execute(null); };
        copyVsCodeBtn.Accepting += (_, e) => { e.Handled = true; hostVm.CopyVsCodeRemoteCommand.Execute(null); };

        // Subscribe ViewModels
        configVm.PropertyChanged += OnConfigVmChanged;
        configVm.Entries.CollectionChanged += OnConfigCollectionsChanged;
        configVm.TunnelCandidates.CollectionChanged += OnConfigCollectionsChanged;

        hostVm.PropertyChanged += OnHostVmChanged;
        hostVm.AvailableTunnels.CollectionChanged += OnHostTunnelsChanged;

        SyncConfigAll();
        SyncHostAll();
    }

    public string Tag => "ssh";
    public string TabTitle => "F3 SSH";
    public View RootView => this;

    public async Task ActivateAsync(object? parameter = null)
    {
        await configVm.OnNavigatedToAsync(parameter);
        await hostVm.ActivateAsync();
        appContext.Invoke(() =>
        {
            SyncConfigAll();
            SyncHostAll();
        });
    }

    public void Deactivate()
    {
        configVm.OnNavigatedFrom();
        hostVm.Deactivate();
    }

    public async Task RefreshAsync()
    {
        await configVm.RefreshCommand.ExecuteAsync(null);
        await hostVm.RefreshTunnelsCommand.ExecuteAsync(null);
    }

    private void OnConfigVmChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncConfigProperties);

    private void OnConfigCollectionsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncConfigLists);

    private void OnHostVmChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncHostProperties);

    private void OnHostTunnelsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncHostLists);

    private void SyncConfigAll()
    {
        SyncConfigLists();
        SyncConfigProperties();
    }

    private void SyncConfigLists()
    {
        suppressConfigEvents = true;
        try
        {
            entryLabels.Clear();
            int selectedIdx = -1;
            for (int i = 0; i < configVm.Entries.Count; i++)
            {
                SshHostEntryItemViewModel item = configVm.Entries[i];
                entryLabels.Add($"[{item.BadgeText}] {item.HostAlias} ({item.Subtitle})");
                if (ReferenceEquals(item, configVm.SelectedEntry))
                {
                    selectedIdx = i;
                }
            }

            if (selectedIdx >= 0)
            {
                entriesList.SelectedItem = selectedIdx;
            }

            candidateLabels.Clear();
            foreach (SshTunnelCandidate c in configVm.TunnelCandidates)
            {
                candidateLabels.Add(c.DisplayLabel);
            }
        }
        finally
        {
            suppressConfigEvents = false;
        }
    }

    private void SyncConfigProperties()
    {
        suppressConfigEvents = true;
        try
        {
            dtsshStatusLabel.Text = $"{configVm.DtsshStatusText}  ({configVm.ConfigFilePath})";
            if (!string.Equals(aliasField.Text, configVm.HostAlias, StringComparison.Ordinal))
                aliasField.Text = configVm.HostAlias;
            if (!string.Equals(hostNameField.Text, configVm.HostName, StringComparison.Ordinal))
                hostNameField.Text = configVm.HostName;
            if (!string.Equals(userField.Text, configVm.UserName, StringComparison.Ordinal))
                userField.Text = configVm.UserName;
            string portStr = ((int)configVm.PortNumber).ToString();
            if (!string.Equals(portField.Text, portStr, StringComparison.Ordinal))
                portField.Text = portStr;
            if (!string.Equals(identityField.Text, configVm.IdentityFile, StringComparison.Ordinal))
                identityField.Text = configVm.IdentityFile;

            tokensCheck.Value = configVm.UseOpenSshTokens ? CheckState.Checked : CheckState.UnChecked;
            validationLabel.Text = configVm.HasValidationError ? $"! {configVm.ValidationMessage}" : string.Empty;
            previewView.SetText(configVm.PreviewSnippet);
            removeEntryBtn.Enabled = configVm.CanRemoveSelected;
        }
        finally
        {
            suppressConfigEvents = false;
        }
    }

    private void SyncHostAll()
    {
        SyncHostLists();
        SyncHostProperties();
    }

    private void SyncHostLists()
    {
        suppressHostEvents = true;
        try
        {
            machineTunnelLabels.Clear();
            foreach (MachineTunnelOption opt in hostVm.AvailableTunnels)
            {
                machineTunnelLabels.Add(opt.DisplayLabel);
            }

            if (hostVm.SelectedMachineTunnelIndex >= 0 && hostVm.SelectedMachineTunnelIndex < machineTunnelLabels.Count)
            {
                machineTunnelList.SelectedItem = hostVm.SelectedMachineTunnelIndex;
            }
        }
        finally
        {
            suppressHostEvents = false;
        }
    }

    private void SyncHostProperties()
    {
        suppressHostEvents = true;
        try
        {
            hostLocalSshSummaryLabel.Text = hostVm.IsLocalSshManagementSupported
                ? $"{hostVm.SystemSshdSummaryText} | User-mode: {hostVm.UserModeSshdStatusText}"
                : hostVm.SystemSshdSummaryText;

            accessWarningLabel.Text = hostVm.HasAccessControlWarning
                ? $"! {hostVm.AccessControlWarningTitle}"
                : string.Empty;
            hostingStatusLabel.Text = $"Status: {hostVm.HostingStatusText} (port {hostVm.ActiveSshPort})";
            toggleHostingBtn.Text = hostVm.HostActionButtonText;
            toggleHostingBtn.Enabled = hostVm.ToggleHostingCommand.CanExecute(null);
            removeAnonBtn.Visible = hostVm.IsSelectedTunnelBlockedForSsh && hostVm.CanRemoveTunnelAnonymousRule;
            removeAnonBtn.Enabled = hostVm.RemoveAnonymousAccessCommand.CanExecute(null);
            autoHostCheck.Enabled = hostVm.CanEnableAutoHost;
            autoHostCheck.Value = hostVm.AutoHostOnStartup ? CheckState.Checked : CheckState.UnChecked;

            string fingerprintSection = $"""
                # Host Key Fingerprint (verify on first connect)
                {hostVm.HostKeyFingerprintsText}
                """;

            hostSnippetView.SetText(string.IsNullOrWhiteSpace(hostVm.DtsshConfigSnippet)
                ? $"{fingerprintSection}\n\nSelect or create a machine tunnel to generate client SSH snippets."
                : $"""
                  {fingerprintSection}

                  # ~/.ssh/config
                  {hostVm.DtsshConfigSnippet}

                  # One-liner
                  {hostVm.DtsshOneLiner}

                  # VS Code Remote-SSH
                  {hostVm.VsCodeRemoteSnippet}

                  # devtunnel CLI
                  {hostVm.DevTunnelCliSnippet}
                  """);
        }
        finally
        {
            suppressHostEvents = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            configVm.PropertyChanged -= OnConfigVmChanged;
            configVm.Entries.CollectionChanged -= OnConfigCollectionsChanged;
            configVm.TunnelCandidates.CollectionChanged -= OnConfigCollectionsChanged;
            hostVm.PropertyChanged -= OnHostVmChanged;
            hostVm.AvailableTunnels.CollectionChanged -= OnHostTunnelsChanged;
        }

        base.Dispose(disposing);
    }
}
