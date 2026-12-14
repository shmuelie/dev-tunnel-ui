using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Views;

public sealed partial class SessionsPage : Page
{
    public SessionsPage()
    {
        ViewModel = App.Services.GetRequiredService<SessionsViewModel>();
        InitializeComponent();

        Loaded += SessionsPage_Loaded;
        Unloaded += SessionsPage_Unloaded;
    }

    public SessionsViewModel ViewModel { get; }

    private void SessionsPage_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Activate();
    }

    private void SessionsPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Deactivate();
    }
}
