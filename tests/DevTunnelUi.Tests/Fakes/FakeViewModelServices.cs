using System.Net.Http.Headers;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Tests.Fakes;

internal sealed class FakeAuthService : IDevTunnelAuthService
{
    public AccountInfo CurrentAccount { get; set; } = new()
    {
        Provider = AuthProviderKind.Microsoft,
        Status = AuthTokenStatus.Valid,
        Username = "alice@contoso.com",
        AccessToken = "test-token",
    };

    public DevTunnelEnvironment CurrentEnvironment { get; private set; } = DevTunnelEnvironment.Production;
    public bool ShareCliTokenCache { get; private set; } = true;
    public bool AllowPlaintextTokenCache { get; private set; }
    public string? TokenCacheStatusNotice { get; set; }
    public Func<DeviceCodeCallback?, CancellationToken, Task<AccountInfo>>? OnSignInMicrosoft { get; set; }
    public int SignOutCalls { get; private set; }

    public event EventHandler<AccountInfo>? AccountChanged;

    public void Configure(DevTunnelEnvironment environment, bool shareCliTokenCache, bool allowPlaintextTokenCache = false)
    {
        CurrentEnvironment = environment;
        ShareCliTokenCache = shareCliTokenCache;
        AllowPlaintextTokenCache = allowPlaintextTokenCache;
    }

    public Task<AccountInfo> RefreshCurrentAccountAsync(CancellationToken cancellationToken = default)
    {
        AccountChanged?.Invoke(this, CurrentAccount);
        return Task.FromResult(CurrentAccount);
    }

    public Task<AuthenticationHeaderValue?> GetAuthorizationHeaderAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<AuthenticationHeaderValue?>(
            CurrentAccount.IsSignedIn ? new AuthenticationHeaderValue("Bearer", CurrentAccount.AccessToken) : null);

    public async Task<AccountInfo> SignInMicrosoftAsync(
        DeviceCodeCallback? deviceCodeCallback = null,
        bool preferDeviceCode = false,
        CancellationToken cancellationToken = default)
    {
        if (OnSignInMicrosoft is not null)
        {
            CurrentAccount = await OnSignInMicrosoft(deviceCodeCallback, cancellationToken);
        }

        AccountChanged?.Invoke(this, CurrentAccount);
        return CurrentAccount;
    }

    public Task<AccountInfo> SignInGitHubAsync(DeviceCodeCallback deviceCodeCallback, CancellationToken cancellationToken = default) =>
        SignInMicrosoftAsync(deviceCodeCallback, preferDeviceCode: true, cancellationToken);

    public Task<AccountInfo> SignInWithAccessTokenAsync(string accessToken, CancellationToken cancellationToken = default)
    {
        CurrentAccount = new AccountInfo
        {
            Provider = AuthProviderKind.TunnelToken,
            Status = AuthTokenStatus.Valid,
            Username = "Tunnel Token",
            AccessToken = accessToken,
        };
        AccountChanged?.Invoke(this, CurrentAccount);
        return Task.FromResult(CurrentAccount);
    }

    public Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        SignOutCalls++;
        CurrentAccount = AccountInfo.SignedOut;
        AccountChanged?.Invoke(this, CurrentAccount);
        return Task.CompletedTask;
    }
}

internal sealed class InMemorySettingsStore : IAppSettingsStore
{
    public string FilePath => "memory://settings.json";
    public AppSettings Current { get; private set; } = new();
    public int SaveCount { get; private set; }
    public event EventHandler<AppSettings>? SettingsChanged;

    public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Current);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        Current = settings;
        SaveCount++;
        SettingsChanged?.Invoke(this, settings);
        return Task.CompletedTask;
    }
}

internal sealed class FakeClipboardLauncher : IClipboardLauncher
{
    public List<string> CopiedTexts { get; } = [];
    public List<string> OpenedUrls { get; } = [];

    public void CopyText(string? text)
    {
        if (!string.IsNullOrEmpty(text)) CopiedTexts.Add(text);
    }

    public void OpenUrl(string? url)
    {
        if (!string.IsNullOrEmpty(url)) OpenedUrls.Add(url);
    }
}

internal sealed class FakeStartupTaskService : IStartupTaskService
{
    public StartupTaskStatusInfo Status { get; set; } = new(true, false, "Disabled");

    public Task<StartupTaskStatusInfo> GetStatusAsync() => Task.FromResult(Status);

    public Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable)
    {
        Status = new StartupTaskStatusInfo(true, enable, enable ? "Enabled" : "Disabled");
        return Task.FromResult(Status);
    }
}

internal sealed class FakeAppInfoProvider : IAppInfoProvider
{
    public string AppVersion { get; set; } = "1.2.3.4";
    public string? ThirdPartyNoticesFilePath { get; set; }
}

internal sealed class FakeDialogService : IDialogService
{
    public CreateTunnelRequest? NextCreateTunnel { get; set; }
    public UpsertPortRequest? NextUpsertPort { get; set; }
    public AccessRuleInput? NextAccessRule { get; set; }
    public QuickHostResult? NextQuickHost { get; set; }
    public ConnectTunnelResult? NextConnect { get; set; }
    public string[]? NextMintScopes { get; set; }
    public string? NextAccessToken { get; set; }
    public SshConfigSaveResult? NextSshConfigSave { get; set; }
    public bool NextConfirm { get; set; } = true;

    public Task<CreateTunnelRequest?> ShowCreateTunnelAsync(IReadOnlyList<ClusterDetails> clusters, string? recommendedClusterId, string defaultProtocol) =>
        Task.FromResult(NextCreateTunnel);

    public Task<UpsertPortRequest?> ShowUpsertPortAsync(TunnelPort? existing, string defaultProtocol) =>
        Task.FromResult(NextUpsertPort);

    public Task<AccessRuleInput?> ShowAddAccessRuleAsync() =>
        Task.FromResult(NextAccessRule);

    public Task<QuickHostResult?> ShowQuickHostAsync(string defaultProtocol) =>
        Task.FromResult(NextQuickHost);

    public Task<ConnectTunnelResult?> ShowConnectTunnelAsync(string? defaultTunnelId = null, string? defaultClusterId = null) =>
        Task.FromResult(NextConnect);

    public Task<string[]?> ShowMintTokenScopesAsync() =>
        Task.FromResult(NextMintScopes);

    public Task<string?> ShowAccessTokenInputAsync() =>
        Task.FromResult(NextAccessToken);

    public Task<SshConfigSaveResult?> ShowSshConfigPreviewAsync(
        string defaultHostAlias,
        string tunnelTarget,
        ushort port,
        string configFilePath,
        string? executablePath = null,
        int? connectTimeoutSeconds = null) =>
        Task.FromResult(NextSshConfigSave);

    public Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm") =>
        Task.FromResult(NextConfirm);
}
