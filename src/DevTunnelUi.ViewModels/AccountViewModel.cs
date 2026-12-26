using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;

namespace DevTunnelUi.ViewModels;

public sealed partial class AccountViewModel : ObservableObject
{
    private readonly DevTunnelEnvironment[] environmentValues;
    private readonly bool allowNonProductionEnvironments;
    private readonly IDevTunnelAuthService authService;
    private readonly IAppSettingsStore settingsStore;
    private readonly IDialogService dialogService;
    private readonly IClipboardLauncher clipboard;
    private readonly IUiDispatcher dispatcher;
    private readonly IMessenger messenger;

    private bool suppressEnvChange;
    private bool subscribed;

    public AccountViewModel(
        IDevTunnelAuthService authService,
        IAppSettingsStore settingsStore,
        IDialogService dialogService,
        IClipboardLauncher clipboard,
        IUiDispatcher dispatcher,
        IMessenger messenger,
        bool? allowNonProductionEnvironments = null)
    {
        this.authService = authService;
        this.settingsStore = settingsStore;
        this.dialogService = dialogService;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.messenger = messenger;
        this.allowNonProductionEnvironments = allowNonProductionEnvironments
            ?? DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled();

        environmentValues = [.. DevTunnelEnvironmentPolicy.GetAvailableEnvironments(this.allowNonProductionEnvironments)];
        EnvironmentChoices = environmentValues
            .Select(e => e switch
            {
                DevTunnelEnvironment.Production => "Production (global.rel.tunnels.api.visualstudio.com)",
                DevTunnelEnvironment.Staging => "Staging / PPE",
                DevTunnelEnvironment.Development => "Development",
                _ => e.ToDisplayName(),
            })
            .ToArray();
        ShowEnvironmentSelector = environmentValues.Length > 1;

        ProviderText = string.Empty;
        UsernameText = "Not signed in";
        TenantText = "Tenant: —";
        ExpirationText = "Token expiration: —";
        CachePathText = string.Empty;
        ServiceUriText = string.Empty;
        DeviceCodeMessage = string.Empty;
        DeviceCodeValue = string.Empty;
        DeviceCodeVerificationUrl = string.Empty;

        SyncEnvironmentFromService();
        RenderAccount(authService.CurrentAccount);
    }

    public IReadOnlyList<string> EnvironmentChoices { get; }

    public bool ShowEnvironmentSelector { get; }

    [ObservableProperty]
    public partial string ProviderText { get; set; }

    [ObservableProperty]
    public partial string UsernameText { get; set; }

    [ObservableProperty]
    public partial string TenantText { get; set; }

    [ObservableProperty]
    public partial string ExpirationText { get; set; }

    [ObservableProperty]
    public partial string CachePathText { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand))]
    public partial bool CanSignOut { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial int SelectedEnvironmentIndex { get; set; }

    [ObservableProperty]
    public partial string ServiceUriText { get; set; }

    [ObservableProperty]
    public partial bool IsDeviceCodeVisible { get; set; }

    [ObservableProperty]
    public partial string DeviceCodeMessage { get; set; }

    [ObservableProperty]
    public partial string DeviceCodeValue { get; set; }

    [ObservableProperty]
    public partial string DeviceCodeVerificationUrl { get; set; }

    public void Activate()
    {
        if (!subscribed)
        {
            authService.AccountChanged += OnAccountChanged;
            subscribed = true;
        }

        SyncEnvironmentFromService();
        RenderAccount(authService.CurrentAccount);
    }

    public void Deactivate()
    {
        if (subscribed)
        {
            authService.AccountChanged -= OnAccountChanged;
            subscribed = false;
        }

        CancelActiveSignIn();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private Task SignInMicrosoftAsync(CancellationToken cancellationToken) =>
        RunSignInAsync(ct => authService.SignInMicrosoftAsync(ShowDeviceCodePromptAsync, preferDeviceCode: false, ct), cancellationToken);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task SignInMicrosoftDeviceCodeAsync(CancellationToken cancellationToken) =>
        RunSignInAsync(ct => authService.SignInMicrosoftAsync(ShowDeviceCodePromptAsync, preferDeviceCode: true, ct), cancellationToken);

    [RelayCommand(IncludeCancelCommand = true)]
    private Task SignInGitHubAsync(CancellationToken cancellationToken) =>
        RunSignInAsync(ct => authService.SignInGitHubAsync(ShowDeviceCodePromptAsync, ct), cancellationToken);

    [RelayCommand]
    public void CancelActiveSignIn()
    {
        SignInMicrosoftCancelCommand.Execute(null);
        SignInMicrosoftDeviceCodeCancelCommand.Execute(null);
        SignInGitHubCancelCommand.Execute(null);
    }

    [RelayCommand]
    private async Task SignInWithTokenAsync()
    {
        string? token = await dialogService.ShowAccessTokenInputAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        try
        {
            AccountInfo acct = await authService.SignInWithAccessTokenAsync(token);
            messenger.Send(new BannerMessage("Token applied", acct.Username ?? acct.ProviderDisplayName, BannerSeverity.Success));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Invalid token", ex.Message, BannerSeverity.Error));
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            await authService.RefreshCurrentAccountAsync();
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Refresh failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private async Task SignOutAsync()
    {
        IsBusy = true;
        try
        {
            await authService.SignOutAsync();
            messenger.Send(new BannerMessage("Signed out", "Token cache cleared.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Sign-out failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopyDeviceCode()
    {
        if (!string.IsNullOrWhiteSpace(DeviceCodeValue))
        {
            clipboard.CopyText(DeviceCodeValue);
            messenger.Send(new BannerMessage("Copied device code", DeviceCodeValue, BannerSeverity.Success));
        }
    }

    [RelayCommand]
    private void OpenDeviceCodeUrl()
    {
        if (!string.IsNullOrWhiteSpace(DeviceCodeVerificationUrl))
        {
            clipboard.OpenUrl(DeviceCodeVerificationUrl);
        }
    }

    partial void OnSelectedEnvironmentIndexChanged(int value)
    {
        if (suppressEnvChange || value < 0 || value >= environmentValues.Length)
        {
            return;
        }

        _ = SwitchEnvironmentAsync(environmentValues[value]);
    }

    public async Task SwitchEnvironmentAsync(DevTunnelEnvironment environment)
    {
        DevTunnelEnvironment effective = DevTunnelEnvironmentPolicy.Normalize(environment, allowNonProductionEnvironments);
        authService.Configure(effective, settingsStore.Current.ShareCliTokenCache, settingsStore.Current.AllowPlaintextTokenCache);
        AppSettings updated = settingsStore.Current with { Environment = effective };
        await settingsStore.SaveAsync(updated);
        messenger.Send(new SettingsChangedMessage(updated));
        ServiceUriText = $"Endpoint: {effective.GetServiceProperties().ServiceUri}";
        await authService.RefreshCurrentAccountAsync();
    }

    private async Task RunSignInAsync(
        Func<CancellationToken, Task<AccountInfo>> action,
        CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            AccountInfo account = await action(cancellationToken);
            messenger.Send(new BannerMessage("Signed in", $"{account.Username} ({account.ProviderDisplayName})", BannerSeverity.Success));
        }
        catch (OperationCanceledException)
        {
            messenger.Send(new BannerMessage("Sign-in canceled", "Authentication was canceled.", BannerSeverity.Informational));
        }
        catch (Exception ex)
        {
            messenger.Send(new BannerMessage("Sign-in failed", ex.Message, BannerSeverity.Error));
        }
        finally
        {
            IsBusy = false;
            HideDeviceCodePrompt();
        }
    }

    private Task ShowDeviceCodePromptAsync(DeviceCodePromptInfo prompt, CancellationToken cancellationToken)
    {
        dispatcher.TryEnqueue(() =>
        {
            DeviceCodeMessage = prompt.Message;
            DeviceCodeValue = prompt.UserCode ?? string.Empty;
            DeviceCodeVerificationUrl = prompt.VerificationUrl;
            IsDeviceCodeVisible = true;
        });
        return Task.CompletedTask;
    }

    private void HideDeviceCodePrompt()
    {
        IsDeviceCodeVisible = false;
        DeviceCodeMessage = string.Empty;
        DeviceCodeValue = string.Empty;
        DeviceCodeVerificationUrl = string.Empty;
    }

    private void OnAccountChanged(object? sender, AccountInfo e) =>
        dispatcher.TryEnqueue(() => RenderAccount(e));

    private void SyncEnvironmentFromService()
    {
        suppressEnvChange = true;
        try
        {
            DevTunnelEnvironment effective = DevTunnelEnvironmentPolicy.Normalize(
                authService.CurrentEnvironment,
                allowNonProductionEnvironments);
            int idx = Array.IndexOf(environmentValues, effective);
            SelectedEnvironmentIndex = idx >= 0 ? idx : 0;
            ServiceUriText = $"Endpoint: {effective.GetServiceProperties().ServiceUri}";
        }
        finally
        {
            suppressEnvChange = false;
        }
    }

    private void RenderAccount(AccountInfo account)
    {
        ProviderText = $"Provider: {account.ProviderDisplayName} ({account.Status})";
        UsernameText = string.IsNullOrWhiteSpace(account.Username) ? "Not signed in" : account.Username;
        TenantText = string.IsNullOrWhiteSpace(account.TenantId)
            ? "Tenant: —"
            : $"Tenant: {account.TenantId}  ·  Object ID: {account.ObjectId ?? "—"}";
        ExpirationText = account.ExpiresAt is { } exp
            ? $"Token expires: {exp.ToLocalTime():G}"
            : "Token expiration: —";
        CachePathText = $"Cache ({(authService.ShareCliTokenCache ? "shared with devtunnel CLI" : "app-isolated")}): {account.TokenCachePath ?? "—"}";
        CanSignOut = account.Provider != AuthProviderKind.None;
    }
}
