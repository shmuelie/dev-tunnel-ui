using DevTunnelUi.App.Dialogs;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace DevTunnelUi.App.Services;

public sealed class WinUiDialogService : IDialogService
{
    private readonly IDevTunnelManagementService managementService;
    private readonly IDtsshService dtsshService;
    private MainWindow? mainWindow;

    public WinUiDialogService(
        IDevTunnelManagementService managementService,
        IDtsshService dtsshService)
    {
        this.managementService = managementService;
        this.dtsshService = dtsshService;
    }

    public void AttachWindow(MainWindow window) => mainWindow = window;

    private XamlRoot RequireXamlRoot() =>
        mainWindow?.RootXamlRoot
        ?? throw new InvalidOperationException("MainWindow XamlRoot is not available for dialog presentation.");

    public async Task<CreateTunnelRequest?> ShowCreateTunnelAsync(
        IReadOnlyList<ClusterDetails> clusters,
        string? recommendedClusterId,
        string defaultProtocol)
    {
        CreateTunnelDialogViewModel vm = new(managementService, clusters, recommendedClusterId, defaultProtocol);
        CreateTunnelDialog dialog = new(RequireXamlRoot(), vm);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? vm.BuildRequest() : null;
    }

    public async Task<UpsertPortRequest?> ShowUpsertPortAsync(TunnelPort? existing, string defaultProtocol)
    {
        UpsertPortDialogViewModel vm = new(existing, defaultProtocol);
        UpsertPortDialog dialog = new(RequireXamlRoot(), vm);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? vm.BuildRequest() : null;
    }

    public async Task<AccessRuleInput?> ShowAddAccessRuleAsync()
    {
        AddAccessRuleDialogViewModel vm = new();
        AddAccessRuleDialog dialog = new(RequireXamlRoot(), vm);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? vm.BuildInput() : null;
    }

    public async Task<QuickHostResult?> ShowQuickHostAsync(string defaultProtocol)
    {
        QuickHostDialogViewModel vm = new(defaultProtocol);
        QuickHostDialog dialog = new(RequireXamlRoot(), vm);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? vm.BuildResult() : null;
    }

    public async Task<ConnectTunnelResult?> ShowConnectTunnelAsync(
        string? defaultTunnelId = null,
        string? defaultClusterId = null)
    {
        ConnectTunnelDialogViewModel vm = new(defaultTunnelId, defaultClusterId);
        ConnectTunnelDialog dialog = new(RequireXamlRoot(), vm);
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? vm.BuildResult() : null;
    }

    public async Task<string[]?> ShowMintTokenScopesAsync()
    {
        CheckBox connectCb = new() { Content = "connect", IsChecked = true };
        CheckBox hostCb = new() { Content = "host" };
        CheckBox inspectCb = new() { Content = "inspect" };
        ContentDialog dialog = new()
        {
            XamlRoot = RequireXamlRoot(),
            Title = "Mint Tunnel Access Token",
            PrimaryButtonText = "Generate & Copy",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 8,
                Children = { connectCb, hostCb, inspectCb },
            },
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return null;
        }

        List<string> scopes = [];
        if (connectCb.IsChecked == true) scopes.Add(TunnelAccessScopes.Connect);
        if (hostCb.IsChecked == true) scopes.Add(TunnelAccessScopes.Host);
        if (inspectCb.IsChecked == true) scopes.Add(TunnelAccessScopes.Inspect);
        if (scopes.Count == 0) scopes.Add(TunnelAccessScopes.Connect);
        return scopes.ToArray();
    }

    public async Task<string?> ShowAccessTokenInputAsync()
    {
        InfoBar validationBar = new()
        {
            Severity = InfoBarSeverity.Error,
            IsClosable = false,
            IsOpen = false,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetLiveSetting(validationBar, AutomationLiveSetting.Assertive);

        PasswordBox tokenBox = new()
        {
            Header = "Access token (tunnel JWT, Entra JWT, or GitHub token)",
            PlaceholderText = "Paste access token",
            PasswordRevealMode = PasswordRevealMode.Peek,
        };

        ContentDialog dialog = new()
        {
            XamlRoot = RequireXamlRoot(),
            Title = "Sign in with Access Token",
            PrimaryButtonText = "Apply",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Content = new StackPanel
            {
                Spacing = 12,
                MinWidth = 400,
                Children = { validationBar, tokenBox },
            },
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(tokenBox.Password))
            {
                validationBar.Message = "Enter an access token before applying.";
                validationBar.IsOpen = true;
                validationBar.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(tokenBox.Password)
            ? tokenBox.Password.Trim()
            : null;
    }

    public async Task<SshConfigSaveResult?> ShowSshConfigPreviewAsync(
        string defaultHostAlias,
        string tunnelTarget,
        ushort port,
        string configFilePath,
        string? executablePath = null,
        int? connectTimeoutSeconds = null)
    {
        SshConfigDialogViewModel vm = new(
            dtsshService,
            defaultHostAlias,
            tunnelTarget,
            port,
            configFilePath,
            executablePath,
            connectTimeoutSeconds);
        SshConfigDialog dialog = new(RequireXamlRoot(), vm);
        ContentDialogResult res = await dialog.ShowAsync();
        return res switch
        {
            ContentDialogResult.Primary => vm.BuildResult(copyOnly: false),
            ContentDialogResult.Secondary => vm.BuildResult(copyOnly: true),
            _ => null,
        };
    }

    public async Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm")
    {
        ContentDialog confirm = new()
        {
            XamlRoot = RequireXamlRoot(),
            Title = title,
            Content = message,
            PrimaryButtonText = primaryButtonText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };

        return await confirm.ShowAsync() == ContentDialogResult.Primary;
    }
}
