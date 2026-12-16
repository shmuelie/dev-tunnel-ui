using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DevTunnelUi.App.Dialogs;

public sealed partial class SshConfigDialog : ContentDialog
{
    public SshConfigDialog(XamlRoot xamlRoot, SshConfigDialogViewModel viewModel)
    {
        ViewModel = viewModel;
        XamlRoot = xamlRoot;
        Title = "Add / Update ~/.ssh/config Entry";
        PrimaryButtonText = "Save to ~/.ssh/config";
        SecondaryButtonText = "Copy Snippet";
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

        TextBox aliasBox = new()
        {
            Header = "SSH Host alias",
            PlaceholderText = "e.g. dt-my-devbox",
            Text = viewModel.HostAlias,
        };
        aliasBox.TextChanged += (_, _) => viewModel.HostAlias = aliasBox.Text;

        TextBox userBox = new()
        {
            Header = "Remote username (optional)",
            PlaceholderText = "Leave blank to use default SSH user",
            Text = viewModel.UserName,
        };
        userBox.TextChanged += (_, _) => viewModel.UserName = userBox.Text;

        TextBox previewBox = new()
        {
            Header = $"Managed block preview ({viewModel.ConfigFilePath})",
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            MinHeight = 110,
            Text = viewModel.PreviewSnippet,
        };

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SshConfigDialogViewModel.PreviewSnippet))
            {
                previewBox.Text = viewModel.PreviewSnippet;
            }
            else if (e.PropertyName == nameof(SshConfigDialogViewModel.ValidationMessage))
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

        SecondaryButtonClick += (_, args) =>
        {
            if (!viewModel.ValidateAndReport())
            {
                args.Cancel = true;
            }
        };

        Content = new StackPanel
        {
            Spacing = 12,
            MinWidth = 460,
            Children =
            {
                validationBar,
                aliasBox,
                userBox,
                previewBox,
            },
        };
    }

    public SshConfigDialogViewModel ViewModel { get; }
}
