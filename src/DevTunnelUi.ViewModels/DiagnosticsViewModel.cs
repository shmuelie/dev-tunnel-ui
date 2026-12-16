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

public sealed partial class DiagnosticsViewModel : AsyncPageViewModelBase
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

    private bool subscribed;

    public DiagnosticsViewModel(
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        TraceSourceRingBuffer traceBuffer,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        TimeProvider? timeProvider = null)
        : base(dispatcher, messenger, timeProvider)
    {
        this.authService = authService;
        this.managementService = managementService;
        this.traceBuffer = traceBuffer;
        this.clipboard = clipboard;

        QuotasEmptyText = "Loading account limits...";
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

    protected override void OnActivated()
    {
        if (!subscribed)
        {
            traceBuffer.EntryAdded += OnTraceEntryAdded;
            subscribed = true;
        }

        RefreshLogText();
    }

    protected override void OnDeactivated()
    {
        if (subscribed)
        {
            traceBuffer.EntryAdded -= OnTraceEntryAdded;
            subscribed = false;
        }
    }

    protected override void OnSignedOut()
    {
        base.OnSignedOut();
        Quotas.Clear();
        QuotasEmptyText = "Sign in to view account quotas.";
        ShowQuotasEmpty = true;
    }

    partial void OnSelectedLevelIndexChanged(int value)
    {
        RefreshLogText();
    }

    protected override async Task<bool> LoadDataAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ClusterDetails> clusters = await managementService.ListClustersAsync(cancellationToken);
            ClusterRecommendationResponse? rec = null;
            try
            {
                rec = await managementService.GetClusterRecommendationsAsync(cancellationToken: cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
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
                return true;
            }

            IReadOnlyList<QuotaSummary> limits = await managementService.ListUserLimitsAsync(cancellationToken);
            foreach (QuotaSummary quota in limits)
            {
                Quotas.Add(new QuotaItemViewModel(quota));
            }

            ShowQuotasEmpty = Quotas.Count == 0;
            if (ShowQuotasEmpty)
            {
                QuotasEmptyText = "No quota limits reported.";
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Messenger.Send(new BannerMessage("Diagnostics refresh failed", ex.Message, BannerSeverity.Warning));
            return false;
        }
    }

    [RelayCommand]
    private void CopyLogs()
    {
        clipboard.CopyText(traceBuffer.ExportText(SelectedMinimumLevel));
        Messenger.Send(new BannerMessage("Logs copied", "Trace log copied to clipboard.", BannerSeverity.Success));
    }

    [RelayCommand]
    private void ClearLogs()
    {
        traceBuffer.Clear();
        RefreshLogText();
    }

    private void OnTraceEntryAdded(object? sender, TraceLogEntry e) =>
        Dispatcher.TryEnqueue(RefreshLogText);

    private void RefreshLogText()
    {
        LogText = traceBuffer.ExportText(SelectedMinimumLevel);
    }
}
