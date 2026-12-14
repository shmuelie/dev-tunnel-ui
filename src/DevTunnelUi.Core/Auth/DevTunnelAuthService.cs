using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Management;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace DevTunnelUi.Core.Auth;

public sealed class DevTunnelAuthService : IDevTunnelAuthService
{
    /// <summary>
    /// Same Entra public client ID used by devtunnel.exe so MSAL DPAPI caches interoperate seamlessly.
    /// </summary>
    public const string DefaultEntraClientAppId = "c0df98ca-23b4-4bce-bb9f-72039b28d3a5";

    private const string EntraClientName = "Dev-Tunnels-Service-CLI";

    private readonly IWindowHandleProvider windowHandleProvider;
    private readonly TokenCachePathResolver pathResolver;
    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly GitHubDeviceFlowClient gitHubClient;
    private readonly SemaphoreSlim authGate = new(1, 1);

    private string? directAccessToken;

    public DevTunnelAuthService(
        IWindowHandleProvider windowHandleProvider,
        TokenCachePathResolver pathResolver,
        TraceSourceRingBuffer traceBuffer,
        HttpClient? gitHubHttpClient = null)
    {
        this.windowHandleProvider = windowHandleProvider;
        this.pathResolver = pathResolver;
        this.traceBuffer = traceBuffer;
        gitHubClient = new GitHubDeviceFlowClient(gitHubHttpClient);
    }

    public AccountInfo CurrentAccount { get; private set; } = AccountInfo.SignedOut;
    public DevTunnelEnvironment CurrentEnvironment { get; private set; } = DevTunnelEnvironment.Production;
    public bool ShareCliTokenCache { get; private set; } = true;

    public event EventHandler<AccountInfo>? AccountChanged;

    public void Configure(DevTunnelEnvironment environment, bool shareCliTokenCache)
    {
        bool changed = CurrentEnvironment != environment || ShareCliTokenCache != shareCliTokenCache;
        CurrentEnvironment = environment;
        ShareCliTokenCache = shareCliTokenCache;
        if (changed)
        {
            traceBuffer.Log(
                TraceEventType.Information,
                "Auth",
                $"Configured environment={environment.ToCliName()}, shareCliCache={shareCliTokenCache}");
        }
    }

    public async Task<AccountInfo> RefreshCurrentAccountAsync(CancellationToken cancellationToken = default)
    {
        await authGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(directAccessToken))
            {
                AccountInfo direct = BuildDirectTokenAccount(directAccessToken);
                SetAccount(direct);
                return direct;
            }

            // 1. Check cached GitHub token (app-owned DPAPI file).
            string ghPath = pathResolver.GetGitHubTokenFilePath(CurrentEnvironment);
            CachedGitHubToken? cachedGitHub = GitHubDeviceFlowClient.TryLoadProtected(ghPath);
            if (cachedGitHub is not null && !string.IsNullOrWhiteSpace(cachedGitHub.AccessToken))
            {
                AccountInfo ghAccount = new()
                {
                    Provider = AuthProviderKind.GitHub,
                    Status = AuthTokenStatus.Valid,
                    Username = cachedGitHub.Username,
                    AccessToken = cachedGitHub.AccessToken,
                    TokenCachePath = ghPath,
                };
                SetAccount(ghAccount);
                return ghAccount;
            }

            // 2. Check MSAL DPAPI cache (matches devtunnel.exe: non-broker first, then WAM broker).
            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            string[] scopes = CurrentEnvironment.GetEntraScopes();
            IPublicClientApplication app = BuildEntraClientApp(enableBroker: false);
            MsalCacheHelper cacheHelper = await CreateMsalCacheHelperAsync(cachePath).ConfigureAwait(false);
            cacheHelper.RegisterCache(app.UserTokenCache);

            IAccount? account = (await app.GetAccountsAsync().ConfigureAwait(false)).FirstOrDefault();
            if (account is null)
            {
                app = BuildEntraClientApp(enableBroker: true);
                cacheHelper.RegisterCache(app.UserTokenCache);
                account = (await app.GetAccountsAsync().ConfigureAwait(false)).FirstOrDefault();
            }

            if (account is null)
            {
                AccountInfo signedOut = AccountInfo.SignedOut with { TokenCachePath = cachePath };
                SetAccount(signedOut);
                return signedOut;
            }

            try
            {
                AuthenticationResult result = await app
                    .AcquireTokenSilent(scopes, account)
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);

                AccountInfo valid = ToMicrosoftAccount(result, cachePath);
                SetAccount(valid);
                return valid;
            }
            catch (MsalUiRequiredException ex)
            {
                traceBuffer.Log(TraceEventType.Warning, "Auth", $"Silent Microsoft token acquisition requires sign-in: {ex.Message}");
                AccountInfo expired = new()
                {
                    Provider = AuthProviderKind.Microsoft,
                    Status = AuthTokenStatus.Expired,
                    Username = account.Username,
                    TenantId = account.HomeAccountId?.TenantId,
                    ObjectId = account.HomeAccountId?.ObjectId,
                    TokenCachePath = cachePath,
                };
                SetAccount(expired);
                return expired;
            }
        }
        finally
        {
            authGate.Release();
        }
    }

    public async Task<AuthenticationHeaderValue?> GetAuthorizationHeaderAsync(CancellationToken cancellationToken = default)
    {
        AccountInfo account = CurrentAccount;
        bool needsRefresh = !account.IsSignedIn
            || (account.ExpiresAt is { } exp && exp <= DateTimeOffset.UtcNow.AddMinutes(2));

        if (needsRefresh)
        {
            account = await RefreshCurrentAccountAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!account.IsSignedIn || string.IsNullOrWhiteSpace(account.AuthenticationScheme) || string.IsNullOrWhiteSpace(account.AccessToken))
        {
            return null;
        }

        return new AuthenticationHeaderValue(account.AuthenticationScheme, account.AccessToken);
    }

    public async Task<AccountInfo> SignInMicrosoftAsync(
        DeviceCodeCallback? deviceCodeCallback = null,
        bool preferDeviceCode = false,
        CancellationToken cancellationToken = default)
    {
        await authGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            directAccessToken = null;
            GitHubDeviceFlowClient.DeleteProtected(pathResolver.GetGitHubTokenFilePath(CurrentEnvironment));

            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            string[] scopes = CurrentEnvironment.GetEntraScopes();
            MsalCacheHelper cacheHelper = await CreateMsalCacheHelperAsync(cachePath).ConfigureAwait(false);

            AuthenticationResult? authResult = null;
            if (!preferDeviceCode)
            {
                nint hwnd = windowHandleProvider.GetWindowHandle();
                bool useBroker = hwnd != nint.Zero;
                IPublicClientApplication app = BuildEntraClientApp(enableBroker: useBroker);
                cacheHelper.RegisterCache(app.UserTokenCache);

                try
                {
                    traceBuffer.Log(TraceEventType.Information, "Auth", $"Starting interactive Microsoft sign-in (WAM broker={useBroker}).");
                    authResult = await app
                        .AcquireTokenInteractive(scopes)
                        .WithSystemWebViewOptions(new SystemWebViewOptions
                        {
                            HtmlMessageSuccess = "<html><body><h2>DevTunnel UI sign-in succeeded</h2><p>You may close this tab and return to DevTunnel UI.</p></body></html>",
                            HtmlMessageError = "<html><body><h2>DevTunnel UI sign-in failed</h2><p>Check the application for details.</p></body></html>",
                        })
                        .ExecuteAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
                {
                    throw new OperationCanceledException("Microsoft sign-in was canceled.", ex);
                }
                catch (Exception ex) when (ex is MsalClientException or PlatformNotSupportedException)
                {
                    traceBuffer.Log(TraceEventType.Warning, "Auth", $"Interactive WAM/browser sign-in failed ({ex.Message}); attempting fallback.");
                    if (useBroker)
                    {
                        // Retry with system browser (non-broker) before falling back to device code.
                        IPublicClientApplication browserApp = BuildEntraClientApp(enableBroker: false);
                        cacheHelper.RegisterCache(browserApp.UserTokenCache);
                        try
                        {
                            authResult = await browserApp
                                .AcquireTokenInteractive(scopes)
                                .ExecuteAsync(cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (Exception browserEx) when (browserEx is MsalClientException or PlatformNotSupportedException)
                        {
                            traceBuffer.Log(TraceEventType.Warning, "Auth", $"Browser sign-in fallback failed: {browserEx.Message}");
                            if (deviceCodeCallback is null)
                            {
                                throw;
                            }
                        }
                    }
                    else if (deviceCodeCallback is null)
                    {
                        throw;
                    }
                }
            }

            if (authResult is null)
            {
                if (deviceCodeCallback is null)
                {
                    throw new InvalidOperationException("Device code sign-in requires a callback handler.");
                }

                IPublicClientApplication dcApp = BuildEntraClientApp(enableBroker: false);
                cacheHelper.RegisterCache(dcApp.UserTokenCache);
                authResult = await dcApp
                    .AcquireTokenWithDeviceCode(scopes, async dc =>
                    {
                        DeviceCodePromptInfo prompt = new(dc.Message, dc.VerificationUrl, dc.UserCode);
                        await deviceCodeCallback(prompt, cancellationToken).ConfigureAwait(false);
                    })
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            AccountInfo signedIn = ToMicrosoftAccount(authResult, cachePath);
            SetAccount(signedIn);
            traceBuffer.Log(TraceEventType.Information, "Auth", $"Signed in as {signedIn.Username} (Microsoft).");
            return signedIn;
        }
        finally
        {
            authGate.Release();
        }
    }

    public async Task<AccountInfo> SignInGitHubAsync(
        DeviceCodeCallback deviceCodeCallback,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(deviceCodeCallback);

        await authGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            directAccessToken = null;
            string clientId = CurrentEnvironment.GetServiceProperties().GitHubAppClientId;
            traceBuffer.Log(TraceEventType.Information, "Auth", "Starting GitHub device-code sign-in.");

            CachedGitHubToken token = await gitHubClient
                .SignInAsync(clientId, deviceCodeCallback, cancellationToken)
                .ConfigureAwait(false);

            string ghPath = pathResolver.GetGitHubTokenFilePath(CurrentEnvironment);
            GitHubDeviceFlowClient.SaveProtected(ghPath, token);

            AccountInfo account = new()
            {
                Provider = AuthProviderKind.GitHub,
                Status = AuthTokenStatus.Valid,
                Username = token.Username,
                AccessToken = token.AccessToken,
                TokenCachePath = ghPath,
            };
            SetAccount(account);
            traceBuffer.Log(TraceEventType.Information, "Auth", $"Signed in as {account.Username} (GitHub).");
            return account;
        }
        finally
        {
            authGate.Release();
        }
    }

    public Task<AccountInfo> SignInWithAccessTokenAsync(
        string accessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        directAccessToken = accessToken.Trim();
        AccountInfo account = BuildDirectTokenAccount(directAccessToken);
        SetAccount(account);
        traceBuffer.Log(TraceEventType.Information, "Auth", $"Configured direct {account.ProviderDisplayName} token.");
        return Task.FromResult(account);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        await authGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            directAccessToken = null;

            string ghPath = pathResolver.GetGitHubTokenFilePath(CurrentEnvironment);
            GitHubDeviceFlowClient.DeleteProtected(ghPath);

            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            MsalCacheHelper cacheHelper = await CreateMsalCacheHelperAsync(cachePath).ConfigureAwait(false);

            foreach (bool broker in new[] { false, true })
            {
                IPublicClientApplication app = BuildEntraClientApp(enableBroker: broker);
                cacheHelper.RegisterCache(app.UserTokenCache);
                foreach (IAccount account in await app.GetAccountsAsync().ConfigureAwait(false))
                {
                    await app.RemoveAsync(account).ConfigureAwait(false);
                }
            }

            cacheHelper.SaveUnencryptedTokenCache([]);
            SetAccount(AccountInfo.SignedOut with { TokenCachePath = cachePath });
            traceBuffer.Log(TraceEventType.Information, "Auth", "Signed out and cleared token cache.");
        }
        finally
        {
            authGate.Release();
        }
    }

    internal static AccountInfo BuildDirectTokenAccount(string token)
    {
        string trimmed = token.Trim();
        if (trimmed.StartsWith("gh", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4 && trimmed[3] == '_')
        {
            return new AccountInfo
            {
                Provider = AuthProviderKind.GitHub,
                Status = AuthTokenStatus.Unknown,
                Username = "GitHub Token",
                AccessToken = trimmed,
            };
        }

        if (TunnelAccessTokenProperties.TryParse(trimmed) is { } props
            && !string.IsNullOrWhiteSpace(props.TunnelId))
        {
            return new AccountInfo
            {
                Provider = AuthProviderKind.TunnelToken,
                Status = props.Expiration is { } exp && exp < DateTime.UtcNow
                    ? AuthTokenStatus.Expired
                    : AuthTokenStatus.Valid,
                Username = $"Tunnel {props.TunnelId} ({string.Join(", ", props.Scopes ?? [])})",
                AccessToken = trimmed,
                ExpiresAt = props.Expiration is { } e ? new DateTimeOffset(DateTime.SpecifyKind(e, DateTimeKind.Utc)) : null,
            };
        }

        return new AccountInfo
        {
            Provider = AuthProviderKind.Microsoft,
            Status = AuthTokenStatus.Unknown,
            Username = "Access Token",
            AccessToken = trimmed,
        };
    }

    private IPublicClientApplication BuildEntraClientApp(bool enableBroker)
    {
        string clientId = Environment.GetEnvironmentVariable("DEVTUNNELS_CLIENT_APPID") ?? DefaultEntraClientAppId;
        string? tenantId = Environment.GetEnvironmentVariable("DEVTUNNELS_TENANTID");
        string clientVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "0.1.0.0";

        PublicClientApplicationOptions options = new()
        {
            LogLevel = LogLevel.Warning,
            ClientId = clientId,
            ClientName = EntraClientName,
            ClientVersion = clientVersion,
            AzureCloudInstance = AzureCloudInstance.AzurePublic,
            RedirectUri = "http://localhost",
        };

        if (!string.IsNullOrWhiteSpace(tenantId))
        {
            options.TenantId = tenantId;
        }
        else
        {
            options.AadAuthorityAudience = AadAuthorityAudience.AzureAdAndPersonalMicrosoftAccount;
        }

        PublicClientApplicationBuilder builder = PublicClientApplicationBuilder
            .CreateWithApplicationOptions(options)
            .WithLogging((level, message, containsPii) =>
            {
                if (!containsPii && !string.IsNullOrWhiteSpace(message))
                {
                    TraceEventType traceLevel = level switch
                    {
                        LogLevel.Error => TraceEventType.Error,
                        LogLevel.Warning => TraceEventType.Warning,
                        _ => TraceEventType.Verbose,
                    };
                    traceBuffer.Log(traceLevel, "MSAL", message);
                }
            });

        builder = builder.WithParentActivityOrWindow(() => windowHandleProvider.GetWindowHandle());

        if (enableBroker)
        {
            BrokerOptions brokerOptions = new(BrokerOptions.OperatingSystems.Windows)
            {
                Title = "Dev Tunnels",
                ListOperatingSystemAccounts = false,
            };
            builder = builder.WithBroker(brokerOptions);
        }

        return builder.Build();
    }

    private static async Task<MsalCacheHelper> CreateMsalCacheHelperAsync(string cacheFilePath)
    {
        string directory = Path.GetDirectoryName(cacheFilePath)
            ?? throw new InvalidOperationException("Invalid token cache path.");
        string fileName = Path.GetFileName(cacheFilePath);
        Directory.CreateDirectory(directory);

        StorageCreationProperties storageProperties = new StorageCreationPropertiesBuilder(fileName, directory).Build();
        return await MsalCacheHelper.CreateAsync(storageProperties).ConfigureAwait(false);
    }

    private static AccountInfo ToMicrosoftAccount(AuthenticationResult result, string cachePath) => new()
    {
        Provider = AuthProviderKind.Microsoft,
        Status = AuthTokenStatus.Valid,
        Username = result.Account?.Username ?? result.UniqueId,
        TenantId = result.TenantId ?? result.Account?.HomeAccountId?.TenantId,
        ObjectId = result.Account?.HomeAccountId?.ObjectId ?? result.UniqueId,
        AccessToken = result.AccessToken,
        ExpiresAt = result.ExpiresOn,
        TokenCachePath = cachePath,
    };

    private void SetAccount(AccountInfo account)
    {
        CurrentAccount = account;
        AccountChanged?.Invoke(this, account);
    }
}
