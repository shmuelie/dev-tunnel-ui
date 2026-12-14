using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels;

public sealed partial class QuotaItemViewModel : ObservableObject
{
    public QuotaItemViewModel(QuotaSummary quota)
    {
        string limitText = quota.Limit > 0 ? $"{quota.Current} / {quota.Limit}" : $"{quota.Current} (no hard cap)";
        Label = $"{quota.Name}: {limitText}";
        HasHardLimit = quota.Limit > 0;
        PercentUsed = quota.PercentUsed;
    }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool HasHardLimit { get; set; }

    [ObservableProperty]
    public partial double PercentUsed { get; set; }
}

public sealed partial class ClusterItemViewModel : ObservableObject
{
    public ClusterItemViewModel(ClusterDetails cluster, bool isRecommended)
    {
        string mark = isRecommended ? " ★" : string.Empty;
        DisplayText = $"{cluster.ClusterId}{mark} — {cluster.AzureLocation} ({cluster.Uri})";
    }

    [ObservableProperty]
    public partial string DisplayText { get; set; }
}

public sealed partial class DiagnosticsViewModel : ObservableObject
{
    private static readonly TraceEventType[] LevelValues =
    [
        TraceEventType.Verbose,
        TraceEventType.Information,
        TraceEventType.Warning,
        TraceEventType.Error,
    ];

    private readonly IDevTunnelAuthService authService;
    private readonly IDevTunnelManagementService managementService;
    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly IClipboardLauncher clipboard;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;

    private bool subscribed;

    public DiagnosticsViewModel(
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        TraceSourceRingBuffer traceBuffer,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger)
    {
        this.authService = authService;
        this.managementService = managementService;
        this.traceBuffer = traceBuffer;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.messenger = messenger;

        QuotasEmptyText = "Click Refresh to load limits.";
        ShowQuotasEmpty = true;
        RecommendedClusterText = string.Empty;
        SelectedLevelIndex = 0;
        LogText = string.Empty;
    }

    public IReadOnlyList<string> LevelChoices { get; } =
    [
        "All (Verbose+)",
        "Information+",
        "Warning+",
        "Error only",
    ];

    public ObservableCollection<QuotaItemViewModel> Quotas { get; } = [];
    public ObservableCollection<ClusterItemViewModel> Clusters { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string QuotasEmptyText { get; set; }

    [ObservableProperty]
    public partial bool ShowQuotasEmpty { get; set; }

    [ObservableProperty]
    public partial string RecommendedClusterText { get; set; }

    [ObservableProperty]
    public partial int SelectedLevelIndex { get; set; }

    [ObservableProperty]
    public partial string LogText { get; set; }

    public TraceEventType SelectedMinimumLevel =>
        SelectedLevelIndex >= 0 && SelectedLevelIndex < LevelValues.Length
            ? LevelValues[SelectedLevelIndex]
            : TraceEventType.Verbose;

    public async Task ActivateAsync()
    {
        if (!subscribed)
        {
            traceBuffer.EntryAdded += OnTraceEntryAdded;
            subscribed = true;
        }

        RefreshLogText();
        await RefreshCommand.ExecuteAsync(null);
    }

    public void Deactivate()
    {
        if (subscribed)
        {
            traceBuffer.EntryAdded -= OnTraceEntryAdded;
            subscribed = false;
        }
    }

    partial void OnSelectedLevelIndexChanged(int value)
    {
        RefreshLogText();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            IReadOnlyList<ClusterDetails> clusters = await managementService.ListClustersAsync();
            ClusterRecommendationResponse? rec = null;
            try
            {
                rec = await managementService.GetClusterRecommendationsAsync();
            }
            catch
            {
                // Cluster recommendation endpoint may require auth in some environments.
            }

            RecommendedClusterText = string.IsNullOrWhiteSpace(rec?.RecommendedClusterId)
                ? $"{clusters.Count} cluster(s) available"
                : $"Recommended cluster: {rec.RecommendedClusterId}";

            Clusters.Clear();
            foreach (ClusterDetails c in clusters)
            {
                bool isRecommended = string.Equals(c.ClusterId, rec?.RecommendedClusterId, StringComparison.OrdinalIgnoreCase);
                Clusters.Add(new ClusterItemViewModel(c, isRecommended));
            }

            Quotas.Clear();
            if (!authService.CurrentAccount.IsSignedIn)
            {
                QuotasEmptyText = "Sign in to view account quotas.";
                ShowQuotasEmpty = true;
                return;
            }

            IReadOnlyList<QuotaSummary> limits = await managementService.ListUserLimitsAsync();
            foreach (QuotaSummary quota in limits)
            {
                Quotas.Add(new QuotaItemViewModel(quota));
            }

            ShowQuotasEmpty = Quotas.Count == 0;
            if (ShowQuotasEmpty)
            {
                QuotasEmptyText = "No quota limits reported.";
            }
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Diagnostics refresh failed", ex.Message, BannerSeverity.Warning));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopyLogs()
    {
        clipboard.CopyText(traceBuffer.ExportText(SelectedMinimumLevel));
        messenger.Send(new BannerMessage("Logs copied", "Trace log copied to clipboard.", BannerSeverity.Success));
    }

    [RelayCommand]
    private void ClearLogs()
    {
        traceBuffer.Clear();
        RefreshLogText();
    }

    private void OnTraceEntryAdded(object? sender, TraceLogEntry e) =>
        dispatcher.TryEnqueue(RefreshLogText);

    private void RefreshLogText()
    {
        LogText = traceBuffer.ExportText(SelectedMinimumLevel);
    }
}
