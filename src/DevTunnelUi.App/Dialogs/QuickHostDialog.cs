using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class QuickHostDialog : ContentDialog
{
    public QuickHostDialog(XamlRoot xamlRoot, QuickHostDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = "Quick Host Local Port(s)";
        PrimaryButtonText = "Start Hosting";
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

        TextBox portsBox = new()
        {
            Header = "Local port(s) (comma or space separated)",
            PlaceholderText = "e.g. 3000, 5000",
            Text = viewModel.PortsText,
        };
        portsBox.TextChanged += (_, _) => viewModel.PortsText = portsBox.Text;

        ComboBox protocolCombo = new()
        {
            Header = "Protocol",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (string choice in viewModel.ProtocolChoices)
        {
            protocolCombo.Items.Add(new ComboBoxItem { Content = choice });
        }

        protocolCombo.SelectedIndex = viewModel.SelectedProtocolIndex;
        protocolCombo.SelectionChanged += (_, _) => viewModel.SelectedProtocolIndex = protocolCombo.SelectedIndex;

        TextBox nameBox = new() { Header = "Tunnel name (optional)", Text = viewModel.TunnelName };
        nameBox.TextChanged += (_, _) => viewModel.TunnelName = nameBox.Text;

        ToggleSwitch anonymousToggle = new() { Header = "Allow anonymous access", IsOn = viewModel.AllowAnonymous };
        anonymousToggle.Toggled += (_, _) => viewModel.AllowAnonymous = anonymousToggle.IsOn;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(QuickHostDialogViewModel.ValidationMessage))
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
            MinWidth = 380,
            Children = { validationBar, portsBox, protocolCombo, nameBox, anonymousToggle },
        };
    }

    public QuickHostDialogViewModel ViewModel { get; }
}
