using System.Net.Http.Headers;
using DevTunnelUi.Core.Models;

namespace DevTunnelUi.Core.Abstractions;

public interface IDevTunnelAuthService
{
    AccountInfo CurrentAccount { get; }
    DevTunnelEnvironment CurrentEnvironment { get; }
    bool ShareCliTokenCache { get; }
    bool AllowPlaintextTokenCache => false;
    string? TokenCacheStatusNotice => null;

    event EventHandler<AccountInfo>? AccountChanged;

    Task<AccountInfo> RefreshCurrentAccountAsync(CancellationToken cancellationToken = default);
    Task<AuthenticationHeaderValue?> GetAuthorizationHeaderAsync(CancellationToken cancellationToken = default);

    Task<AccountInfo> SignInMicrosoftAsync(
        DeviceCodeCallback? deviceCodeCallback = null,
        bool preferDeviceCode = false,
        CancellationToken cancellationToken = default);

    Task<AccountInfo> SignInGitHubAsync(
        DeviceCodeCallback deviceCodeCallback,
        CancellationToken cancellationToken = default);

    Task<AccountInfo> SignInWithAccessTokenAsync(
        string accessToken,
        CancellationToken cancellationToken = default);

    Task SignOutAsync(CancellationToken cancellationToken = default);

    void Configure(DevTunnelEnvironment environment, bool shareCliTokenCache, bool allowPlaintextTokenCache = false);
}
