using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class UpsertPortDialog : ContentDialog
{
    public UpsertPortDialog(XamlRoot xamlRoot, UpsertPortDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = viewModel.Title;
        PrimaryButtonText = "Save";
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

        NumberBox portBox = new()
        {
            Header = "Port number (1 - 65535)",
            Minimum = 1,
            Maximum = 65535,
            Value = viewModel.PortNumber,
            IsEnabled = viewModel.IsPortEditable,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
        };
        portBox.ValueChanged += (_, _) => viewModel.PortNumber = portBox.Value;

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

        TextBox nameBox = new() { Header = "Port name (optional)", PlaceholderText = "e.g. web", Text = viewModel.PortName };
        nameBox.TextChanged += (_, _) => viewModel.PortName = nameBox.Text;

        TextBox descriptionBox = new() { Header = "Description (optional)", Text = viewModel.Description };
        descriptionBox.TextChanged += (_, _) => viewModel.Description = descriptionBox.Text;

        ToggleSwitch inspectToggle = new() { Header = "Enable HTTP inspection", IsOn = viewModel.EnableInspection };
        inspectToggle.Toggled += (_, _) => viewModel.EnableInspection = inspectToggle.IsOn;

        TextBox hostHeaderBox = new() { Header = "Custom Host header (optional)", Text = viewModel.HostHeader };
        hostHeaderBox.TextChanged += (_, _) => viewModel.HostHeader = hostHeaderBox.Text;

        TextBox originHeaderBox = new() { Header = "Custom Origin header (optional)", Text = viewModel.OriginHeader };
        originHeaderBox.TextChanged += (_, _) => viewModel.OriginHeader = originHeaderBox.Text;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UpsertPortDialogViewModel.ValidationMessage))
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
            Children =
            {
                validationBar,
                portBox,
                protocolCombo,
                nameBox,
                descriptionBox,
                inspectToggle,
                hostHeaderBox,
                originHeaderBox,
            },
        };
    }

    public UpsertPortDialogViewModel ViewModel { get; }
}
