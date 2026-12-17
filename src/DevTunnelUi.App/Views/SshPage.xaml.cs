using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DevTunnelUi.App.Views;

public sealed partial class SshPage : Page
{
    private bool suppressPickerSync;

    public SshPage()
    {
        ViewModel = App.Services.GetRequiredService<SshConfigViewModel>();
        InitializeComponent();
    }

    public SshConfigViewModel ViewModel { get; }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.TunnelCandidates.CollectionChanged += OnTunnelCandidatesChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        RebuildTunnelPickerItems();

        await ViewModel.OnNavigatedToAsync(e.Parameter);
        RebuildTunnelPickerItems();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.TunnelCandidates.CollectionChanged -= OnTunnelCandidatesChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.OnNavigatedFrom();
    }

    private void OnTunnelCandidatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(RebuildTunnelPickerItems);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SshConfigViewModel.SelectedTunnelCandidateIndex))
        {
            DispatcherQueue.TryEnqueue(SyncPickerSelectedIndex);
        }
    }

    private void TunnelPickerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressPickerSync)
        {
            return;
        }

        ViewModel.SelectedTunnelCandidateIndex = TunnelPickerCombo.SelectedIndex;
    }

    private void RebuildTunnelPickerItems()
    {
        suppressPickerSync = true;
        try
        {
            TunnelPickerCombo.Items.Clear();
            foreach (SshTunnelCandidate candidate in ViewModel.TunnelCandidates)
            {
                TunnelPickerCombo.Items.Add(new ComboBoxItem { Content = candidate.DisplayLabel });
            }

            SyncPickerSelectedIndexCore();
        }
        finally
        {
            suppressPickerSync = false;
        }
    }

    private void SyncPickerSelectedIndex()
    {
        suppressPickerSync = true;
        try
        {
            SyncPickerSelectedIndexCore();
        }
        finally
        {
            suppressPickerSync = false;
        }
    }

    private void SyncPickerSelectedIndexCore()
    {
        int idx = ViewModel.SelectedTunnelCandidateIndex;
        TunnelPickerCombo.SelectedIndex = idx >= 0 && idx < TunnelPickerCombo.Items.Count ? idx : -1;
    }
}
