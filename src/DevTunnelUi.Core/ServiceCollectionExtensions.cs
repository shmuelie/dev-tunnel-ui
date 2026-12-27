using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Auth;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using Microsoft.Extensions.DependencyInjection;

namespace DevTunnelUi.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDevTunnelCore(this IServiceCollection services)
    {
        DevTunnelsJsonAotInitializer.EnsureInitialized();
        services.AddSingleton<TraceSourceRingBuffer>();
        services.AddSingleton<TokenCachePathResolver>();
        services.AddSingleton<ITokenSecretStore>(_ => PlatformTokenSecretStore.Shared);
        services.AddSingleton<IAppSettingsStore, JsonAppSettingsStore>();
        services.AddSingleton<IWindowHandleProvider, NullWindowHandleProvider>();
        services.AddSingleton<IDevTunnelAuthService>(sp => new DevTunnelAuthService(
            sp.GetRequiredService<IWindowHandleProvider>(),
            sp.GetRequiredService<TokenCachePathResolver>(),
            sp.GetRequiredService<TraceSourceRingBuffer>(),
            secretStore: sp.GetRequiredService<ITokenSecretStore>()));
        services.AddSingleton<ITunnelManagementClientFactory, TunnelManagementClientFactory>();
        services.AddSingleton<IDevTunnelManagementService, DevTunnelManagementService>();
        services.AddSingleton<ITunnelConnectionFactory, TunnelConnectionFactory>();
        services.AddSingleton<ITunnelSessionManager, TunnelSessionManager>();
        services.AddSingleton<IDtsshService, DtsshService>();
        services.AddSingleton<ISshConfigFileEditor, SshConfigFileEditor>();
        services.AddSingleton<ILocalSshServerService, LocalSshServerService>();
        services.AddSingleton<IUserModeSshServerManager, UserModeSshServerManager>();
        return services;
    }
}
