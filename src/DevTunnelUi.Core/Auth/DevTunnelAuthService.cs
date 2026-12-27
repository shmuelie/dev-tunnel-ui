using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using Microsoft.DevTunnels.Management;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace DevTunnelUi.Core.Auth;

public sealed class DevTunnelAuthService : IDevTunnelAuthService
{
    /// <summary>
    /// Same Entra public client ID used by devtunnel CLI so MSAL caches interoperate seamlessly.
    /// </summary>
    public const string DefaultEntraClientAppId = "c0df98ca-23b4-4bce-bb9f-72039b28d3a5";

    private const string EntraClientName = "Dev-Tunnels-Service-CLI";

    private readonly IWindowHandleProvider windowHandleProvider;
    private readonly TokenCachePathResolver pathResolver;
    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly ITokenSecretStore secretStore;
    private readonly GitHubDeviceFlowClient gitHubClient;
    private readonly Func<bool> isHeadlessSession;
    private readonly SemaphoreSlim authGate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte[]> inMemoryMsalCaches = new(StringComparer.Ordinal);
    private readonly Lock fallbackMsalCacheLock = new();

    private string? directAccessToken;

    public DevTunnelAuthService(
        IWindowHandleProvider windowHandleProvider,
        TokenCachePathResolver pathResolver,
        TraceSourceRingBuffer traceBuffer,
        HttpClient? gitHubHttpClient = null,
        ITokenSecretStore? secretStore = null,
        Func<bool>? isHeadlessSession = null)
    {
        this.windowHandleProvider = windowHandleProvider;
        this.pathResolver = pathResolver;
        this.traceBuffer = traceBuffer;
        this.secretStore = secretStore ?? PlatformTokenSecretStore.Shared;
        gitHubClient = new GitHubDeviceFlowClient(gitHubHttpClient, this.secretStore);
        this.isHeadlessSession = isHeadlessSession ?? HeadlessEnvironmentDetector.IsHeadlessOrSshSession;
    }

    public AccountInfo CurrentAccount { get; private set; } = AccountInfo.SignedOut;
    public DevTunnelEnvironment CurrentEnvironment { get; private set; } = DevTunnelEnvironment.Production;
    public bool ShareCliTokenCache { get; private set; } = true;
    public bool AllowPlaintextTokenCache { get; private set; }
    public string? TokenCacheStatusNotice { get; private set; }

    public event EventHandler<AccountInfo>? AccountChanged;

    public void Configure(
        DevTunnelEnvironment environment,
        bool shareCliTokenCache,
        bool allowPlaintextTokenCache = false)
    {
        bool changed = CurrentEnvironment != environment
            || ShareCliTokenCache != shareCliTokenCache
            || AllowPlaintextTokenCache != allowPlaintextTokenCache;
        CurrentEnvironment = environment;
        ShareCliTokenCache = shareCliTokenCache;
        AllowPlaintextTokenCache = allowPlaintextTokenCache;
        if (changed)
        {
            traceBuffer.Log(
                TraceEventType.Information,
                "Auth",
                $"Configured environment={environment.ToCliName()}, shareCliCache={shareCliTokenCache}, allowPlaintextCache={allowPlaintextTokenCache}");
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

            // 1. Check cached GitHub token (OS secret store or session fallback).
            string ghPath = pathResolver.GetGitHubTokenFilePath(CurrentEnvironment);
            CachedGitHubToken? cachedGitHub = gitHubClient.TryLoadToken(ghPath, AllowPlaintextTokenCache);
            if (cachedGitHub is not null && !string.IsNullOrWhiteSpace(cachedGitHub.AccessToken))
            {
                TokenCacheStatusNotice = secretStore.StatusNotice;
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

            // 2. Check MSAL cache (non-broker first, then WAM broker on Windows).
            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            string[] scopes = CurrentEnvironment.GetEntraScopes();
            IPublicClientApplication app = BuildEntraClientApp(enableBroker: false);
            MsalCacheHelper? cacheHelper = await RegisterMsalCacheAsync(app, cachePath).ConfigureAwait(false);

            IAccount? account = (await app.GetAccountsAsync().ConfigureAwait(false)).FirstOrDefault();
            if (account is null && OperatingSystem.IsWindows())
            {
                app = BuildEntraClientApp(enableBroker: true);
                RegisterResolvedMsalCache(app, cacheHelper, cachePath);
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
            gitHubClient.DeleteToken(pathResolver.GetGitHubTokenFilePath(CurrentEnvironment));

            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            string[] scopes = CurrentEnvironment.GetEntraScopes();
            bool headless = isHeadlessSession();
            bool effectivePreferDeviceCode = preferDeviceCode || headless;

            if (!preferDeviceCode && headless)
            {
                traceBuffer.Log(TraceEventType.Information, "Auth", "Headless or SSH session detected; defaulting Microsoft sign-in to device-code flow.");
            }

            MsalCacheHelper? cacheHelper = null;
            bool cacheHelperInitialized = false;

            async Task<MsalCacheHelper?> EnsureAndRegisterCacheAsync(IPublicClientApplication targetApp)
            {
                if (!cacheHelperInitialized)
                {
                    cacheHelper = await RegisterMsalCacheAsync(targetApp, cachePath).ConfigureAwait(false);
                    cacheHelperInitialized = true;
                }
                else
                {
                    RegisterResolvedMsalCache(targetApp, cacheHelper, cachePath);
                }

                return cacheHelper;
            }

            AuthenticationResult? authResult = null;
            if (!effectivePreferDeviceCode)
            {
                nint hwnd = OperatingSystem.IsWindows() ? windowHandleProvider.GetWindowHandle() : nint.Zero;
                bool useBroker = OperatingSystem.IsWindows() && hwnd != nint.Zero;
                IPublicClientApplication app = BuildEntraClientApp(enableBroker: useBroker);
                await EnsureAndRegisterCacheAsync(app).ConfigureAwait(false);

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
                        await EnsureAndRegisterCacheAsync(browserApp).ConfigureAwait(false);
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
                await EnsureAndRegisterCacheAsync(dcApp).ConfigureAwait(false);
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
            gitHubClient.SaveToken(ghPath, token, AllowPlaintextTokenCache);
            TokenCacheStatusNotice = secretStore.StatusNotice;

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
            gitHubClient.DeleteToken(ghPath);

            string cachePath = pathResolver.GetMsalCacheFilePath(CurrentEnvironment, "microsoft", ShareCliTokenCache);
            bool[] brokerModes = OperatingSystem.IsWindows() ? [false, true] : [false];

            MsalCacheHelper? cacheHelper = null;
            bool cacheHelperInitialized = false;

            foreach (bool broker in brokerModes)
            {
                IPublicClientApplication app = BuildEntraClientApp(enableBroker: broker);
                if (!cacheHelperInitialized)
                {
                    cacheHelper = await RegisterMsalCacheAsync(app, cachePath).ConfigureAwait(false);
                    cacheHelperInitialized = true;
                }
                else
                {
                    RegisterResolvedMsalCache(app, cacheHelper, cachePath);
                }

                foreach (IAccount account in await app.GetAccountsAsync().ConfigureAwait(false))
                {
                    await app.RemoveAsync(account).ConfigureAwait(false);
                }
            }

            if (cacheHelper is not null)
            {
                cacheHelper.SaveUnencryptedTokenCache([]);
            }

            inMemoryMsalCaches.TryRemove(cachePath, out _);
            if (!OperatingSystem.IsWindows() && File.Exists(cachePath))
            {
                try
                {
                    File.Delete(cachePath);
                }
                catch
                {
                    // Best-effort cleanup of fallback cache file.
                }
            }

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

        if (OperatingSystem.IsWindows())
        {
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
        }

        return builder.Build();
    }

    private async Task<MsalCacheHelper?> RegisterMsalCacheAsync(IPublicClientApplication app, string cacheFilePath)
    {
        MsalCacheHelper? helper = await TryCreateOsMsalCacheHelperAsync(cacheFilePath).ConfigureAwait(false);
        RegisterResolvedMsalCache(app, helper, cacheFilePath);
        return helper;
    }

    private void RegisterResolvedMsalCache(IPublicClientApplication app, MsalCacheHelper? cacheHelper, string cacheFilePath)
    {
        if (cacheHelper is not null)
        {
            cacheHelper.RegisterCache(app.UserTokenCache);
            return;
        }

        RegisterFallbackMsalCache(app.UserTokenCache, cacheFilePath);
    }

    private async Task<MsalCacheHelper?> TryCreateOsMsalCacheHelperAsync(string cacheFilePath)
    {
        string directory = Path.GetDirectoryName(cacheFilePath)
            ?? throw new InvalidOperationException("Invalid token cache path.");
        string fileName = Path.GetFileName(cacheFilePath);
        SecureFileIO.EnsureDirectory(directory, restrictPermissions: !OperatingSystem.IsWindows());

        StorageCreationPropertiesBuilder builder = new(fileName, directory);

        if (OperatingSystem.IsMacOS())
        {
            builder = builder.WithMacKeyChain(
                serviceName: ShareCliTokenCache ? "Microsoft.DevTunnels" : "DevTunnelUi",
                accountName: fileName);
        }
        else if (OperatingSystem.IsLinux())
        {
            builder = builder.WithLinuxKeyring(
                schemaName: ShareCliTokenCache ? "com.microsoft.devtunnels.tokencache" : "com.shmuelie.devtunnelui.tokencache",
                collection: MsalCacheHelper.LinuxKeyRingDefaultCollection,
                secretLabel: "DevTunnel UI MSAL token cache",
                attribute1: new KeyValuePair<string, string>("Version", "1"),
                attribute2: new KeyValuePair<string, string>("ProductGroup", ShareCliTokenCache ? "DevTunnels" : "DevTunnelUi"));
        }

        StorageCreationProperties storageProperties = builder.Build();

        if (OperatingSystem.IsWindows())
        {
            TokenCacheStatusNotice = null;
            return await MsalCacheHelper.CreateAsync(storageProperties).ConfigureAwait(false);
        }

        try
        {
            MsalCacheHelper helper = await MsalCacheHelper.CreateAsync(storageProperties).ConfigureAwait(false);
            helper.VerifyPersistence();
            TokenCacheStatusNotice = null;
            return helper;
        }
        catch (Exception ex) when (ex is MsalCachePersistenceException or PlatformNotSupportedException or DllNotFoundException or UnauthorizedAccessException)
        {
            TokenCacheStatusNotice = AllowPlaintextTokenCache
                ? $"OS keyring unavailable ({ex.Message}); persisting token cache in a 0600 file at {cacheFilePath} (explicitly enabled)."
                : PlatformTokenSecretStore.InMemoryFallbackNotice;
            traceBuffer.Log(TraceEventType.Warning, "Auth", TokenCacheStatusNotice);
            return null;
        }
    }

    private void RegisterFallbackMsalCache(ITokenCache tokenCache, string cacheFilePath)
    {
        tokenCache.SetBeforeAccess(args =>
        {
            lock (fallbackMsalCacheLock)
            {
                if (inMemoryMsalCaches.TryGetValue(cacheFilePath, out byte[]? cached))
                {
                    args.TokenCache.DeserializeMsalV3(cached);
                    return;
                }

                if (AllowPlaintextTokenCache && File.Exists(cacheFilePath))
                {
                    try
                    {
                        byte[] diskBytes = File.ReadAllBytes(cacheFilePath);
                        inMemoryMsalCaches[cacheFilePath] = diskBytes;
                        args.TokenCache.DeserializeMsalV3(diskBytes);
                    }
                    catch (Exception ex)
                    {
                        traceBuffer.Log(TraceEventType.Warning, "Auth", $"Failed to read opted-in token cache file '{cacheFilePath}': {ex.Message}");
                    }
                }
            }
        });

        tokenCache.SetAfterAccess(args =>
        {
            if (!args.HasStateChanged)
            {
                return;
            }

            lock (fallbackMsalCacheLock)
            {
                byte[] serialized = args.TokenCache.SerializeMsalV3();
                inMemoryMsalCaches[cacheFilePath] = serialized;

                if (AllowPlaintextTokenCache)
                {
                    SecureFileIO.WriteAllBytesAtomic(
                        cacheFilePath,
                        serialized,
                        restrictPermissions: true,
                        restrictNewDirectoryPermissions: true);
                }
            }
        });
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
