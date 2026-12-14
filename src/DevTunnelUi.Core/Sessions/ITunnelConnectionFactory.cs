using System.Diagnostics;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Management;

namespace DevTunnelUi.Core.Sessions;

public interface ITunnelConnectionFactory
{
    ITunnelHost CreateHost(ITunnelManagementClient managementClient, TraceSource trace);
    ITunnelClient CreateClient(ITunnelManagementClient managementClient, TraceSource trace);
}

public sealed class TunnelConnectionFactory : ITunnelConnectionFactory
{
    public ITunnelHost CreateHost(ITunnelManagementClient managementClient, TraceSource trace) =>
        new TunnelRelayTunnelHost(managementClient, trace);

    public ITunnelClient CreateClient(ITunnelManagementClient managementClient, TraceSource trace) =>
        new TunnelRelayTunnelClient(managementClient, trace);
}
