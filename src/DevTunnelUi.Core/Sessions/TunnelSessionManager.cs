using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Net;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.DevTunnels.Management;
using Microsoft.DevTunnels.Ssh.Tcp;

namespace DevTunnelUi.Core.Sessions;

internal interface IRetryingTunnelConnection
{
    event EventHandler<RetryingTunnelConnectionEventArgs>? RetryingTunnelConnection;
}

public sealed class TunnelSessionManager : ITunnelSessionManager
{
    public const int MaxInitialConnectRetryAttempts = 3;
    private const int MaxSessionEvents = 40;

    private readonly IDevTunnelManagementService managementService;
    private readonly ITunnelManagementClientFactory managementClientFactory;
    private readonly ITunnelConnectionFactory connectionFactory;
    private readonly TraceSourceRingBuffer traceBuffer;

    private readonly ConcurrentDictionary<string, LiveSession> sessions = new(StringComparer.OrdinalIgnoreCase);

    public TunnelSessionManager(
        IDevTunnelManagementService managementService,
        ITunnelManagementClientFactory managementClientFactory,
        ITunnelConnectionFactory connectionFactory,
        TraceSourceRingBuffer traceBuffer)
    {
        this.managementService = managementService;
        this.managementClientFactory = managementClientFactory;
        this.connectionFactory = connectionFactory;
        this.traceBuffer = traceBuffer;
    }

    public IReadOnlyList<TunnelSessionSnapshot> Sessions =>
        sessions.Values
            .Select(s => s.BuildSnapshot())
            .OrderBy(s => s.Kind)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public int ActiveHostCount =>
        sessions.Values.Count(s => s.Kind == TunnelSessionKind.Host && s.Status == ConnectionStatus.Connected);

    public int ActiveClientCount =>
        sessions.Values.Count(s => s.Kind == TunnelSessionKind.Client && s.Status == ConnectionStatus.Connected);

    public bool HasWarningOrError =>
        sessions.Values.Any(s => s.Status == ConnectionStatus.Disconnected || !string.IsNullOrWhiteSpace(s.ErrorMessage));

    public event EventHandler? SessionsChanged;
    public event EventHandler<TunnelSessionNotification>? NotificationRaised;

    public static string BuildSessionKey(TunnelSessionKind kind, string clusterId, string tunnelId) =>
        $"{kind.ToString().ToLowerInvariant()}:{clusterId}:{tunnelId}";

    public async Task<TunnelSessionSnapshot> StartHostingAsync(
        Tunnel tunnel,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        if (string.IsNullOrWhiteSpace(tunnel.TunnelId))
        {
            throw new ArgumentException("TunnelId is required to host a tunnel.", nameof(tunnel));
        }

        // Fetch fresh tunnel metadata + host/connect tokens so relay auth succeeds.
        Tunnel freshTunnel = await managementService.GetTunnelAsync(
            tunnel.TunnelId,
            tunnel.ClusterId,
            includePorts: true,
            includeAccessControl: true,
            tokenScopes: [TunnelAccessScopes.Host, TunnelAccessScopes.Connect],
            cancellationToken).ConfigureAwait(false)
            ?? tunnel;
        freshTunnel.Ports ??= [];

        string clusterId = freshTunnel.ClusterId ?? tunnel.ClusterId ?? "default";
        string key = BuildSessionKey(TunnelSessionKind.Host, clusterId, freshTunnel.TunnelId!);

        if (sessions.TryGetValue(key, out LiveSession? existing))
        {
            if (existing.Status != ConnectionStatus.Disconnected)
            {
                return existing.BuildSnapshot();
            }

            if (sessions.TryRemove(key, out LiveSession? stale))
            {
                await DisposeLiveSessionAsync(stale).ConfigureAwait(false);
            }
        }

        ITunnelManagementClient mgmtClient = managementClientFactory.CreateClient();
        ITunnelHost host = connectionFactory.CreateHost(mgmtClient, traceBuffer.TraceSource);
        host.ForwardConnectionsToLocalPorts = true;

        LiveSession live = new(key, TunnelSessionKind.Host, freshTunnel, mgmtClient, host, client: null);
        if (!sessions.TryAdd(key, live))
        {
            await host.DisposeAsync().ConfigureAwait(false);
            await mgmtClient.DisposeAsync().ConfigureAwait(false);
            return sessions[key].BuildSnapshot();
        }

        WireHostEvents(live, host);
        live.RecordEvent("Connecting host to relay...");
        RaiseSessionsChanged();

        try
        {
            TunnelConnectionOptions options = new()
            {
                EnableReconnect = autoReconnect,
                EnableRetry = true,
            };

            await host.ConnectAsync(freshTunnel, options, cancellationToken).ConfigureAwait(false);

            // Re-read tunnel endpoints/URIs after the host publishes its relay endpoint.
            Tunnel? hostedTunnel = await managementService.GetTunnelAsync(
                freshTunnel.TunnelId!,
                freshTunnel.ClusterId,
                includePorts: true,
                includeAccessControl: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (hostedTunnel is not null)
            {
                live.UpdateTunnel(hostedTunnel);
            }

            live.UpdateStatus(host.ConnectionStatus == ConnectionStatus.None ? ConnectionStatus.Connected : host.ConnectionStatus, error: null);
            live.RecordEvent($"Hosting {live.DisplayName} ({live.GetForwardedPorts().Count} port(s)).");
            RaiseSessionsChanged();
            RaiseNotification(live, "Tunnel hosting started", $"Hosting {live.DisplayName}.", SessionNotificationSeverity.Info);
            return live.BuildSnapshot();
        }
        catch (Exception ex)
        {
            sessions.TryRemove(key, out _);
            await DisposeLiveSessionAsync(live).ConfigureAwait(false);
            traceBuffer.Log(TraceEventType.Error, "Host", $"Failed to host {freshTunnel.TunnelId}: {ex.Message}");
            RaiseSessionsChanged();
            throw;
        }
    }

    public async Task<TunnelSessionSnapshot> QuickHostAsync(
        ushort[] ports,
        string protocol = TunnelProtocol.Auto,
        bool allowAnonymous = false,
        string? name = null,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default)
    {
        if (ports is null || ports.Length == 0)
        {
            throw new ArgumentException("At least one local port number is required.", nameof(ports));
        }

        CreateTunnelRequest createReq = new()
        {
            Name = name,
            Description = $"Quick-hosted by DevTunnel UI ({string.Join(", ", ports)})",
            AllowAnonymous = allowAnonymous,
            InitialPorts = ports.Distinct().Select(p => new UpsertPortRequest
            {
                PortNumber = p,
                Protocol = protocol,
            }).ToArray(),
        };

        Tunnel created = await managementService.CreateTunnelAsync(createReq, cancellationToken).ConfigureAwait(false);
        return await StartHostingAsync(created, autoReconnect, cancellationToken).ConfigureAwait(false);
    }

    public async Task RefreshHostedPortsAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default)
    {
        string key = BuildSessionKey(TunnelSessionKind.Host, clusterId, tunnelId);
        if (!sessions.TryGetValue(key, out LiveSession? live) || live.Host is null)
        {
            return;
        }

        await live.Host.RefreshPortsAsync(cancellationToken).ConfigureAwait(false);
        Tunnel? refreshed = await managementService.GetTunnelAsync(
            tunnelId,
            clusterId,
            includePorts: true,
            includeAccessControl: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (refreshed is not null)
        {
            live.UpdateTunnel(refreshed);
        }

        live.RecordEvent($"Refreshed hosted ports ({live.GetForwardedPorts().Count} active).");
        RaiseSessionsChanged();
    }

    public async Task StopHostingAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default)
    {
        string key = BuildSessionKey(TunnelSessionKind.Host, clusterId, tunnelId);
        await StopSessionAsync(key, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TunnelSessionSnapshot> StartConnectingAsync(
        string tunnelId,
        string? clusterId = null,
        string? accessToken = null,
        bool autoReconnect = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tunnelId);

        Tunnel? tunnel = await managementService.GetTunnelAsync(
            tunnelId.Trim(),
            string.IsNullOrWhiteSpace(clusterId) ? null : clusterId.Trim(),
            includePorts: true,
            includeAccessControl: false,
            tokenScopes: string.IsNullOrWhiteSpace(accessToken) ? [TunnelAccessScopes.Connect] : null,
            cancellationToken).ConfigureAwait(false);

        if (tunnel is null)
        {
            throw new InvalidOperationException($"Tunnel '{tunnelId}' was not found or is not accessible.");
        }

        if (!string.IsNullOrWhiteSpace(accessToken))
        {
            tunnel.AccessTokens ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            tunnel.AccessTokens[TunnelAccessScopes.Connect] = accessToken.Trim();
        }

        string resolvedCluster = tunnel.ClusterId ?? clusterId ?? "default";
        string key = BuildSessionKey(TunnelSessionKind.Client, resolvedCluster, tunnel.TunnelId ?? tunnelId.Trim());

        if (sessions.TryGetValue(key, out LiveSession? existing))
        {
            if (existing.Status != ConnectionStatus.Disconnected)
            {
                return existing.BuildSnapshot();
            }

            if (sessions.TryRemove(key, out LiveSession? stale))
            {
                await DisposeLiveSessionAsync(stale).ConfigureAwait(false);
            }
        }

        ITunnelManagementClient mgmtClient = managementClientFactory.CreateClient();
        ITunnelClient client = connectionFactory.CreateClient(mgmtClient, traceBuffer.TraceSource);
        client.AcceptLocalConnectionsForForwardedPorts = true;
        client.LocalForwardingHostAddress = IPAddress.Loopback;

        LiveSession live = new(key, TunnelSessionKind.Client, tunnel, mgmtClient, host: null, client);
        if (!sessions.TryAdd(key, live))
        {
            await client.DisposeAsync().ConfigureAwait(false);
            await mgmtClient.DisposeAsync().ConfigureAwait(false);
            return sessions[key].BuildSnapshot();
        }

        WireClientEvents(live, client);
        live.RecordEvent("Connecting client to tunnel relay...");
        RaiseSessionsChanged();

        try
        {
            TunnelConnectionOptions options = new()
            {
                EnableReconnect = autoReconnect,
                EnableRetry = true,
            };

            await client.ConnectAsync(tunnel, options, cancellationToken).ConfigureAwait(false);
            live.UpdateStatus(client.ConnectionStatus == ConnectionStatus.None ? ConnectionStatus.Connected : client.ConnectionStatus, error: null);
            live.RecordEvent($"Connected to {live.DisplayName} ({live.GetForwardedPorts().Count} forwarded port(s)).");
            RaiseSessionsChanged();
            RaiseNotification(live, "Connected to tunnel", $"Connected to {live.DisplayName}.", SessionNotificationSeverity.Info);
            return live.BuildSnapshot();
        }
        catch (Exception ex)
        {
            sessions.TryRemove(key, out _);
            await DisposeLiveSessionAsync(live).ConfigureAwait(false);
            traceBuffer.Log(TraceEventType.Error, "Client", $"Failed to connect to {tunnelId}: {ex.Message}");
            RaiseSessionsChanged();
            throw;
        }
    }

    public async Task StopConnectingAsync(
        string tunnelId,
        string clusterId,
        CancellationToken cancellationToken = default)
    {
        string key = BuildSessionKey(TunnelSessionKind.Client, clusterId, tunnelId);
        await StopSessionAsync(key, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopSessionAsync(string sessionKey, CancellationToken cancellationToken = default)
    {
        if (!sessions.TryRemove(sessionKey, out LiveSession? live))
        {
            return;
        }

        traceBuffer.Log(TraceEventType.Information, live.Kind.ToString(), $"Stopping {live.Kind} session {live.DisplayName}.");
        await DisposeLiveSessionAsync(live).ConfigureAwait(false);
        RaiseSessionsChanged();
        RaiseNotification(live, $"{live.Kind} stopped", $"Stopped {live.DisplayName}.", SessionNotificationSeverity.Info);
    }

    public async Task DisposeAllAsync(TimeSpan? timeout = null)
    {
        TimeSpan effectiveTimeout = timeout ?? TimeSpan.FromSeconds(5);
        LiveSession[] active = sessions.Values.ToArray();
        sessions.Clear();

        if (active.Length == 0)
        {
            return;
        }

        traceBuffer.Log(TraceEventType.Information, "Sessions", $"Gracefully disposing {active.Length} active session(s)...");
        Task all = Task.WhenAll(active.Select(DisposeLiveSessionAsync));
        await Task.WhenAny(all, Task.Delay(effectiveTimeout)).ConfigureAwait(false);
        RaiseSessionsChanged();
    }

    public ValueTask DisposeAsync() => new(DisposeAllAsync());

    private void WireHostEvents(LiveSession live, ITunnelHost host)
    {
        host.ConnectionStatusChanged += (_, e) => OnStatusChanged(live, e);
        host.ForwardedPortConnecting += (_, e) =>
        {
            live.RecordEvent($"Incoming connection on port {e.Port}.");
            traceBuffer.Log(TraceEventType.Information, "Host", $"{live.DisplayName}: client connecting to port {e.Port}.");
            RaiseSessionsChanged();
        };

        if (host is TunnelConnection conn)
        {
            conn.RetryingTunnelConnection += (_, e) => HandleRetryingConnection(live, e);
        }
        else if (host is IRetryingTunnelConnection retrying)
        {
            retrying.RetryingTunnelConnection += (_, e) => HandleRetryingConnection(live, e);
        }
    }

    private void WireClientEvents(LiveSession live, ITunnelClient client)
    {
        client.ConnectionStatusChanged += (_, e) => OnStatusChanged(live, e);
        client.PortForwarding += (_, e) =>
        {
            live.RecordEvent($"Forwarding port {e.PortNumber}.");
            RaiseSessionsChanged();
        };
        client.ForwardedPortConnecting += (_, e) =>
        {
            live.RecordEvent($"Local client connected to forwarded port {e.Port}.");
            RaiseSessionsChanged();
        };

        if (client.ForwardedPorts is INotifyCollectionChanged observablePorts)
        {
            observablePorts.CollectionChanged += (_, _) => RaiseSessionsChanged();
        }

        if (client is TunnelConnection conn)
        {
            conn.RetryingTunnelConnection += (_, e) => HandleRetryingConnection(live, e);
        }
        else if (client is IRetryingTunnelConnection retrying)
        {
            retrying.RetryingTunnelConnection += (_, e) => HandleRetryingConnection(live, e);
        }
    }

    private void HandleRetryingConnection(LiveSession live, RetryingTunnelConnectionEventArgs e)
    {
        string? errorMessage = e.Exception?.Message;
        bool nonTransient = IsNonTransientConnectException(e.Exception);
        bool initialLimitReached = !live.HasConnected && e.AttemptNumber >= MaxInitialConnectRetryAttempts;

        if (nonTransient || initialLimitReached)
        {
            e.Retry = false;
            string reason = nonTransient
                ? $"Non-transient error: {errorMessage ?? e.Exception?.GetType().Name}"
                : $"Initial connection failed after {e.AttemptNumber} attempt(s){(string.IsNullOrWhiteSpace(errorMessage) ? string.Empty : $": {errorMessage}")}";
            live.UpdateStatus(live.Status, errorMessage ?? reason);
            live.RecordEvent($"Stopped retrying ({reason}).");
            traceBuffer.Log(TraceEventType.Error, live.Kind.ToString(), $"{live.DisplayName}: stopping retries at attempt #{e.AttemptNumber} ({reason}).");
            RaiseSessionsChanged();
            return;
        }

        string detail = string.IsNullOrWhiteSpace(errorMessage) ? string.Empty : $" — {errorMessage}";
        live.UpdateStatus(live.Status, errorMessage ?? live.ErrorMessage);
        live.RecordEvent($"Retrying connection (attempt #{e.AttemptNumber}, delay {e.Delay.TotalSeconds:0.#}s){detail}");
        traceBuffer.Log(TraceEventType.Warning, live.Kind.ToString(), $"{live.DisplayName}: retry #{e.AttemptNumber} ({errorMessage}).");
        RaiseSessionsChanged();
    }

    internal static bool IsNonTransientConnectException(Exception? exception)
    {
        if (exception is null)
        {
            return false;
        }

        if (exception is AggregateException aggregate)
        {
            return aggregate.InnerExceptions.Any(IsNonTransientConnectException);
        }

        if (exception is MemberAccessException
            or TypeLoadException
            or TypeInitializationException
            or BadImageFormatException
            or InvalidProgramException
            or NotSupportedException
            or NotImplementedException)
        {
            return true;
        }

        return exception.InnerException is not null && IsNonTransientConnectException(exception.InnerException);
    }

    private void OnStatusChanged(LiveSession live, ConnectionStatusChangedEventArgs e)
    {
        string? err = e.DisconnectException?.Message;
        live.UpdateStatus(e.Status, err);
        live.RecordEvent(err is null ? $"Status: {e.PreviousStatus} -> {e.Status}" : $"Disconnected: {err}");
        traceBuffer.Log(
            err is null ? TraceEventType.Information : TraceEventType.Warning,
            live.Kind.ToString(),
            $"{live.DisplayName}: {e.PreviousStatus} -> {e.Status}{(err is null ? string.Empty : $" ({err})")}");

        if (e.Status == ConnectionStatus.Disconnected && err is not null)
        {
            RaiseNotification(live, $"{live.Kind} disconnected", $"{live.DisplayName}: {err}", SessionNotificationSeverity.Warning);
        }

        RaiseSessionsChanged();
    }

    private async Task DisposeLiveSessionAsync(LiveSession live)
    {
        try
        {
            if (live.Host is not null)
            {
                await live.Host.DisposeAsync().ConfigureAwait(false);
            }

            if (live.Client is not null)
            {
                await live.Client.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            traceBuffer.Log(TraceEventType.Warning, live.Kind.ToString(), $"Error disposing {live.DisplayName}: {ex.Message}");
        }
        finally
        {
            try
            {
                await live.ManagementClient.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best-effort cleanup during shutdown.
            }
        }
    }

    private void RaiseSessionsChanged() => SessionsChanged?.Invoke(this, EventArgs.Empty);

    private void RaiseNotification(LiveSession live, string title, string message, SessionNotificationSeverity severity) =>
        NotificationRaised?.Invoke(this, new TunnelSessionNotification(live.Key, live.Kind, title, message, severity));

    private sealed class LiveSession
    {
        private readonly object sync = new();
        private readonly Queue<string> events = new();

        public LiveSession(
            string key,
            TunnelSessionKind kind,
            Tunnel tunnel,
            ITunnelManagementClient managementClient,
            ITunnelHost? host,
            ITunnelClient? client)
        {
            Key = key;
            Kind = kind;
            Tunnel = tunnel;
            ManagementClient = managementClient;
            Host = host;
            Client = client;
            StartedAt = DateTimeOffset.UtcNow;
            LastUpdatedAt = StartedAt;
            Status = ConnectionStatus.Connecting;
        }

        public string Key { get; }
        public TunnelSessionKind Kind { get; }
        public ITunnelManagementClient ManagementClient { get; }
        public ITunnelHost? Host { get; }
        public ITunnelClient? Client { get; }
        public DateTimeOffset StartedAt { get; }
        public DateTimeOffset LastUpdatedAt { get; private set; }
        public ConnectionStatus Status { get; private set; }
        public bool HasConnected { get; private set; }
        public string? ErrorMessage { get; private set; }
        public Tunnel Tunnel { get; private set; }

        public string DisplayName =>
            !string.IsNullOrWhiteSpace(Tunnel.Name)
                ? $"{Tunnel.Name} ({Tunnel.TunnelId})"
                : $"{Tunnel.TunnelId}.{Tunnel.ClusterId}";

        public void UpdateTunnel(Tunnel updated)
        {
            lock (sync)
            {
                Tunnel = updated;
                LastUpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public void UpdateStatus(ConnectionStatus status, string? error)
        {
            lock (sync)
            {
                Status = status;
                if (status == ConnectionStatus.Connected)
                {
                    HasConnected = true;
                }

                ErrorMessage = error;
                LastUpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public void RecordEvent(string message)
        {
            lock (sync)
            {
                while (events.Count >= MaxSessionEvents)
                {
                    events.Dequeue();
                }

                events.Enqueue($"[{DateTimeOffset.Now:HH:mm:ss}] {message}");
                LastUpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        public IReadOnlyList<ActiveForwardedPort> GetForwardedPorts()
        {
            lock (sync)
            {
                if (Kind == TunnelSessionKind.Client && Client?.ForwardedPorts is { } fp && fp.Count > 0)
                {
                    return fp
                        .Select(p =>
                        {
                            ushort remotePort = (ushort)(p.RemotePort ?? 0);
                            return new ActiveForwardedPort(
                                remotePort,
                                Tunnel.Ports?.FirstOrDefault(tp => tp.PortNumber == remotePort)?.Protocol ?? TunnelProtocol.Auto,
                                p.LocalPort,
                                PublicUri: null,
                                InspectionUri: null);
                        })
                        .OrderBy(p => p.PortNumber)
                        .ToArray();
                }

                TunnelEndpoint? endpoint = Tunnel.Endpoints?.FirstOrDefault();
                return (Tunnel.Ports ?? [])
                    .Select(p =>
                    {
                        string? publicUri = p.PortForwardingUris?.FirstOrDefault()
                            ?? (endpoint is not null ? TunnelEndpoint.GetPortUri(endpoint, p.PortNumber)?.ToString() : null);
                        return new ActiveForwardedPort(
                            p.PortNumber,
                            p.Protocol ?? TunnelProtocol.Auto,
                            LocalPort: null,
                            PublicUri: publicUri,
                            InspectionUri: p.InspectionUri);
                    })
                    .OrderBy(p => p.PortNumber)
                    .ToArray();
            }
        }

        public TunnelSessionSnapshot BuildSnapshot()
        {
            lock (sync)
            {
                return new TunnelSessionSnapshot(
                    Key,
                    Kind,
                    Tunnel.TunnelId ?? string.Empty,
                    Tunnel.ClusterId ?? string.Empty,
                    DisplayName,
                    Status,
                    StartedAt,
                    LastUpdatedAt,
                    ErrorMessage,
                    GetForwardedPorts(),
                    events.ToArray(),
                    Tunnel);
            }
        }
    }
}
