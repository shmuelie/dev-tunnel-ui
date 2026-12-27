using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class TunnelsTabView : View, ITuiTabView
{
    private readonly TunnelsViewModel viewModel;
    private readonly TuiAppContext appContext;

    private readonly TextField searchField;
    private readonly OptionSelector scopeSelector;
    private readonly ListView tunnelList;
    private readonly Label emptyLabel;
    private readonly Button signInCtaButton;

    private readonly Label detailTitleLabel;
    private readonly Label detailMetaLabel;
    private readonly Label detailDescLabel;
    private readonly Button hostBtn;
    private readonly Button connectBtn;
    private readonly Button pinBtn;
    private readonly Button autoHostBtn;
    private readonly Button mintTokenBtn;
    private readonly Button copyCliBtn;
    private readonly Button deleteBtn;

    private readonly ListView portsList;
    private readonly Button addPortBtn;
    private readonly Button editPortBtn;
    private readonly Button removePortBtn;
    private readonly Button copyUrlBtn;
    private readonly Button openUrlBtn;
    private readonly Button sshPortBtn;
    private readonly Button saveSshPortBtn;

    private readonly ListView rulesList;
    private readonly Button addRuleBtn;
    private readonly Button removeRuleBtn;

    private readonly ObservableCollection<string> tunnelLabels = [];
    private readonly ObservableCollection<string> portLabels = [];
    private readonly ObservableCollection<string> ruleLabels = [];

    private bool suppressSearchEvent;
    private bool suppressScopeEvent;
    private bool suppressTunnelSelection;

    public TunnelsTabView(TunnelsViewModel viewModel, TuiAppContext appContext)
    {
        this.viewModel = viewModel;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        // Top toolbar
        Label searchLabel = new() { Text = "Search:", X = 0, Y = 0 };
        searchField = new() { X = Pos.Right(searchLabel) + 1, Y = 0, Width = 24, Text = string.Empty };
        scopeSelector = new()
        {
            X = Pos.Right(searchField) + 2,
            Y = 0,
            Orientation = Orientation.Horizontal,
            Labels = ["Owned", "All"],
            Value = 0,
        };
        Button createBtn = new() { Text = "Create", X = Pos.Right(scopeSelector) + 2, Y = 0 };
        Button refreshBtn = new() { Text = "Refresh", X = Pos.Right(createBtn) + 1, Y = 0 };

        // Left pane: Tunnel list
        FrameView leftPane = new()
        {
            Title = "Tunnels",
            X = 0,
            Y = 2,
            Width = Dim.Percent(36),
            Height = Dim.Fill(),
        };

        tunnelList = new()
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        tunnelList.SetSource(tunnelLabels);

        emptyLabel = new()
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(1),
            Height = 3,
            Text = viewModel.EmptyListText,
            Visible = viewModel.IsEmptyList,
        };
        signInCtaButton = new()
        {
            Text = "Open Account to Sign In",
            X = 1,
            Y = 5,
            Visible = viewModel.IsSignedOut,
        };
        leftPane.Add(tunnelList, emptyLabel, signInCtaButton);

        // Right pane: Detail + Ports + ACLs
        FrameView rightPane = new()
        {
            Title = "Tunnel Details",
            X = Pos.Right(leftPane),
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        detailTitleLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1), Text = "Select a tunnel to inspect." };
        detailMetaLabel = new() { X = 1, Y = 1, Width = Dim.Fill(1), Text = string.Empty };
        detailDescLabel = new() { X = 1, Y = 2, Width = Dim.Fill(1), Text = string.Empty };

        hostBtn = new() { Text = "Start Hosting", X = 1, Y = 4 };
        connectBtn = new() { Text = "Connect", X = Pos.Right(hostBtn) + 1, Y = 4 };
        pinBtn = new() { Text = "Pin", X = Pos.Right(connectBtn) + 1, Y = 4 };
        autoHostBtn = new() { Text = "Auto-host", X = Pos.Right(pinBtn) + 1, Y = 4 };

        mintTokenBtn = new() { Text = "Mint Token", X = 1, Y = 5 };
        copyCliBtn = new() { Text = "Copy CLI", X = Pos.Right(mintTokenBtn) + 1, Y = 5 };
        deleteBtn = new() { Text = "Delete", X = Pos.Right(copyCliBtn) + 1, Y = 5 };

        // Ports sub-frame
        FrameView portsFrame = new()
        {
            Title = "Forwarded Ports",
            X = 0,
            Y = 7,
            Width = Dim.Fill(),
            Height = Dim.Percent(48),
        };
        portsList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        portsList.SetSource(portLabels);

        addPortBtn = new() { Text = "+Port", X = 0, Y = Pos.AnchorEnd(1) };
        editPortBtn = new() { Text = "Edit", X = Pos.Right(addPortBtn) + 1, Y = Pos.AnchorEnd(1) };
        removePortBtn = new() { Text = "Remove", X = Pos.Right(editPortBtn) + 1, Y = Pos.AnchorEnd(1) };
        copyUrlBtn = new() { Text = "Copy URL", X = Pos.Right(removePortBtn) + 1, Y = Pos.AnchorEnd(1) };
        openUrlBtn = new() { Text = "Open", X = Pos.Right(copyUrlBtn) + 1, Y = Pos.AnchorEnd(1) };
        sshPortBtn = new() { Text = "SSH", X = Pos.Right(openUrlBtn) + 1, Y = Pos.AnchorEnd(1) };
        saveSshPortBtn = new() { Text = "SSH Cfg", X = Pos.Right(sshPortBtn) + 1, Y = Pos.AnchorEnd(1) };
        portsFrame.Add(portsList, addPortBtn, editPortBtn, removePortBtn, copyUrlBtn, openUrlBtn, sshPortBtn, saveSshPortBtn);

        // Access Control sub-frame
        FrameView rulesFrame = new()
        {
            Title = "Access Control Rules",
            X = 0,
            Y = Pos.Bottom(portsFrame),
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        rulesList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        rulesList.SetSource(ruleLabels);

        addRuleBtn = new() { Text = "+Rule", X = 0, Y = Pos.AnchorEnd(1) };
        removeRuleBtn = new() { Text = "Remove Rule", X = Pos.Right(addRuleBtn) + 1, Y = Pos.AnchorEnd(1) };
        rulesFrame.Add(rulesList, addRuleBtn, removeRuleBtn);

        rightPane.Add(
            detailTitleLabel, detailMetaLabel, detailDescLabel,
            hostBtn, connectBtn, pinBtn, autoHostBtn,
            mintTokenBtn, copyCliBtn, deleteBtn,
            portsFrame, rulesFrame);

        Add(searchLabel, searchField, scopeSelector, createBtn, refreshBtn, leftPane, rightPane);

        // Wire UI events
        searchField.TextChanged += (_, _) =>
        {
            if (!suppressSearchEvent)
            {
                viewModel.SearchQuery = searchField.Text ?? string.Empty;
            }
        };
        scopeSelector.ValueChanged += (_, e) =>
        {
            if (!suppressScopeEvent && e.NewValue is int idx)
            {
                viewModel.OwnedOnly = idx == 0;
            }
        };
        tunnelList.ValueChanged += (_, e) =>
        {
            if (suppressTunnelSelection)
            {
                return;
            }

            int idx = e.NewValue ?? -1;
            viewModel.SelectedTunnel = idx >= 0 && idx < viewModel.FilteredTunnels.Count
                ? viewModel.FilteredTunnels[idx]
                : null;
        };

        createBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.CreateTunnelCommand.ExecuteAsync(null); };
        refreshBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.RefreshCommand.ExecuteAsync(null); };
        signInCtaButton.Accepting += (_, e) => { e.Handled = true; viewModel.OpenAccountCommand.Execute(null); };

        hostBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.ToggleHostCommand.ExecuteAsync(null); };
        connectBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.ConnectSelectedCommand.ExecuteAsync(null); };
        pinBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.TogglePinCommand.ExecuteAsync(null); };
        autoHostBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.ToggleAutoHostCommand.ExecuteAsync(null); };
        mintTokenBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.MintTokenCommand.ExecuteAsync(null); };
        copyCliBtn.Accepting += (_, e) => { e.Handled = true; viewModel.CopyCliCommand.Execute(null); };
        deleteBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.DeleteTunnelCommand.ExecuteAsync(null); };

        addPortBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.AddPortCommand.ExecuteAsync(null); };
        editPortBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { } port)
            {
                _ = port.EditCommand.ExecuteAsync(null);
            }
        };
        removePortBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { } port)
            {
                _ = port.RemoveCommand.ExecuteAsync(null);
            }
        };
        copyUrlBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { } port)
            {
                if (port.HasPublicUri)
                {
                    port.CopyUrlCommand.Execute(null);
                }
                else if (port.HasDtsshActions)
                {
                    port.CopyDtsshCommandCommand.Execute(null);
                }
            }
        };
        openUrlBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { HasPublicUri: true } port)
            {
                port.OpenUrlCommand.Execute(null);
            }
        };
        sshPortBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { HasDtsshActions: true } port)
            {
                if (port.CanLaunchDtsshTerminal)
                {
                    port.OpenDtsshTerminalCommand.Execute(null);
                }
                else
                {
                    port.CopyDtsshCommandCommand.Execute(null);
                }
            }
        };
        saveSshPortBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { HasDtsshActions: true } port)
            {
                _ = port.SaveDtsshConfigCommand.ExecuteAsync(null);
            }
        };

        addRuleBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.AddRuleCommand.ExecuteAsync(null); };
        removeRuleBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedRule() is { CanRemove: true } rule)
            {
                _ = rule.RemoveCommand.ExecuteAsync(null);
            }
        };

        portsList.ValueChanged += (_, _) => UpdatePortActionButtons();
        rulesList.ValueChanged += (_, _) => UpdateRuleActionButtons();

        // Bind ViewModel notifications
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.FilteredTunnels.CollectionChanged += OnTunnelsChanged;
        viewModel.Ports.CollectionChanged += OnPortsChanged;
        viewModel.AccessRules.CollectionChanged += OnRulesChanged;

        SyncAll();
    }

    public string Tag => "tunnels";
    public string TabTitle => "F1 Tunnels";
    public View RootView => this;

    public async Task ActivateAsync(object? parameter = null)
    {
        await viewModel.OnNavigatedToAsync(parameter);
        appContext.Invoke(SyncAll);
    }

    public void Deactivate() => viewModel.OnNavigatedFrom();

    public Task RefreshAsync() => viewModel.RefreshCommand.ExecuteAsync(null);

    private PortItemViewModel? GetSelectedPort()
    {
        int idx = portsList.SelectedItem ?? -1;
        return idx >= 0 && idx < viewModel.Ports.Count ? viewModel.Ports[idx] : null;
    }

    private AccessRuleItemViewModel? GetSelectedRule()
    {
        int idx = rulesList.SelectedItem ?? -1;
        return idx >= 0 && idx < viewModel.AccessRules.Count ? viewModel.AccessRules[idx] : null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncProperties);

    private void OnTunnelsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncTunnelList);

    private void OnPortsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncPortsList);

    private void OnRulesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncRulesList);

    private void SyncAll()
    {
        SyncTunnelList();
        SyncPortsList();
        SyncRulesList();
        SyncProperties();
    }

    private void SyncTunnelList()
    {
        suppressTunnelSelection = true;
        try
        {
            tunnelLabels.Clear();
            int selectedIdx = -1;
            for (int i = 0; i < viewModel.FilteredTunnels.Count; i++)
            {
                TunnelItemViewModel item = viewModel.FilteredTunnels[i];
                string badge = string.IsNullOrWhiteSpace(item.LiveBadge) ? string.Empty : $" [{item.LiveBadge}]";
                tunnelLabels.Add($"{item.Title}{badge} — {item.StatsLine}");
                if (ReferenceEquals(item, viewModel.SelectedTunnel))
                {
                    selectedIdx = i;
                }
            }

            tunnelList.SelectedItem = selectedIdx >= 0 ? selectedIdx : (tunnelLabels.Count > 0 ? 0 : null);
            tunnelList.Visible = tunnelLabels.Count > 0;
        }
        finally
        {
            suppressTunnelSelection = false;
        }
    }

    private void SyncPortsList()
    {
        portLabels.Clear();
        foreach (PortItemViewModel p in viewModel.Ports)
        {
            string uri = p.HasPublicUri ? $" -> {p.PublicUri}" : string.Empty;
            portLabels.Add($"{p.HeaderText}{uri}");
        }

        if (portLabels.Count > 0 && (portsList.SelectedItem is null || portsList.SelectedItem >= portLabels.Count))
        {
            portsList.SelectedItem = 0;
        }

        UpdatePortActionButtons();
    }

    private void SyncRulesList()
    {
        ruleLabels.Clear();
        foreach (AccessRuleItemViewModel r in viewModel.AccessRules)
        {
            ruleLabels.Add($"{r.Headline} ({r.ScopesLine})");
        }

        if (ruleLabels.Count > 0 && (rulesList.SelectedItem is null || rulesList.SelectedItem >= ruleLabels.Count))
        {
            rulesList.SelectedItem = 0;
        }

        UpdateRuleActionButtons();
    }

    private void SyncProperties()
    {
        suppressSearchEvent = true;
        if (!string.Equals(searchField.Text, viewModel.SearchQuery, StringComparison.Ordinal))
        {
            searchField.Text = viewModel.SearchQuery;
        }
        suppressSearchEvent = false;

        suppressScopeEvent = true;
        scopeSelector.Value = viewModel.OwnedOnly ? 0 : 1;
        suppressScopeEvent = false;

        emptyLabel.Text = viewModel.EmptyListText;
        emptyLabel.Visible = viewModel.IsEmptyList;
        signInCtaButton.Visible = viewModel.IsSignedOut;

        bool hasSel = viewModel.HasSelection;
        detailTitleLabel.Text = hasSel ? viewModel.DetailTitle : "Select a tunnel to inspect.";
        detailMetaLabel.Text = hasSel ? $"{viewModel.DetailMeta} | {viewModel.DetailConnectionsText}" : string.Empty;
        detailDescLabel.Text = hasSel
            ? $"{viewModel.DetailDescription}  Labels: {viewModel.DetailLabelsText}  Expires: {viewModel.DetailExpiresText}".Trim()
            : string.Empty;

        hostBtn.Text = viewModel.HostButtonText;
        pinBtn.Text = viewModel.PinButtonText;
        autoHostBtn.Text = viewModel.AutoHostButtonText;

        hostBtn.Enabled = hasSel;
        connectBtn.Enabled = hasSel;
        pinBtn.Enabled = hasSel;
        autoHostBtn.Enabled = hasSel;
        mintTokenBtn.Enabled = hasSel;
        copyCliBtn.Enabled = hasSel;
        deleteBtn.Enabled = hasSel;
        addPortBtn.Enabled = hasSel;
        addRuleBtn.Enabled = hasSel;

        UpdatePortActionButtons();
        UpdateRuleActionButtons();
    }

    private void UpdatePortActionButtons()
    {
        PortItemViewModel? port = GetSelectedPort();
        bool hasPort = port is not null;
        editPortBtn.Enabled = hasPort;
        removePortBtn.Enabled = hasPort;
        copyUrlBtn.Enabled = port is { HasPublicUri: true } or { HasDtsshActions: true };
        openUrlBtn.Enabled = port is { HasPublicUri: true };
        sshPortBtn.Enabled = port is { HasDtsshActions: true };
        saveSshPortBtn.Enabled = port is { HasDtsshActions: true };
    }

    private void UpdateRuleActionButtons()
    {
        AccessRuleItemViewModel? rule = GetSelectedRule();
        removeRuleBtn.Enabled = rule is { CanRemove: true };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.FilteredTunnels.CollectionChanged -= OnTunnelsChanged;
            viewModel.Ports.CollectionChanged -= OnPortsChanged;
            viewModel.AccessRules.CollectionChanged -= OnRulesChanged;
        }

        base.Dispose(disposing);
    }
}
