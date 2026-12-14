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
}
