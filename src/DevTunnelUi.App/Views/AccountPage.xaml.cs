using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Views;

public sealed partial class AccountPage : Page
{
    public AccountPage()
    {
        ViewModel = App.Services.GetRequiredService<AccountViewModel>();
        InitializeComponent();

        Loaded += AccountPage_Loaded;
        Unloaded += AccountPage_Unloaded;
    }

    public AccountViewModel ViewModel { get; }

    private void AccountPage_Loaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Activate();
    }

    private void AccountPage_Unloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.Deactivate();
    }
}
