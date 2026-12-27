using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class SessionsTabView : View, ITuiTabView
{
    private readonly SessionsViewModel viewModel;
    private readonly TuiAppContext appContext;

    private readonly Label summaryLabel;
    private readonly Button stopAllBtn;
    private readonly ListView sessionsList;
    private readonly Label emptyLabel;

    private readonly Label detailHeaderLabel;
    private readonly Label detailMetaLabel;
    private readonly Label detailErrorLabel;
    private readonly Button refreshPortsBtn;
    private readonly Button stopSessionBtn;

    private readonly ListView portsList;
    private readonly Button copyEndpointBtn;
    private readonly Button openEndpointBtn;
    private readonly ReadOnlyLinesView eventsView;

    private readonly ObservableCollection<string> sessionLabels = [];
    private readonly ObservableCollection<string> portLabels = [];

    public SessionsTabView(SessionsViewModel viewModel, TuiAppContext appContext)
    {
        this.viewModel = viewModel;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        summaryLabel = new() { X = 0, Y = 0, Width = Dim.Fill(38), Text = "0 hosts · 0 clients · 0 ports" };
        Button quickHostBtn = new() { Text = "Quick Host", X = Pos.AnchorEnd(36), Y = 0 };
        Button connectBtn = new() { Text = "Connect", X = Pos.Right(quickHostBtn) + 1, Y = 0 };
        stopAllBtn = new() { Text = "Stop All", X = Pos.Right(connectBtn) + 1, Y = 0 };

        FrameView leftPane = new()
        {
            Title = "Active Sessions",
            X = 0,
            Y = 2,
            Width = Dim.Percent(40),
            Height = Dim.Fill(),
        };
        sessionsList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        sessionsList.SetSource(sessionLabels);
        emptyLabel = new()
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(1),
            Height = 3,
            Text = "No active sessions.\nUse Quick Host, Connect, or Host from Tunnels.",
        };
        leftPane.Add(sessionsList, emptyLabel);

        FrameView rightPane = new()
        {
            Title = "Session Details",
            X = Pos.Right(leftPane),
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        detailHeaderLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1), Text = "Select a session." };
        detailMetaLabel = new() { X = 1, Y = 1, Width = Dim.Fill(1), Text = string.Empty };
        detailErrorLabel = new() { X = 1, Y = 2, Width = Dim.Fill(1), Text = string.Empty };

        refreshPortsBtn = new() { Text = "Refresh Ports", X = 1, Y = 4 };
        stopSessionBtn = new() { Text = "Stop Session", X = Pos.Right(refreshPortsBtn) + 1, Y = 4 };

        FrameView portsFrame = new()
        {
            Title = "Forwarded Ports",
            X = 0,
            Y = 6,
            Width = Dim.Fill(),
            Height = Dim.Percent(48),
        };
        portsList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        portsList.SetSource(portLabels);
        copyEndpointBtn = new() { Text = "Copy Endpoint", X = 0, Y = Pos.AnchorEnd(1) };
        openEndpointBtn = new() { Text = "Open URL", X = Pos.Right(copyEndpointBtn) + 1, Y = Pos.AnchorEnd(1) };
        portsFrame.Add(portsList, copyEndpointBtn, openEndpointBtn);

        FrameView eventsFrame = new()
        {
            Title = "Recent Events",
            X = 0,
            Y = Pos.Bottom(portsFrame),
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        eventsView = new()
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        eventsFrame.Add(eventsView);

        rightPane.Add(detailHeaderLabel, detailMetaLabel, detailErrorLabel, refreshPortsBtn, stopSessionBtn, portsFrame, eventsFrame);
        Add(summaryLabel, quickHostBtn, connectBtn, stopAllBtn, leftPane, rightPane);

        quickHostBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.QuickHostCommand.ExecuteAsync(null); };
        connectBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.ConnectCommand.ExecuteAsync(null); };
        stopAllBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.StopAllCommand.ExecuteAsync(null); };

        refreshPortsBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedSession() is { IsHost: true } s)
            {
                _ = s.RefreshPortsCommand.ExecuteAsync(null);
            }
        };
        stopSessionBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedSession() is { } s)
            {
                _ = s.StopCommand.ExecuteAsync(null);
            }
        };
        copyEndpointBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { } p)
            {
                p.CopyCommand.Execute(null);
            }
        };
        openEndpointBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPort() is { CanOpenInBrowser: true } p)
            {
                p.OpenCommand.Execute(null);
            }
        };

        sessionsList.ValueChanged += (_, _) => SyncSelectedSession();
        portsList.ValueChanged += (_, _) => UpdatePortButtons();

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.Sessions.CollectionChanged += OnSessionsChanged;

        SyncAll();
    }

    public string Tag => "sessions";
    public string TabTitle => "F2 Sessions";
    public View RootView => this;

    public Task ActivateAsync(object? parameter = null)
    {
        viewModel.Activate();
        appContext.Invoke(SyncAll);
        return Task.CompletedTask;
    }

    public void Deactivate() => viewModel.Deactivate();

    public Task RefreshAsync()
    {
        viewModel.Activate();
        appContext.Invoke(SyncAll);
        return Task.CompletedTask;
    }

    private SessionItemViewModel? GetSelectedSession()
    {
        int idx = sessionsList.SelectedItem ?? -1;
        return idx >= 0 && idx < viewModel.Sessions.Count ? viewModel.Sessions[idx] : null;
    }

    private ForwardedPortItemViewModel? GetSelectedPort()
    {
        SessionItemViewModel? session = GetSelectedSession();
        int idx = portsList.SelectedItem ?? -1;
        return session is not null && idx >= 0 && idx < session.ForwardedPorts.Count
            ? session.ForwardedPorts[idx]
            : null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncSummary);

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncAll);

    private void SyncAll()
    {
        SyncSummary();
        int prevIndex = sessionsList.SelectedItem ?? 0;

        sessionLabels.Clear();
        foreach (SessionItemViewModel s in viewModel.Sessions)
        {
            string errFlag = s.HasError ? " [!]" : string.Empty;
            sessionLabels.Add($"{s.Header}{errFlag}");
        }

        emptyLabel.Visible = sessionLabels.Count == 0;
        sessionsList.Visible = sessionLabels.Count > 0;
        if (sessionLabels.Count > 0)
        {
            sessionsList.SelectedItem = Math.Clamp(prevIndex, 0, sessionLabels.Count - 1);
        }

        SyncSelectedSession();
    }

    private void SyncSummary()
    {
        summaryLabel.Text = $"Hosts: {viewModel.ActiveHostCount}  ·  Clients: {viewModel.ActiveClientCount}  ·  Forwarded Ports: {viewModel.TotalForwardedPortCount}";
        stopAllBtn.Enabled = viewModel.HasSessions;
    }

    private void SyncSelectedSession()
    {
        SessionItemViewModel? session = GetSelectedSession();
        bool hasSession = session is not null;

        detailHeaderLabel.Text = hasSession ? session!.Header : "No session selected.";
        detailMetaLabel.Text = hasSession ? session!.MetaLine : string.Empty;
        detailErrorLabel.Text = hasSession && session!.HasError ? $"Error: {session.ErrorMessage}" : string.Empty;
        refreshPortsBtn.Enabled = session is { IsHost: true };
        stopSessionBtn.Enabled = hasSession;
        stopSessionBtn.Text = hasSession ? session!.StopButtonText : "Stop Session";

        portLabels.Clear();
        if (session is not null)
        {
            foreach (ForwardedPortItemViewModel p in session.ForwardedPorts)
            {
                portLabels.Add(p.Label);
            }

            if (portLabels.Count > 0)
            {
                portsList.SelectedItem = 0;
            }
        }

        eventsView.SetText(session?.RecentEventsText);
        UpdatePortButtons();
    }

    private void UpdatePortButtons()
    {
        ForwardedPortItemViewModel? p = GetSelectedPort();
        copyEndpointBtn.Enabled = p is not null;
        openEndpointBtn.Enabled = p is { CanOpenInBrowser: true };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.Sessions.CollectionChanged -= OnSessionsChanged;
        }

        base.Dispose(disposing);
    }
}
