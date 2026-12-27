using System.Reflection;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Auth;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;

namespace DevTunnelUi.Proxy;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!DtsshProxyOptions.TryParse(args, out DtsshProxyOptions? options, out string? parseError) || options is null)
        {
            await Console.Error.WriteLineAsync($"devtunnelui-ssh: {parseError}").ConfigureAwait(false);
            return 2;
        }

        if (options.ShowHelp)
        {
            await Console.Error.WriteLineAsync(
                "Usage: devtunnelui-ssh devtunnel connect <tunnel> [-p|--port <port>] [--connect-timeout <seconds>] [--access-token <jwt>]")
                .ConfigureAwait(false);
            return 0;
        }

        if (options.ShowVersion)
        {
            string version = typeof(Program).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? typeof(Program).Assembly.GetName().Version?.ToString()
                ?? "0.1.0";
            await Console.Error.WriteLineAsync($"devtunnelui-ssh {version}").ConfigureAwait(false);
            return 0;
        }

        using CancellationTokenSource shutdownCts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            shutdownCts.Cancel();
        };

        try
        {
            DevTunnelsJsonAotInitializer.EnsureInitialized();

            TraceSourceRingBuffer traceBuffer = new();
            TokenCachePathResolver cachePaths = new();
            JsonAppSettingsStore settingsStore = new();
            AppSettings settings = await settingsStore.LoadAsync(shutdownCts.Token).ConfigureAwait(false);

            DevTunnelAuthService authService = new(new NullWindowHandleProvider(), cachePaths, traceBuffer);
            bool allowNonProd = DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled();
            DevTunnelEnvironment effectiveEnvironment = DevTunnelEnvironmentPolicy.Normalize(settings.Environment, allowNonProd);
            authService.Configure(effectiveEnvironment, settings.ShareCliTokenCache, settings.AllowPlaintextTokenCache);

            if (string.IsNullOrWhiteSpace(options.AccessToken))
            {
                AccountInfo account = await authService.RefreshCurrentAccountAsync(shutdownCts.Token).ConfigureAwait(false);
                if (!account.IsSignedIn)
                {
                    await Console.Error.WriteLineAsync(
                        "devtunnelui-ssh: Not signed in. Open DevTunnel UI and sign in on the Account page, or pass --access-token <jwt>.")
                        .ConfigureAwait(false);
                    return 1;
                }
            }

            TunnelManagementClientFactory mgmtFactory = new(authService);
            DevTunnelManagementService mgmtService = new(mgmtFactory, traceBuffer);
            TunnelConnectionFactory connFactory = new();
            DtsshProxyBridge bridge = new(mgmtService, mgmtFactory, connFactory, traceBuffer);

            using Stream stdin = Console.OpenStandardInput();
            using Stream stdout = Console.OpenStandardOutput();
            await bridge.RunAsync(options, stdin, stdout, shutdownCts.Token).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"devtunnelui-ssh: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
    }
}
