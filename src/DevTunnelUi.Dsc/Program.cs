using System.Diagnostics;
using System.Reflection;
using DevTunnelUi.Dsc.Handlers;
using Shmuelie.Dsc.Hosting;

namespace DevTunnelUi.Dsc;

internal static class Program
{
    public const string BundledAliasName = "devtunnelui-dsc.exe";
    private const string SshProxyAliasStem = "devtunnelui-ssh";
    private const string SshProxyExecutableName = "DevTunnelUi.Proxy.exe";

    public static Task<int> Main(string[] args)
    {
        // Microsoft Store permits only one <Application> per package, and Windows allows one
        // windows.appExecutionAlias extension per <Application>. Both devtunnelui-dsc.exe and
        // devtunnelui-ssh.exe therefore target this lightweight console host, which dispatches
        // SSH ProxyCommand invocations straight to sibling DevTunnelUi.Proxy.exe with inherited stdio.
        if (IsInvokedAsSshProxy(Environment.GetCommandLineArgs()))
        {
            return RunSshProxyAsync(args);
        }

        DscResourceHost host = CreateHost();
        return host.RunAsync(args);
    }

    internal static bool IsInvokedAsSshProxy(string[] commandLineArgs)
    {
        if (commandLineArgs.Length == 0 || string.IsNullOrWhiteSpace(commandLineArgs[0]))
        {
            return false;
        }

        string normalized = commandLineArgs[0].Trim().Trim('"').Replace('\\', '/');
        string fileName = Path.GetFileNameWithoutExtension(normalized);
        return string.Equals(fileName, SshProxyAliasStem, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> RunSshProxyAsync(string[] args)
    {
        string proxyPath = Path.Combine(AppContext.BaseDirectory, SshProxyExecutableName);
        if (!File.Exists(proxyPath))
        {
            await Console.Error.WriteLineAsync($"devtunnelui-ssh: Bundled proxy executable not found at '{proxyPath}'.").ConfigureAwait(false);
            return 1;
        }

        ProcessStartInfo psi = new()
        {
            FileName = proxyPath,
            UseShellExecute = false,
        };
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process? process = Process.Start(psi);
        if (process is null)
        {
            await Console.Error.WriteLineAsync($"devtunnelui-ssh: Failed to start '{proxyPath}'.").ConfigureAwait(false);
            return 1;
        }

        ConsoleCancelEventHandler cancelHandler = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += cancelHandler;
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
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
