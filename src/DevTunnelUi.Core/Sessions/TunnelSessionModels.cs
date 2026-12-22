using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Sessions;

public enum TunnelSessionKind
{
    Host,
    Client,
}

public enum SessionNotificationSeverity
{
    Info,
    Warning,
    Error,
}

public sealed record ActiveForwardedPort(
    ushort PortNumber,
    string Protocol,
    int? LocalPort,
    string? PublicUri,
    string? InspectionUri)
{
    public string PrimaryEndpoint =>
        !string.IsNullOrWhiteSpace(PublicUri)
            ? PublicUri
            : LocalPort is { } lp
                ? $"http://127.0.0.1:{lp}"
                : $"localhost:{PortNumber}";
}

public sealed record TunnelSessionSnapshot(
    string SessionKey,
    TunnelSessionKind Kind,
    string TunnelId,
    string ClusterId,
    string DisplayName,
    ConnectionStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset LastUpdatedAt,
    string? ErrorMessage,
    IReadOnlyList<ActiveForwardedPort> ForwardedPorts,
    IReadOnlyList<string> RecentEvents,
    Tunnel Tunnel)
{
    public bool IsConnected => Status == ConnectionStatus.Connected;

    public bool IsConnecting => Status is ConnectionStatus.Connecting
        or ConnectionStatus.RefreshingTunnelAccessToken;

    public bool IsActive => IsConnected || IsConnecting;
}

public sealed record TunnelSessionNotification(
    string SessionKey,
    TunnelSessionKind Kind,
    string Title,
    string Message,
    SessionNotificationSeverity Severity);
