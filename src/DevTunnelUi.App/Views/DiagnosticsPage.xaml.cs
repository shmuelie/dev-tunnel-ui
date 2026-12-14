using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Views;

public sealed partial class DiagnosticsPage : Page
{
    public DiagnosticsPage()
    {
        ViewModel = App.Services.GetRequiredService<DiagnosticsViewModel>();
        InitializeComponent();

        Loaded += DiagnosticsPage_Loaded;
        Unloaded += DiagnosticsPage_Unloaded;
    }

    public DiagnosticsViewModel ViewModel { get; }

    private async void DiagnosticsPage_Loaded(object sender, RoutedEventArgs e)
    {
        await ViewModel.ActivateAsync();
    }

    private void DiagnosticsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Deactivate();
    }
}
