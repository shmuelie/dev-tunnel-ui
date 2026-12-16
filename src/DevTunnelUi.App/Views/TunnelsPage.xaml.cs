using System.ComponentModel;
using CommunityToolkit.WinUI;
using CommunityToolkit.WinUI.Controls;
using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DevTunnelUi.App.Views;

public sealed partial class TunnelsPage : Page
{
    private readonly DispatcherQueueTimer filterDebounceTimer;
    private bool suppressFilterTextChanged;
    private bool suppressScopeSelectionChanged;

    public TunnelsPage()
    {
        ViewModel = App.Services.GetRequiredService<TunnelsViewModel>();
        filterDebounceTimer = DispatcherQueue.CreateTimer();
        InitializeComponent();
    }

    public TunnelsViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        SyncScopeSelection();
        SyncFilterBoxFromViewModel();
        UpdateDetailMetadata();

        await ViewModel.OnNavigatedToAsync(e.Parameter);
        SyncFilterBoxFromViewModel();
        UpdateDetailMetadata();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        filterDebounceTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.OnNavigatedFrom();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TunnelsViewModel.DetailMeta)
            or nameof(TunnelsViewModel.SelectedTunnel))
        {
            DispatcherQueue.TryEnqueue(UpdateDetailMetadata);
        }
        else if (e.PropertyName == nameof(TunnelsViewModel.SearchQuery))
        {
            DispatcherQueue.TryEnqueue(SyncFilterBoxFromViewModel);
        }
        else if (e.PropertyName == nameof(TunnelsViewModel.OwnedOnly))
        {
            DispatcherQueue.TryEnqueue(SyncScopeSelection);
        }
    }

    private void FilterTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressFilterTextChanged)
        {
            return;
        }

        string next = FilterTextBox.Text;
        filterDebounceTimer.Debounce(
            () => ViewModel.SearchQuery = next,
            TimeSpan.FromMilliseconds(150));
    }

    private void ScopeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressScopeSelectionChanged)
        {
            return;
        }

        if (ScopeSegmented.SelectedItem is FrameworkElement item && item.Tag is string tag)
        {
            ViewModel.ScopeFilterTag = tag;
        }
    }

    private void SyncFilterBoxFromViewModel()
    {
        if (string.Equals(FilterTextBox.Text, ViewModel.SearchQuery, StringComparison.Ordinal))
        {
            return;
        }

        suppressFilterTextChanged = true;
        try
        {
            FilterTextBox.Text = ViewModel.SearchQuery;
        }
        finally
        {
            suppressFilterTextChanged = false;
        }
    }

    private void SyncScopeSelection()
    {
        int expectedIndex = ViewModel.OwnedOnly ? 0 : 1;
        if (ScopeSegmented.SelectedIndex == expectedIndex)
        {
            return;
        }

        suppressScopeSelectionChanged = true;
        try
        {
            ScopeSegmented.SelectedIndex = expectedIndex;
        }
        finally
        {
            suppressScopeSelectionChanged = false;
        }
    }

    private void UpdateDetailMetadata()
    {
        List<MetadataItem> items = [];
        if (ViewModel.HasSelection)
        {
            if (!string.IsNullOrWhiteSpace(ViewModel.DetailClusterText))
            {
                items.Add(new MetadataItem { Label = ViewModel.DetailClusterText });
            }

            if (!string.IsNullOrWhiteSpace(ViewModel.DetailLabelsText))
            {
                items.Add(new MetadataItem { Label = ViewModel.DetailLabelsText });
            }

            if (!string.IsNullOrWhiteSpace(ViewModel.DetailExpiresText))
            {
                items.Add(new MetadataItem { Label = ViewModel.DetailExpiresText });
            }

            if (!string.IsNullOrWhiteSpace(ViewModel.DetailConnectionsText))
            {
                items.Add(new MetadataItem { Label = ViewModel.DetailConnectionsText });
            }
        }

        DetailMetadata.Items = items;
    }
}
