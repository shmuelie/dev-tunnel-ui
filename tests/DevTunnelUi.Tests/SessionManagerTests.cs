using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Tests.Fakes;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class SessionManagerTests
{
    [Fact]
    public async Task QuickHostAndRefreshAndStop_ManagesHostLifecycleCleanly()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();

        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);
        List<TunnelSessionNotification> notifications = [];
        manager.NotificationRaised += (_, n) => notifications.Add(n);

        TunnelSessionSnapshot snap = await manager.QuickHostAsync(
            [3000, 5000],
            protocol: TunnelProtocol.Http,
            allowAnonymous: true,
            name: "quick-demo");

        Assert.Equal(TunnelSessionKind.Host, snap.Kind);
        Assert.Equal(ConnectionStatus.Connected, snap.Status);
        Assert.Equal(1, manager.ActiveHostCount);
        Assert.Equal(2, snap.ForwardedPorts.Count);
        Assert.Single(connFactory.CreatedHosts);
        Assert.True(connFactory.CreatedHosts[0].ForwardConnectionsToLocalPorts);

        await manager.RefreshHostedPortsAsync(snap.TunnelId, snap.ClusterId);
        Assert.Equal(1, connFactory.CreatedHosts[0].RefreshCount);

        await manager.StopHostingAsync(snap.TunnelId, snap.ClusterId);
        Assert.Equal(0, manager.ActiveHostCount);
        Assert.Empty(manager.Sessions);
        Assert.True(connFactory.CreatedHosts[0].Disposed);
        Assert.True(notifications.Count >= 2);
    }

    [Fact]
    public async Task ConnectAndDisconnectAndDisposeAll_TracksWarningsAndDisposesSessions()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-shared",
            ClusterId = "usw2",
            Name = "shared-api",
            Ports = [new TunnelPort { PortNumber = 8080, Protocol = TunnelProtocol.Http }],
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();

        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);
        List<TunnelSessionNotification> notifications = [];
        manager.NotificationRaised += (_, n) => notifications.Add(n);

        TunnelSessionSnapshot hostSnap = await manager.StartHostingAsync(fakeMgmt.Tunnels[0]);
        TunnelSessionSnapshot clientSnap = await manager.StartConnectingAsync("t-shared", "usw2", accessToken: "tok-123");

        Assert.Equal(1, manager.ActiveHostCount);
        Assert.Equal(1, manager.ActiveClientCount);
        Assert.Equal("tok-123", connFactory.CreatedClients[0].ConnectedTunnel?.AccessTokens?["connect"]);
        Assert.False(manager.HasWarningOrError);

        connFactory.CreatedClients[0].SimulateDisconnect(new IOException("Relay dropped"));
        Assert.True(manager.HasWarningOrError);
        Assert.Contains(notifications, n => n.Severity == SessionNotificationSeverity.Warning);

        await manager.DisposeAllAsync();
        Assert.Empty(manager.Sessions);
        Assert.True(connFactory.CreatedHosts[0].Disposed);
        Assert.True(connFactory.CreatedClients[0].Disposed);
    }

    [Fact]
    public async Task StartHostingAsync_FailureDisposesAndRemovesSession()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-fail", ClusterId = "usw2" });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new()
        {
            FailNextHostConnectWith = new InvalidOperationException("Relay unreachable"),
        };

        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.StartHostingAsync(fakeMgmt.Tunnels[0]));
        Assert.Empty(manager.Sessions);
        Assert.True(connFactory.CreatedHosts[0].Disposed);
    }

    [Fact]
    public async Task StartHostingAsync_NormalizesNullPortsToEmptyArray()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-noports", ClusterId = "usw2", Ports = null });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();

        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);

        TunnelSessionSnapshot snap = await manager.StartHostingAsync(fakeMgmt.Tunnels[0]);
        Assert.Equal(ConnectionStatus.Connected, snap.Status);
        Assert.NotNull(connFactory.CreatedHosts[0].ConnectedTunnel?.Ports);
        Assert.Empty(connFactory.CreatedHosts[0].ConnectedTunnel!.Ports!);
    }

    [Fact]
    public async Task StartHostingAsync_CancelsRetryImmediatelyOnNonTransientException()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-aot", ClusterId = "usw2" });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new()
        {
            OnNextHostConnectAsync = (host, _, _, _) =>
            {
                MissingMethodException fatal = new("SSH service type 'PortForwardingService' missing constructor.");
                RetryingTunnelConnectionEventArgs retry = host.SimulateRetry(fatal, attemptNumber: 1);
                Assert.False(retry.Retry);
                throw fatal;
            },
        };

        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);

        await Assert.ThrowsAsync<MissingMethodException>(() => manager.StartHostingAsync(fakeMgmt.Tunnels[0]));
        Assert.Empty(manager.Sessions);
        Assert.True(connFactory.CreatedHosts[0].Disposed);
    }

    [Fact]
    public async Task StartHostingAsync_CapsInitialRetriesSurfacesErrorsAndAllowsReconnectRetriesAfterConnected()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-retry", ClusterId = "usw2" });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);

        TunnelSessionSnapshot? midRetrySnapshot = null;
        bool midRetryHasWarning = false;

        connFactory.OnNextHostConnectAsync = (host, _, _, _) =>
        {
            IOException transient = new("Relay handshake timed out");
            RetryingTunnelConnectionEventArgs attempt1 = host.SimulateRetry(transient, attemptNumber: 1);
            Assert.True(attempt1.Retry);
            midRetrySnapshot = Assert.Single(manager.Sessions);
            midRetryHasWarning = manager.HasWarningOrError;

            RetryingTunnelConnectionEventArgs attempt2 = host.SimulateRetry(transient, attemptNumber: 2);
            Assert.True(attempt2.Retry);

            RetryingTunnelConnectionEventArgs attempt3 = host.SimulateRetry(transient, attemptNumber: TunnelSessionManager.MaxInitialConnectRetryAttempts);
            Assert.False(attempt3.Retry);
            throw transient;
        };

        await Assert.ThrowsAsync<IOException>(() => manager.StartHostingAsync(fakeMgmt.Tunnels[0]));
        Assert.NotNull(midRetrySnapshot);
        Assert.Equal("Relay handshake timed out", midRetrySnapshot!.ErrorMessage);
        Assert.Contains(midRetrySnapshot.RecentEvents, ev => ev.Contains("Relay handshake timed out", StringComparison.Ordinal));
        Assert.True(midRetryHasWarning);
        Assert.Empty(manager.Sessions);
        Assert.True(connFactory.CreatedHosts[0].Disposed);

        // Once connected, subsequent reconnect retries past MaxInitialConnectRetryAttempts remain allowed.
        TunnelSessionSnapshot connected = await manager.StartHostingAsync(fakeMgmt.Tunnels[0]);
        Assert.Equal(ConnectionStatus.Connected, connected.Status);
        RetryingTunnelConnectionEventArgs reconnectRetry = connFactory.CreatedHosts[1].SimulateRetry(
            new IOException("Temporary network blip"),
            attemptNumber: TunnelSessionManager.MaxInitialConnectRetryAttempts + 2);
        Assert.True(reconnectRetry.Retry);
        Assert.True(manager.HasWarningOrError);
        Assert.Equal("Temporary network blip", Assert.Single(manager.Sessions).ErrorMessage);
    }

    [Fact]
    public async Task StartHostingAsync_ReplacesDisconnectedSessionOnRetry()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-rehost", ClusterId = "usw2" });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager manager = new(mgmtService, mgmtFactory, connFactory, trace);

        await manager.StartHostingAsync(fakeMgmt.Tunnels[0]);
        connFactory.CreatedHosts[0].SimulateDisconnect(new IOException("Relay dropped"));
        Assert.Equal(0, manager.ActiveHostCount);
        Assert.Equal(ConnectionStatus.Disconnected, Assert.Single(manager.Sessions).Status);

        TunnelSessionSnapshot rehosted = await manager.StartHostingAsync(fakeMgmt.Tunnels[0]);
        Assert.Equal(ConnectionStatus.Connected, rehosted.Status);
        Assert.Equal(1, manager.ActiveHostCount);
        Assert.True(connFactory.CreatedHosts[0].Disposed);
        Assert.Equal(2, connFactory.CreatedHosts.Count);
    }
}
