using DevTunnelUi.Core.Sessions;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Abstractions;

public interface ITunnelSessionManager : IAsyncDisposable
{
    IReadOnlyList<TunnelSessionSnapshot> Sessions { get; }
    int ActiveHostCount { get; }
    int ActiveClientCount { get; }
    bool HasWarningOrError { get; }

    event EventHandler? SessionsChanged;
    event EventHandler<TunnelSessionNotification>? NotificationRaised;

    Task<TunnelSessionSnapshot> StartHostingAsync(
        Tunnel tunnel,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default);

    Task<TunnelSessionSnapshot> QuickHostAsync(
        ushort[] ports,
        string protocol = "auto",
        bool allowAnonymous = false,
        string? name = null,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default);

    Task RefreshHostedPortsAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default);

    Task StopHostingAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default);

    Task<TunnelSessionSnapshot> StartConnectingAsync(
        string tunnelId,
        string? clusterId = null,
        string? accessToken = null,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default);

    Task StopConnectingAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default);

    Task StopSessionAsync(string sessionKey, CancellationToken cancellationToken = default);

    Task DisposeAllAsync(TimeSpan? timeout = null);
}
