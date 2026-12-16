using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DevTunnelUi.App.Views;

public sealed partial class SessionsPage : Page
{
    public SessionsPage()
    {
        ViewModel = App.Services.GetRequiredService<SessionsViewModel>();
        InitializeComponent();
    }

    public SessionsViewModel ViewModel { get; }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Activate();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        ViewModel.Deactivate();
    }
}
