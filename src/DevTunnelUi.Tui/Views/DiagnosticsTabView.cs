using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Views;

internal sealed class DiagnosticsTabView : View, ITuiTabView
{
    private readonly DiagnosticsViewModel viewModel;
    private readonly TuiAppContext appContext;

    private readonly ListView quotasList;
    private readonly Label quotasEmptyLabel;
    private readonly Label recommendedClusterLabel;
    private readonly ListView clustersList;

    private readonly OptionSelector levelSelector;
    private readonly ReadOnlyLinesView logsTextView;

    private readonly ObservableCollection<string> quotaLabels = [];
    private readonly ObservableCollection<string> clusterLabels = [];

    private bool suppressLevelChange;

    public DiagnosticsTabView(DiagnosticsViewModel viewModel, TuiAppContext appContext)
    {
        this.viewModel = viewModel;
        this.appContext = appContext;

        Width = Dim.Fill();
        Height = Dim.Fill();

        FrameView topLeft = new()
        {
            Title = "Account Quotas & Limits",
            X = 0,
            Y = 0,
            Width = Dim.Percent(50),
            Height = Dim.Percent(42),
        };
        quotasList = new() { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        quotasList.SetSource(quotaLabels);
        quotasEmptyLabel = new() { X = 1, Y = 1, Width = Dim.Fill(1), Text = viewModel.QuotasEmptyText };
        topLeft.Add(quotasList, quotasEmptyLabel);

        FrameView topRight = new()
        {
            Title = "Dev Tunnel Clusters",
            X = Pos.Right(topLeft),
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Percent(42),
        };
        recommendedClusterLabel = new() { X = 1, Y = 0, Width = Dim.Fill(1), Text = string.Empty };
        clustersList = new() { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill() };
        clustersList.SetSource(clusterLabels);
        topRight.Add(recommendedClusterLabel, clustersList);

        FrameView logsFrame = new()
        {
            Title = "Diagnostic Trace Logs",
            X = 0,
            Y = Pos.Bottom(topLeft),
            Width = Dim.Fill(),
            Height = Dim.Fill(),
        };

        levelSelector = new()
        {
            X = 1,
            Y = 0,
            Orientation = Orientation.Horizontal,
            Labels = [.. viewModel.LevelChoices],
            Value = viewModel.SelectedLevelIndex,
        };
        Button refreshBtn = new() { Text = "Refresh", X = Pos.AnchorEnd(31), Y = 0 };
        Button copyBtn = new() { Text = "Copy", X = Pos.Right(refreshBtn) + 1, Y = 0 };
        Button clearBtn = new() { Text = "Clear", X = Pos.Right(copyBtn) + 1, Y = 0 };

        logsTextView = new()
        {
            X = 1,
            Y = 2,
            Width = Dim.Fill(1),
            Height = Dim.Fill(),
        };
        logsTextView.SetText(viewModel.LogText);
        logsFrame.Add(levelSelector, refreshBtn, copyBtn, clearBtn, logsTextView);

        Add(topLeft, topRight, logsFrame);

        levelSelector.ValueChanged += (_, e) =>
        {
            if (!suppressLevelChange && e.NewValue is int idx)
            {
                viewModel.SelectedLevelIndex = idx;
            }
        };
        refreshBtn.Accepting += (_, e) => { e.Handled = true; _ = viewModel.RefreshCommand.ExecuteAsync(null); };
        copyBtn.Accepting += (_, e) => { e.Handled = true; viewModel.CopyLogsCommand.Execute(null); };
        clearBtn.Accepting += (_, e) => { e.Handled = true; viewModel.ClearLogsCommand.Execute(null); };

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.Quotas.CollectionChanged += OnCollectionsChanged;
        viewModel.Clusters.CollectionChanged += OnCollectionsChanged;

        SyncAll();
    }

    public string Tag => "diagnostics";
    public string TabTitle => "F6 Logs";
    public View RootView => this;

    public async Task ActivateAsync(object? parameter = null)
    {
        await viewModel.OnNavigatedToAsync(parameter);
        appContext.Invoke(SyncAll);
    }

    public void Deactivate() => viewModel.OnNavigatedFrom();

    public Task RefreshAsync() => viewModel.RefreshCommand.ExecuteAsync(null);

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        appContext.Invoke(SyncProperties);

    private void OnCollectionsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        appContext.Invoke(SyncLists);

    private void SyncAll()
    {
        SyncLists();
        SyncProperties();
    }

    private void SyncLists()
    {
        quotaLabels.Clear();
        foreach (QuotaItemViewModel q in viewModel.Quotas)
        {
            string pct = q.HasHardLimit ? $" ({q.PercentUsed:0.#}%)" : string.Empty;
            quotaLabels.Add($"{q.Label}{pct}");
        }

        clusterLabels.Clear();
        foreach (ClusterItemViewModel c in viewModel.Clusters)
        {
            clusterLabels.Add(c.DisplayText);
        }
    }

    private void SyncProperties()
    {
        quotasEmptyLabel.Text = viewModel.QuotasEmptyText;
        quotasEmptyLabel.Visible = viewModel.ShowQuotasEmpty;
        quotasList.Visible = !viewModel.ShowQuotasEmpty;
        recommendedClusterLabel.Text = viewModel.RecommendedClusterText;

        suppressLevelChange = true;
        levelSelector.Value = viewModel.SelectedLevelIndex;
        suppressLevelChange = false;

        logsTextView.SetText(viewModel.LogText);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            viewModel.Quotas.CollectionChanged -= OnCollectionsChanged;
            viewModel.Clusters.CollectionChanged -= OnCollectionsChanged;
        }

        base.Dispose(disposing);
    }
}
