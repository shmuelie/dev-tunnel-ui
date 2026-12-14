using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Views;

public sealed partial class TunnelsPage : Page
{
    public TunnelsPage()
    {
        ViewModel = App.Services.GetRequiredService<TunnelsViewModel>();
        InitializeComponent();

        Loaded += TunnelsPage_Loaded;
        Unloaded += TunnelsPage_Unloaded;
    }

    public TunnelsViewModel ViewModel { get; }

    private async void TunnelsPage_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.ActivateAsync();
    }

    private void TunnelsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Deactivate();
    }
}
