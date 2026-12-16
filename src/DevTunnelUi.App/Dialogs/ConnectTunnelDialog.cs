using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class ConnectTunnelDialog : ContentDialog
{
    public ConnectTunnelDialog(XamlRoot xamlRoot, ConnectTunnelDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = "Connect to Dev Tunnel (Client)";
        PrimaryButtonText = "Connect";
        CloseButtonText = "Cancel";
        DefaultButton = ContentDialogButton.Primary;

        InfoBar validationBar = new()
        {
            Severity = InfoBarSeverity.Error,
            IsClosable = false,
            IsOpen = false,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetLiveSetting(validationBar, AutomationLiveSetting.Assertive);

        TextBox tunnelIdBox = new()
        {
            Header = "Tunnel ID or Name",
            PlaceholderText = "e.g. abc12345 or my-local-api",
            Text = viewModel.TunnelId,
        };
        tunnelIdBox.TextChanged += (_, _) => viewModel.TunnelId = tunnelIdBox.Text;

        TextBox clusterIdBox = new()
        {
            Header = "Cluster ID (optional)",
            PlaceholderText = "e.g. usw2",
            Text = viewModel.ClusterId,
        };
        clusterIdBox.TextChanged += (_, _) => viewModel.ClusterId = clusterIdBox.Text;

        PasswordBox tokenBox = new()
        {
            Header = "Connect access token (optional)",
            PlaceholderText = "Paste scoped tunnel JWT if required",
            Password = viewModel.AccessToken,
            PasswordRevealMode = PasswordRevealMode.Peek,
        };
        tokenBox.PasswordChanged += (_, _) => viewModel.AccessToken = tokenBox.Password;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ConnectTunnelDialogViewModel.ValidationMessage))
            {
                bool hasMsg = !string.IsNullOrWhiteSpace(viewModel.ValidationMessage);
                validationBar.Message = viewModel.ValidationMessage;
                validationBar.IsOpen = hasMsg;
                validationBar.Visibility = hasMsg ? Visibility.Visible : Visibility.Collapsed;
            }
        };

        PrimaryButtonClick += (_, args) =>
        {
            if (!viewModel.ValidateAndReport())
            {
                args.Cancel = true;
            }
        };

        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 400,
            Children = { validationBar, tunnelIdBox, clusterIdBox, tokenBox },
        };
    }

    public ConnectTunnelDialogViewModel ViewModel { get; }
}
