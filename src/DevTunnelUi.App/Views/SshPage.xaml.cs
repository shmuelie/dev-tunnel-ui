using System.Collections.Specialized;
using System.ComponentModel;
using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DevTunnelUi.App.Views;

public sealed partial class SshPage : Page, INotifyPropertyChanged
{
    private bool suppressPickerSync;
    private bool suppressHostPickerSync;
    private bool suppressModeSync;
    private int selectedModeIndex;

    public SshPage()
    {
        ViewModel = App.Services.GetRequiredService<SshConfigViewModel>();
        HostViewModel = App.Services.GetRequiredService<SshHostViewModel>();
        InitializeComponent();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public SshConfigViewModel ViewModel { get; }
    public SshHostViewModel HostViewModel { get; }

    public bool IsHostMode => selectedModeIndex == 0;
    public bool IsRemoteMode => selectedModeIndex == 1;
    public bool IsAnyBusy => ViewModel.IsBusy || HostViewModel.IsBusy;

#if DEBUG
    internal void SelectRemoteTabForScreenshot()
    {
        if (ModeSegmented is not null)
        {
            ModeSegmented.SelectedIndex = 1;
        }

        if (selectedModeIndex != 1)
        {
            selectedModeIndex = 1;
            RaisePropertyChanged(nameof(IsHostMode));
            RaisePropertyChanged(nameof(IsRemoteMode));
        }
    }
#endif

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.TunnelCandidates.CollectionChanged += OnTunnelCandidatesChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        HostViewModel.AvailableTunnels.CollectionChanged += OnMachineTunnelsChanged;
        HostViewModel.PropertyChanged += OnHostViewModelPropertyChanged;

        RebuildTunnelPickerItems();
        RebuildMachineTunnelItems();
        SyncHostModeSegmented();

        await Task.WhenAll(
            HostViewModel.ActivateAsync(),
            ViewModel.OnNavigatedToAsync(e.Parameter));

        RebuildTunnelPickerItems();
        RebuildMachineTunnelItems();
        SyncHostModeSegmented();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.TunnelCandidates.CollectionChanged -= OnTunnelCandidatesChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        HostViewModel.AvailableTunnels.CollectionChanged -= OnMachineTunnelsChanged;
        HostViewModel.PropertyChanged -= OnHostViewModelPropertyChanged;
        HostViewModel.Deactivate();
        ViewModel.OnNavigatedFrom();
    }

    private void ModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ModeSegmented is null)
        {
            return;
        }

        int next = ModeSegmented.SelectedIndex == 1 ? 1 : 0;
        if (next != selectedModeIndex)
        {
            selectedModeIndex = next;
            RaisePropertyChanged(nameof(IsHostMode));
            RaisePropertyChanged(nameof(IsRemoteMode));
        }
    }

    private void HostModeSegmented_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressModeSync || HostModeSegmented is null)
        {
            return;
        }

        HostViewModel.HostModeIndex = HostModeSegmented.SelectedIndex == 1 ? 1 : 0;
    }

    private void OnTunnelCandidatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(RebuildTunnelPickerItems);
    }

    private void OnMachineTunnelsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(RebuildMachineTunnelItems);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SshConfigViewModel.SelectedTunnelCandidateIndex))
        {
            DispatcherQueue.TryEnqueue(SyncPickerSelectedIndex);
        }
        else if (e.PropertyName == nameof(SshConfigViewModel.IsBusy))
        {
            DispatcherQueue.TryEnqueue(() => RaisePropertyChanged(nameof(IsAnyBusy)));
        }
    }

    private void OnHostViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SshHostViewModel.SelectedMachineTunnelIndex))
        {
            DispatcherQueue.TryEnqueue(SyncMachineTunnelSelectedIndex);
        }
        else if (e.PropertyName == nameof(SshHostViewModel.HostModeIndex))
        {
            DispatcherQueue.TryEnqueue(SyncHostModeSegmented);
        }
        else if (e.PropertyName == nameof(SshHostViewModel.IsBusy))
        {
            DispatcherQueue.TryEnqueue(() => RaisePropertyChanged(nameof(IsAnyBusy)));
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

    private void MachineTunnelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressHostPickerSync)
        {
            return;
        }

        HostViewModel.SelectedMachineTunnelIndex = MachineTunnelCombo.SelectedIndex;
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

    private void RebuildMachineTunnelItems()
    {
        suppressHostPickerSync = true;
        try
        {
            MachineTunnelCombo.Items.Clear();
            foreach (MachineTunnelOption option in HostViewModel.AvailableTunnels)
            {
                MachineTunnelCombo.Items.Add(new ComboBoxItem { Content = option.DisplayLabel });
            }

            SyncMachineTunnelSelectedIndexCore();
        }
        finally
        {
            suppressHostPickerSync = false;
        }
    }

    private void SyncMachineTunnelSelectedIndex()
    {
        suppressHostPickerSync = true;
        try
        {
            SyncMachineTunnelSelectedIndexCore();
        }
        finally
        {
            suppressHostPickerSync = false;
        }
    }

    private void SyncMachineTunnelSelectedIndexCore()
    {
        int idx = HostViewModel.SelectedMachineTunnelIndex;
        MachineTunnelCombo.SelectedIndex = idx >= 0 && idx < MachineTunnelCombo.Items.Count ? idx : -1;
    }

    private void SyncHostModeSegmented()
    {
        suppressModeSync = true;
        try
        {
            if (HostModeSegmented is not null)
            {
                HostModeSegmented.SelectedIndex = HostViewModel.HostModeIndex == 1 ? 1 : 0;
            }
        }
        finally
        {
            suppressModeSync = false;
        }
    }

    private void RaisePropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
