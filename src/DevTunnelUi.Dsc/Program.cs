using System.Reflection;
using DevTunnelUi.Dsc.Handlers;
using Shmuelie.Dsc.Hosting;

namespace DevTunnelUi.Dsc;

internal static class Program
{
    public const string BundledAliasName = "devtunnelui-dsc.exe";

    public static Task<int> Main(string[] args)
    {
        DscResourceHost host = CreateHost();
        return host.RunAsync(args);
    }

    internal static DscResourceHost CreateHost()
    {
        string version = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion?.Split('+')[0] ?? "0.1.0";

        return new DscResourceHostBuilder(BundledAliasName, version)
        {
            Description = "Microsoft DSC v3 configuration resources for DevTunnel UI (Settings, PinnedTunnel, SshHostEntry).",
        }
            .AddResource(new SettingsResourceHandler())
            .AddResource(new PinnedTunnelResourceHandler())
            .AddResource(new SshHostEntryResourceHandler())
            .Build();
    }
}
