namespace DevTunnelUi.Core.Models;

public enum AuthProviderKind
{
    None,
    Microsoft,
    GitHub,
    TunnelToken,
}

public enum AuthTokenStatus
{
    None,
    Valid,
    Expired,
    Unknown,
}

public sealed record DeviceCodePromptInfo(
    string Message,
    string VerificationUrl,
    string? UserCode);

public delegate Task DeviceCodeCallback(DeviceCodePromptInfo prompt, CancellationToken cancellationToken);

public sealed record AccountInfo
{
    public static AccountInfo SignedOut { get; } = new()
    {
        Provider = AuthProviderKind.None,
        Status = AuthTokenStatus.None,
    };

    public AuthProviderKind Provider { get; init; }
    public AuthTokenStatus Status { get; init; }
    public string? Username { get; init; }
    public string? TenantId { get; init; }
    public string? ObjectId { get; init; }
    public string? AccessToken { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public string? TokenCachePath { get; init; }

    public bool IsSignedIn => Status is AuthTokenStatus.Valid or AuthTokenStatus.Unknown
        && !string.IsNullOrWhiteSpace(AccessToken);

    public string ProviderDisplayName => Provider switch
    {
        AuthProviderKind.Microsoft => "Microsoft (Entra / MSA)",
        AuthProviderKind.GitHub => "GitHub",
        AuthProviderKind.TunnelToken => "Tunnel Access Token",
        _ => "Not signed in",
    };

    public string? AuthenticationScheme => Provider switch
    {
        AuthProviderKind.Microsoft => "Bearer",
        AuthProviderKind.GitHub => "github",
        AuthProviderKind.TunnelToken => "tunnel",
        _ => null,
    };
}
