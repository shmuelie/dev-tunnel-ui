using DevTunnelUi.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace DevTunnelUi.App.Views;

public sealed partial class AccountPage : Page
{
    public AccountPage()
    {
        ViewModel = App.Services.GetRequiredService<AccountViewModel>();
        InitializeComponent();

        foreach (string choice in ViewModel.EnvironmentChoices)
        {
            EnvironmentCombo.Items.Add(new ComboBoxItem { Content = choice });
        }

        EnvironmentCombo.SelectedIndex = ViewModel.SelectedEnvironmentIndex;
    }

    public AccountViewModel ViewModel { get; }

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
