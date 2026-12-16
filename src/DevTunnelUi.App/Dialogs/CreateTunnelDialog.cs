using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class CreateTunnelDialog : ContentDialog
{
    public CreateTunnelDialog(XamlRoot xamlRoot, CreateTunnelDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = "Create Dev Tunnel";
        PrimaryButtonText = "Create";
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

        TextBox nameBox = new() { Header = "Tunnel name (optional)", PlaceholderText = "e.g. my-local-api", Text = viewModel.TunnelName };
        nameBox.TextChanged += (_, _) => viewModel.TunnelName = nameBox.Text;

        TextBlock availabilityText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        Button checkButton = new()
        {
            Content = "Check name",
            Command = viewModel.CheckNameAvailabilityCommand,
            Margin = new Thickness(0, 4, 0, 0),
        };

        TextBox descriptionBox = new() { Header = "Description (optional)", PlaceholderText = "Short description", Text = viewModel.Description };
        descriptionBox.TextChanged += (_, _) => viewModel.Description = descriptionBox.Text;

        TextBox labelsBox = new() { Header = "Labels (comma or space separated)", PlaceholderText = "dev, api", Text = viewModel.LabelsText };
        labelsBox.TextChanged += (_, _) => viewModel.LabelsText = labelsBox.Text;

        ComboBox clusterCombo = new()
        {
            Header = "Cluster",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (ClusterChoice choice in viewModel.ClusterChoices)
        {
            clusterCombo.Items.Add(new ComboBoxItem { Content = choice.DisplayName });
        }

        clusterCombo.SelectedIndex = viewModel.SelectedClusterIndex;
        clusterCombo.SelectionChanged += (_, _) => viewModel.SelectedClusterIndex = clusterCombo.SelectedIndex;

        NumberBox expirationHoursBox = new()
        {
            Header = "Expiration (hours, optional)",
            Minimum = 1,
            Maximum = 720,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
        };
        expirationHoursBox.ValueChanged += (_, _) => viewModel.ExpirationHours = expirationHoursBox.Value;

        TextBox initialPortBox = new() { Header = "Initial local port (optional)", PlaceholderText = "e.g. 5000", Text = viewModel.InitialPortText };
        initialPortBox.TextChanged += (_, _) => viewModel.InitialPortText = initialPortBox.Text;

        ComboBox protocolCombo = new()
        {
            Header = "Initial port protocol",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (string choice in viewModel.ProtocolChoices)
        {
            protocolCombo.Items.Add(new ComboBoxItem { Content = choice });
        }

        protocolCombo.SelectedIndex = viewModel.SelectedProtocolIndex;
        protocolCombo.SelectionChanged += (_, _) => viewModel.SelectedProtocolIndex = protocolCombo.SelectedIndex;

        ToggleSwitch anonymousToggle = new() { Header = "Allow anonymous connect access", IsOn = viewModel.AllowAnonymous };
        anonymousToggle.Toggled += (_, _) => viewModel.AllowAnonymous = anonymousToggle.IsOn;

        ToggleSwitch inspectToggle = new() { Header = "Enable HTTP traffic inspection", IsOn = viewModel.EnableInspection };
        inspectToggle.Toggled += (_, _) => viewModel.EnableInspection = inspectToggle.IsOn;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CreateTunnelDialogViewModel.NameAvailabilityText))
            {
                availabilityText.Text = viewModel.NameAvailabilityText;
            }
            else if (e.PropertyName == nameof(CreateTunnelDialogViewModel.ValidationMessage))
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

        StackPanel nameRow = new() { Spacing = 4 };
        nameRow.Children.Add(nameBox);
        StackPanel checkRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
        checkRow.Children.Add(checkButton);
        checkRow.Children.Add(availabilityText);
        nameRow.Children.Add(checkRow);

        Content = new ScrollViewer
        {
            MaxHeight = 480,
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 420,
                Children =
                {
                    validationBar,
                    nameRow,
                    descriptionBox,
                    labelsBox,
                    clusterCombo,
                    expirationHoursBox,
                    initialPortBox,
                    protocolCombo,
                    anonymousToggle,
                    inspectToggle,
                },
            },
        };
    }

    public CreateTunnelDialogViewModel ViewModel { get; }
}
