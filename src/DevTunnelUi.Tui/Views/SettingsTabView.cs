using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class SettingsTabView : View, ITuiTabView
{
    private readonly SettingsViewModel viewModel;
    private readonly TuiAppContext appContext;

    private readonly CheckBox autoReconnectCheck;
    private readonly OptionSelector protocolSelector;
    private readonly CheckBox shareCliCacheCheck;
    private readonly CheckBox allowPlaintextCacheCheck;
    private readonly Label tokenCacheNoticeLabel;

    private readonly TextField dtsshPathField;
    private readonly TextField dtsshTimeoutField;
    private readonly Label dtsshStatusLabel;

    private readonly ListView pinnedList;
    private readonly Button togglePinnedAutoHostBtn;
    private readonly Button unpinBtn;
    private readonly Label settingsPathLabel;
    private readonly Label aboutLabel;

    private readonly ObservableCollection<string> pinnedLabels = [];
    private bool suppressEvents;

    public SettingsTabView(SettingsViewModel viewModel, TuiAppContext appContext)
    {
        this.viewModel = viewModel;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        FrameView generalFrame = new()
        {
            Title = "General & Authentication",
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = 10,
        };

        autoReconnectCheck = new() { Text = "Auto-reconnect dropped tunnel sessions", X = 1, Y = 0 };
        Label protoLabel = new() { Text = "Default protocol:", X = 1, Y = 2 };
        protocolSelector = new()
        {
            X = 19,
            Y = 2,
            Orientation = Orientation.Horizontal,
            Labels = [.. viewModel.ProtocolChoices],
            Value = 0,
        };
        shareCliCacheCheck = new() { Text = "Share token cache directory with devtunnel CLI", X = 1, Y = 4 };
        allowPlaintextCacheCheck = new() { Text = "Allow 0600 plaintext token file fallback when OS keyring is unavailable", X = 1, Y = 5 };
        tokenCacheNoticeLabel = new() { X = 1, Y = 6, Width = Dim.Fill(1), Text = string.Empty };

        generalFrame.Add(autoReconnectCheck, protoLabel, protocolSelector, shareCliCacheCheck, allowPlaintextCacheCheck, tokenCacheNoticeLabel);

        FrameView sshFrame = new()
        {
            Title = "SSH ProxyCommand (dtssh)",
            X = 0,
            Y = Pos.Bottom(generalFrame),
            Width = Dim.Fill(),
            Height = 6,
        };
        Label pathLbl = new() { Text = "Custom Path:", X = 1, Y = 0 };
        dtsshPathField = new() { X = 15, Y = 0, Width = Dim.Fill(2), Text = string.Empty };
        Label timeoutLbl = new() { Text = "Timeout (s):", X = 1, Y = 1 };
        dtsshTimeoutField = new() { X = 15, Y = 1, Width = 12, Text = string.Empty };
        Button saveDtsshBtn = new() { Text = "Save SSH Settings", X = 29, Y = 1 };
        Button detectDtsshBtn = new() { Text = "Re-detect", X = Pos.Right(saveDtsshBtn) + 1, Y = 1 };
        dtsshStatusLabel = new() { X = 1, Y = 2, Width = Dim.Fill(1), Text = string.Empty };
        sshFrame.Add(pathLbl, dtsshPathField, timeoutLbl, dtsshTimeoutField, saveDtsshBtn, detectDtsshBtn, dtsshStatusLabel);

        FrameView pinnedFrame = new()
        {
            Title = "Pinned Tunnels",
            X = 0,
            Y = Pos.Bottom(sshFrame),
            Width = Dim.Percent(55),
            Height = Dim.Fill(),
        };
        pinnedList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2) };
        pinnedList.SetSource(pinnedLabels);
        togglePinnedAutoHostBtn = new() { Text = "Toggle Auto-host", X = 0, Y = Pos.AnchorEnd(1) };
        unpinBtn = new() { Text = "Unpin", X = Pos.Right(togglePinnedAutoHostBtn) + 1, Y = Pos.AnchorEnd(1) };
        pinnedFrame.Add(pinnedList, togglePinnedAutoHostBtn, unpinBtn);

        FrameView aboutFrame = new()
        {
            Title = "About",
            X = Pos.Right(pinnedFrame),
            Y = Pos.Bottom(sshFrame),
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };
        aboutLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1), Height = 3 };
        settingsPathLabel = new() { X = 1, Y = 3, Width = Dim.Fill(1) };
        Button docsBtn = new() { Text = "Docs", X = 1, Y = Pos.AnchorEnd(1) };
        Button repoBtn = new() { Text = "GitHub", X = Pos.Right(docsBtn) + 1, Y = Pos.AnchorEnd(1) };
        Button noticesBtn = new() { Text = "Notices", X = Pos.Right(repoBtn) + 1, Y = Pos.AnchorEnd(1) };
        aboutFrame.Add(aboutLabel, settingsPathLabel, docsBtn, repoBtn, noticesBtn);

        Add(generalFrame, sshFrame, pinnedFrame, aboutFrame);

        // Wire UI events
        autoReconnectCheck.ValueChanged += (_, _) =>
        {
            if (!suppressEvents) viewModel.AutoReconnect = autoReconnectCheck.Value == CheckState.Checked;
        };
        protocolSelector.ValueChanged += (_, e) =>
        {
            if (!suppressEvents && e.NewValue is int idx) viewModel.SelectedProtocolIndex = idx;
        };
        shareCliCacheCheck.ValueChanged += (_, _) =>
        {
            if (!suppressEvents) viewModel.ShareCliTokenCache = shareCliCacheCheck.Value == CheckState.Checked;
        };
        allowPlaintextCacheCheck.ValueChanged += (_, _) =>
        {
            if (!suppressEvents) viewModel.AllowPlaintextTokenCache = allowPlaintextCacheCheck.Value == CheckState.Checked;
        };

        saveDtsshBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            viewModel.DtsshExecutablePath = dtsshPathField.Text ?? string.Empty;
            viewModel.DtsshConnectTimeoutText = dtsshTimeoutField.Text ?? string.Empty;
            _ = viewModel.SaveDtsshSettingsCommand.ExecuteAsync(null);
        };
        detectDtsshBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            viewModel.DtsshExecutablePath = dtsshPathField.Text ?? string.Empty;
            viewModel.RefreshDtsshDetectionCommand.Execute(null);
        };

        togglePinnedAutoHostBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPinned() is { } item)
            {
                item.AutoHostOnStartup = !item.AutoHostOnStartup;
                SyncPinnedList();
            }
        };
        unpinBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (GetSelectedPinned() is { } item)
            {
                _ = item.UnpinCommand.ExecuteAsync(null);
            }
        };

        docsBtn.Accepting += (_, e) => { e.Handled = true; viewModel.OpenDocumentationCommand.Execute(null); };
        repoBtn.Accepting += (_, e) => { e.Handled = true; viewModel.OpenRepositoryCommand.Execute(null); };
        noticesBtn.Accepting += (_, e) => { e.Handled = true; viewModel.OpenThirdPartyNoticesCommand.Execute(null); };

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.PinnedTunnels.CollectionChanged += OnPinnedChanged;

        SyncAll();
    }

    public string Tag => "settings";
    public string TabTitle => "F7 Settings";
    public View RootView => this;

    public async Task ActivateAsync(object? parameter = null)
    {
        await viewModel.LoadCommand.ExecuteAsync(null);
        appContext.Invoke(SyncAll);
    }

    public void Deactivate() { }

    public Task RefreshAsync() => viewModel.LoadCommand.ExecuteAsync(null);

    private PinnedTunnelItemViewModel? GetSelectedPinned()
    {
        int idx = pinnedList.SelectedItem ?? -1;
        return idx >= 0 && idx < viewModel.PinnedTunnels.Count ? viewModel.PinnedTunnels[idx] : null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncProperties);

    private void OnPinnedChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncPinnedList);

    private void SyncAll()
    {
        SyncPinnedList();
        SyncProperties();
    }

    private void SyncPinnedList()
    {
        pinnedLabels.Clear();
        foreach (PinnedTunnelItemViewModel item in viewModel.PinnedTunnels)
        {
            string auto = item.AutoHostOnStartup ? "[Auto-host]" : "[Manual]";
            pinnedLabels.Add($"{auto} {item.Label}");
        }

        if (pinnedLabels.Count > 0 && (pinnedList.SelectedItem is null || pinnedList.SelectedItem >= pinnedLabels.Count))
        {
            pinnedList.SelectedItem = 0;
        }

        bool hasItems = pinnedLabels.Count > 0;
        togglePinnedAutoHostBtn.Enabled = hasItems;
        unpinBtn.Enabled = hasItems;
    }

    private void SyncProperties()
    {
        suppressEvents = true;
        try
        {
            autoReconnectCheck.Value = viewModel.AutoReconnect ? CheckState.Checked : CheckState.UnChecked;
            protocolSelector.Value = viewModel.SelectedProtocolIndex;
            shareCliCacheCheck.Value = viewModel.ShareCliTokenCache ? CheckState.Checked : CheckState.UnChecked;
            allowPlaintextCacheCheck.Value = viewModel.AllowPlaintextTokenCache ? CheckState.Checked : CheckState.UnChecked;
            tokenCacheNoticeLabel.Text = viewModel.TokenCacheStatusNotice;

            if (!string.Equals(dtsshPathField.Text, viewModel.DtsshExecutablePath, StringComparison.Ordinal))
                dtsshPathField.Text = viewModel.DtsshExecutablePath;
            if (!string.Equals(dtsshTimeoutField.Text, viewModel.DtsshConnectTimeoutText, StringComparison.Ordinal))
                dtsshTimeoutField.Text = viewModel.DtsshConnectTimeoutText;
            dtsshStatusLabel.Text = viewModel.DtsshStatusText;

            aboutLabel.Text = $"DevTunnel UI {viewModel.AppVersionText}\n{viewModel.AboutDescription}";
            settingsPathLabel.Text = viewModel.SettingsFilePath;
        }
        finally
        {
            suppressEvents = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.PinnedTunnels.CollectionChanged -= OnPinnedChanged;
        }

        base.Dispose(disposing);
    }
}
