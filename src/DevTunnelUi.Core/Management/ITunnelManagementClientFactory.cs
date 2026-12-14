using System.Net.Http.Headers;
using System.Reflection;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Management;

namespace DevTunnelUi.Core.Management;

public interface ITunnelManagementClientFactory
{
    ITunnelManagementClient CreateClient();
}

public sealed class TunnelManagementClientFactory : ITunnelManagementClientFactory
{
    private readonly IDevTunnelAuthService authService;
    private readonly ProductInfoHeaderValue userAgent;

    public TunnelManagementClientFactory(IDevTunnelAuthService authService)
    {
        DevTunnelsJsonAotInitializer.EnsureInitialized();
        this.authService = authService;
        string version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.1.0";
        userAgent = new ProductInfoHeaderValue("DevTunnelUi", version);
    }

    public ITunnelManagementClient CreateClient()
    {
        Uri serviceUri = new(authService.CurrentEnvironment.GetServiceProperties().ServiceUri);
        return new TunnelManagementClient(
            userAgent,
            userTokenCallback: () => authService.GetAuthorizationHeaderAsync(),
            tunnelServiceUri: serviceUri);
    }
}
