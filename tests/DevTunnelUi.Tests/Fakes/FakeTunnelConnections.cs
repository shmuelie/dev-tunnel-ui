using System.Diagnostics;
using System.Net;
using DevTunnelUi.Core.Sessions;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.DevTunnels.Management;
using Microsoft.DevTunnels.Ssh.Tcp.Events;

namespace DevTunnelUi.Tests.Fakes;

internal sealed class FakeTunnelHost : ITunnelHost, IRetryingTunnelConnection
{
    public bool ForwardConnectionsToLocalPorts { get; set; }
    public ConnectionStatus ConnectionStatus { get; private set; } = ConnectionStatus.None;
    public Exception? DisconnectException { get; private set; }
    public int RefreshCount { get; private set; }
    public bool Disposed { get; private set; }
    public Tunnel? ConnectedTunnel { get; private set; }
    public Exception? FailConnectWith { get; set; }
    public Func<FakeTunnelHost, Tunnel, TunnelConnectionOptions?, CancellationToken, Task>? OnConnectAsync { get; set; }

    public event EventHandler<ConnectionStatusChangedEventArgs>? ConnectionStatusChanged;
    public event EventHandler<RetryingTunnelConnectionEventArgs>? RetryingTunnelConnection;
    public event EventHandler<ForwardedPortConnectingEventArgs>? ForwardedPortConnecting
    {
        add { }
        remove { }
    }

    public event EventHandler<RefreshingTunnelAccessTokenEventArgs>? RefreshingTunnelAccessToken
    {
        add { }
        remove { }
    }

    public event EventHandler<RefreshingTunnelEventArgs>? RefreshingTunnel
    {
        add { }
        remove { }
    }

    public event EventHandler<SshKeepAliveEventArgs>? KeepAliveFailed
    {
        add { }
        remove { }
    }

    public event EventHandler<SshKeepAliveEventArgs>? KeepAliveSucceeded
    {
        add { }
        remove { }
    }

    public Task StartAsync(Tunnel tunnel, CancellationToken cancellation) =>
        ConnectAsync(tunnel, options: null, cancellation);

    public Task ConnectAsync(Tunnel tunnel, TunnelConnectionOptions? options, CancellationToken cancellation)
    {
        if (OnConnectAsync is not null)
        {
            return OnConnectAsync(this, tunnel, options, cancellation);
        }

        if (FailConnectWith is not null)
        {
            throw FailConnectWith;
        }

        ConnectedTunnel = tunnel;
        SetStatus(ConnectionStatus.Connected, null);
        return Task.CompletedTask;
    }

    public RetryingTunnelConnectionEventArgs SimulateRetry(Exception error, int attemptNumber, TimeSpan? delay = null)
    {
        RetryingTunnelConnectionEventArgs args = new(error, attemptNumber, delay ?? TimeSpan.FromSeconds(1));
        RetryingTunnelConnection?.Invoke(this, args);
        return args;
    }

    public void SimulateConnected(Tunnel tunnel)
    {
        ConnectedTunnel = tunnel;
        SetStatus(ConnectionStatus.Connected, null);
    }

    public Task RefreshPortsAsync(CancellationToken cancellation)
    {
        RefreshCount++;
        return Task.CompletedTask;
    }

    public void SimulateDisconnect(Exception error) => SetStatus(ConnectionStatus.Disconnected, error);

    private void SetStatus(ConnectionStatus next, Exception? ex)
    {
        ConnectionStatus prev = ConnectionStatus;
        ConnectionStatus = next;
        DisconnectException = ex;
        ConnectionStatusChanged?.Invoke(this, new ConnectionStatusChangedEventArgs(prev, next, ex));
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeTunnelClient : ITunnelClient, IRetryingTunnelConnection
{
    public IReadOnlyCollection<TunnelConnectionMode> ConnectionModes { get; } = [TunnelConnectionMode.TunnelRelay];
    public bool AcceptLocalConnectionsForForwardedPorts { get; set; }
    public IPAddress LocalForwardingHostAddress { get; set; } = IPAddress.Loopback;
    public ForwardedPortsCollection? ForwardedPorts => null;
    public ConnectionStatus ConnectionStatus { get; private set; } = ConnectionStatus.None;
    public Exception? DisconnectException { get; private set; }
    public bool Disposed { get; private set; }
    public Tunnel? ConnectedTunnel { get; private set; }
    public int? WaitedPort { get; private set; }
    public int? ConnectedForwardedPort { get; private set; }
    public Func<int, Stream?>? OnConnectToForwardedPort { get; set; }

    public event EventHandler<ConnectionStatusChangedEventArgs>? ConnectionStatusChanged;
    public event EventHandler<RetryingTunnelConnectionEventArgs>? RetryingTunnelConnection;
    public event EventHandler<ForwardedPortConnectingEventArgs>? ForwardedPortConnecting
    {
        add { }
        remove { }
    }

    public event EventHandler<PortForwardingEventArgs>? PortForwarding
    {
        add { }
        remove { }
    }

    public event EventHandler<RefreshingTunnelAccessTokenEventArgs>? RefreshingTunnelAccessToken
    {
        add { }
        remove { }
    }

    public event EventHandler<RefreshingTunnelEventArgs>? RefreshingTunnel
    {
        add { }
        remove { }
    }

    public event EventHandler<SshKeepAliveEventArgs>? KeepAliveFailed
    {
        add { }
        remove { }
    }

    public event EventHandler<SshKeepAliveEventArgs>? KeepAliveSucceeded
    {
        add { }
        remove { }
    }

    public Task ConnectAsync(Tunnel tunnel, TunnelConnectionOptions? options, CancellationToken cancellation)
    {
        ConnectedTunnel = tunnel;
        SetStatus(ConnectionStatus.Connected, null);
        return Task.CompletedTask;
    }

    public Task RefreshPortsAsync(CancellationToken cancellation) => Task.CompletedTask;

    public Task WaitForForwardedPortAsync(int forwardedPort, CancellationToken cancellation)
    {
        WaitedPort = forwardedPort;
        return Task.CompletedTask;
    }

    public Task<Stream?> ConnectToForwardedPortAsync(int forwardedPort, CancellationToken cancellation)
    {
        ConnectedForwardedPort = forwardedPort;
        Stream? stream = OnConnectToForwardedPort is not null
            ? OnConnectToForwardedPort(forwardedPort)
            : new MemoryStream();
        return Task.FromResult(stream);
    }

    public void SimulateDisconnect(Exception error) => SetStatus(ConnectionStatus.Disconnected, error);

    public RetryingTunnelConnectionEventArgs SimulateRetry(Exception error, int attemptNumber, TimeSpan? delay = null)
    {
        RetryingTunnelConnectionEventArgs args = new(error, attemptNumber, delay ?? TimeSpan.FromSeconds(1));
        RetryingTunnelConnection?.Invoke(this, args);
        return args;
    }

    private void SetStatus(ConnectionStatus next, Exception? ex)
    {
        ConnectionStatus prev = ConnectionStatus;
        ConnectionStatus = next;
        DisconnectException = ex;
        ConnectionStatusChanged?.Invoke(this, new ConnectionStatusChangedEventArgs(prev, next, ex));
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeTunnelConnectionFactory : ITunnelConnectionFactory
{
    public List<FakeTunnelHost> CreatedHosts { get; } = [];
    public List<FakeTunnelClient> CreatedClients { get; } = [];
    public Exception? FailNextHostConnectWith { get; set; }
    public Func<FakeTunnelHost, Tunnel, TunnelConnectionOptions?, CancellationToken, Task>? OnNextHostConnectAsync { get; set; }

    public ITunnelHost CreateHost(ITunnelManagementClient managementClient, TraceSource trace)
    {
        FakeTunnelHost host = new()
        {
            FailConnectWith = FailNextHostConnectWith,
            OnConnectAsync = OnNextHostConnectAsync,
        };
        FailNextHostConnectWith = null;
        OnNextHostConnectAsync = null;
        CreatedHosts.Add(host);
        return host;
    }

    public ITunnelClient CreateClient(ITunnelManagementClient managementClient, TraceSource trace)
    {
        FakeTunnelClient client = new();
        CreatedClients.Add(client);
        return client;
    }
}
