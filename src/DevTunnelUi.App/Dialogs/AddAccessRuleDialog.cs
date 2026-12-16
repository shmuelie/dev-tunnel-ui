using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class AddAccessRuleDialog : ContentDialog
{
    public AddAccessRuleDialog(XamlRoot xamlRoot, AddAccessRuleDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = "Add Access Control Rule";
        PrimaryButtonText = "Add Rule";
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

        ComboBox typeCombo = new()
        {
            Header = "Rule type",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        foreach (var entryType in viewModel.EntryTypes)
        {
            typeCombo.Items.Add(new ComboBoxItem { Content = entryType.ToString() });
        }

        typeCombo.SelectedIndex = viewModel.SelectedEntryTypeIndex;
        typeCombo.SelectionChanged += (_, _) => viewModel.SelectedEntryTypeIndex = typeCombo.SelectedIndex;

        TextBox subjectsBox = new()
        {
            Header = "Subjects (emails, user/group IDs, or tenant ID — comma separated)",
            PlaceholderText = "alice@contoso.com",
            Text = viewModel.SubjectsText,
            Visibility = viewModel.ShowSubjectFields ? Visibility.Visible : Visibility.Collapsed,
        };
        subjectsBox.TextChanged += (_, _) => viewModel.SubjectsText = subjectsBox.Text;

        TextBox orgBox = new()
        {
            Header = "Organization / Tenant ID (optional)",
            Text = viewModel.Organization,
            Visibility = viewModel.ShowSubjectFields ? Visibility.Visible : Visibility.Collapsed,
        };
        orgBox.TextChanged += (_, _) => viewModel.Organization = orgBox.Text;

        CheckBox connectScope = new() { Content = "connect", IsChecked = viewModel.AllowConnect };
        connectScope.Click += (_, _) => viewModel.AllowConnect = connectScope.IsChecked == true;

        CheckBox hostScope = new() { Content = "host", IsChecked = viewModel.AllowHost };
        hostScope.Click += (_, _) => viewModel.AllowHost = hostScope.IsChecked == true;

        CheckBox manageScope = new() { Content = "manage", IsChecked = viewModel.AllowManage };
        manageScope.Click += (_, _) => viewModel.AllowManage = manageScope.IsChecked == true;

        CheckBox inspectScope = new() { Content = "inspect", IsChecked = viewModel.AllowInspect };
        inspectScope.Click += (_, _) => viewModel.AllowInspect = inspectScope.IsChecked == true;

        ToggleSwitch denyToggle = new() { Header = "Deny rule (otherwise Allow)", IsOn = viewModel.IsDeny };
        denyToggle.Toggled += (_, _) => viewModel.IsDeny = denyToggle.IsOn;

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AddAccessRuleDialogViewModel.ShowSubjectFields))
            {
                Visibility vis = viewModel.ShowSubjectFields ? Visibility.Visible : Visibility.Collapsed;
                subjectsBox.Visibility = vis;
                orgBox.Visibility = vis;
            }
            else if (e.PropertyName == nameof(AddAccessRuleDialogViewModel.ValidationMessage))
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

        StackPanel scopesRow = new() { Orientation = Orientation.Horizontal, Spacing = 12 };
        scopesRow.Children.Add(connectScope);
        scopesRow.Children.Add(hostScope);
        scopesRow.Children.Add(manageScope);
        scopesRow.Children.Add(inspectScope);

        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 420,
            Children =
            {
                validationBar,
                typeCombo,
                subjectsBox,
                orgBox,
                new TextBlock { Text = "Scopes", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                scopesRow,
                denyToggle,
            },
        };
    }

    public AddAccessRuleDialogViewModel ViewModel { get; }
}
