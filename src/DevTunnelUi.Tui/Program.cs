using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using DevTunnelUi.Core;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Auth;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.Tui.Cli;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.Tui.Views;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Terminal.Gui.App;

namespace DevTunnelUi.Tui;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!TuiCliOptions.TryParse(args, out TuiCliOptions? cliOptions, out string? parseError) || cliOptions is null)
        {
            await Console.Error.WriteLineAsync($"{TuiCliOptions.CommandName}: {parseError}").ConfigureAwait(false);
            return 2;
        }

        switch (cliOptions.Mode)
        {
            case TuiCliMode.Help:
                await Console.Out.WriteLineAsync(TuiCliOptions.HelpText).ConfigureAwait(false);
                return 0;

            case TuiCliMode.Version:
                await Console.Out.WriteLineAsync($"{TuiCliOptions.CommandName} {GetAppVersion()}").ConfigureAwait(false);
                return 0;

            case TuiCliMode.SshProxy:
                return await RunSshProxyAsync(cliOptions.ProxyOptions!).ConfigureAwait(false);

            default:
                return await RunInteractiveTuiAsync(cliOptions).ConfigureAwait(false);
        }
    }

    internal static string GetAppVersion() =>
        typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion?.Split('+')[0]
        ?? typeof(Program).Assembly.GetName().Version?.ToString()
        ?? "1.0.0";

    /// <summary>
    /// Dispatches <c>devtunnel-ui ssh-proxy devtunnel connect ...</c> directly to
    /// <see cref="DtsshProxyBridge"/> using raw stdio without ever initializing Terminal.Gui.
    /// </summary>
    private static async Task<int> RunSshProxyAsync(DtsshProxyOptions options)
    {
        if (options.ShowHelp)
        {
            await Console.Error.WriteLineAsync(
                $"Usage: {TuiCliOptions.BuiltInProxyCommandToken} devtunnel connect <tunnel> [-p|--port <port>] [--connect-timeout <seconds>] [--access-token <jwt>]")
                .ConfigureAwait(false);
            return 0;
        }

        if (options.ShowVersion)
        {
            await Console.Error.WriteLineAsync($"{TuiCliOptions.BuiltInProxyCommandToken} {GetAppVersion()}").ConfigureAwait(false);
            return 0;
        }

        using CancellationTokenSource shutdownCts = new();
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            shutdownCts.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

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
                        $"{TuiCliOptions.CommandName} ssh-proxy: Not signed in. Launch '{TuiCliOptions.CommandName}' and sign in on the Account tab, or pass --access-token <jwt>.")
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
            await Console.Error.WriteLineAsync($"{TuiCliOptions.CommandName} ssh-proxy: {ex.Message}").ConfigureAwait(false);
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static async Task<int> RunInteractiveTuiAsync(TuiCliOptions cliOptions)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            await Console.Error.WriteLineAsync(
                $"{TuiCliOptions.CommandName}: Interactive TUI requires a terminal (stdin/stdout cannot be redirected). Run '{TuiCliOptions.CommandName} --help' for CLI options.")
                .ConfigureAwait(false);
            return 2;
        }

        using IHost host = BuildTuiHost(cliOptions);
        IServiceProvider services = host.Services;

        TraceSourceRingBuffer trace = services.GetRequiredService<TraceSourceRingBuffer>();
        IAppSettingsStore settingsStore = services.GetRequiredService<IAppSettingsStore>();
        AppSettings settings = await settingsStore.LoadAsync().ConfigureAwait(false);

        IDevTunnelAuthService authService = services.GetRequiredService<IDevTunnelAuthService>();
        bool allowNonProd = DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled();
        DevTunnelEnvironment effectiveEnv = DevTunnelEnvironmentPolicy.Normalize(settings.Environment, allowNonProd);
        bool effectiveAllowPlaintext = settings.AllowPlaintextTokenCache || cliOptions.AllowPlaintextTokenCache;
        authService.Configure(effectiveEnv, settings.ShareCliTokenCache, effectiveAllowPlaintext);

        TuiAppContext appContext = services.GetRequiredService<TuiAppContext>();

        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            appContext.RequestQuit();
        };
        Console.CancelKeyPress += cancelHandler;

        using PosixSignalRegistration? sigTerm = TryRegisterSigTerm(() => appContext.RequestQuit());

        _ = Task.Run(async () =>
        {
            try
            {
                await authService.RefreshCurrentAccountAsync().ConfigureAwait(false);
                StartupAutoHostCoordinator autoHost = services.GetRequiredService<StartupAutoHostCoordinator>();
                await autoHost.RunStartupAutoHostAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                trace.Log(TraceEventType.Warning, "TuiStartup", $"Initial account/auto-host check failed: {ex.Message}");
            }
        });

        try
        {
            while (true)
            {
                using (IApplication app = Application.Create().Init())
                {
                    appContext.Attach(app);
                    try
                    {
                        using MainTuiWindow window = CreateMainWindow(services);
                        app.Run(window);
                    }
                    finally
                    {
                        appContext.Detach();
                    }
                }

                PendingExternalCommand? externalCommand = appContext.TakePendingExternalCommand();
                if (externalCommand is null)
                {
                    break;
                }

                RunExternalInteractiveCommand(externalCommand);
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            await DisposeSessionsGracefullyAsync(services, trace).ConfigureAwait(false);
        }

        return 0;
    }

    internal static IHost BuildTuiHost(TuiCliOptions cliOptions)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(settings: null);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        builder.Services.AddDevTunnelCore();
        builder.Services.AddDevTunnelViewModels();

        // Register built-in `devtunnel-ui ssh-proxy` command token for cross-platform SSH snippets.
        builder.Services.Replace(ServiceDescriptor.Singleton<IDtsshService>(_ =>
            new DtsshService(
                bundledCommandToken: TuiCliOptions.BuiltInProxyCommandToken,
                bundledResolvedPath: Environment.ProcessPath)));

        // Honor --device-code CLI override in addition to automatic SSH/headless detection.
        builder.Services.Replace(ServiceDescriptor.Singleton<IDevTunnelAuthService>(sp =>
            new DevTunnelAuthService(
                sp.GetRequiredService<IWindowHandleProvider>(),
                sp.GetRequiredService<TokenCachePathResolver>(),
                sp.GetRequiredService<TraceSourceRingBuffer>(),
                secretStore: sp.GetRequiredService<ITokenSecretStore>(),
                isHeadlessSession: () => cliOptions.ForceDeviceCode || HeadlessEnvironmentDetector.IsHeadlessOrSshSession())));

        builder.Services.AddSingleton<TuiAppContext>();
        builder.Services.AddSingleton<IUiDispatcher, TuiUiDispatcher>();
        builder.Services.AddSingleton<IAppInfoProvider, TuiAppInfoProvider>();
        builder.Services.AddSingleton<IClipboardLauncher, TuiClipboardLauncher>();
        builder.Services.AddSingleton<ISshTerminalLauncher, TuiSshTerminalLauncher>();
        builder.Services.AddSingleton<IStartupTaskService, TuiStartupTaskService>();
        builder.Services.AddSingleton<ILocalSshServerSetupLauncher, TuiLocalSshServerSetupLauncher>();
        builder.Services.AddSingleton<TuiDialogService>();
        builder.Services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<TuiDialogService>());

        return builder.Build();
    }

    private static MainTuiWindow CreateMainWindow(IServiceProvider services)
    {
        TuiAppContext appContext = services.GetRequiredService<TuiAppContext>();
        ITuiTabView[] tabs =
        [
            new TunnelsTabView(services.GetRequiredService<TunnelsViewModel>(), appContext),
            new SessionsTabView(services.GetRequiredService<SessionsViewModel>(), appContext),
            new SshTabView(services.GetRequiredService<SshConfigViewModel>(), services.GetRequiredService<SshHostViewModel>(), appContext),
            new AccountTabView(services.GetRequiredService<AccountViewModel>(), appContext),
            new DiagnosticsTabView(services.GetRequiredService<DiagnosticsViewModel>(), appContext),
            new SettingsTabView(services.GetRequiredService<SettingsViewModel>(), appContext),
        ];

        return new MainTuiWindow(
            services.GetRequiredService<MainWindowViewModel>(),
            appContext,
            services.GetRequiredService<TuiDialogService>(),
            tabs);
    }

    private static void RunExternalInteractiveCommand(PendingExternalCommand command)
    {
        Console.WriteLine($"Launching: {command.DisplayCommand}");
        try
        {
            ProcessStartInfo psi = new(command.FileName)
            {
                UseShellExecute = false,
            };
            foreach (string arg in command.Arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                Console.Error.WriteLine($"Failed to launch '{command.FileName}'.");
            }
            else
            {
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                {
                    Console.WriteLine();
                    Console.WriteLine($"Command exited with code {proc.ExitCode}. Press any key to return to DevTunnel UI...");
                    Console.ReadKey(intercept: true);
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error running '{command.FileName}': {ex.Message}");
            Console.WriteLine("Press any key to return to DevTunnel UI...");
            Console.ReadKey(intercept: true);
        }
    }

    private static PosixSignalRegistration? TryRegisterSigTerm(Action onSignal)
    {
        try
        {
            return PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
            {
                ctx.Cancel = true;
                onSignal();
            });
        }
        catch (PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static async Task DisposeSessionsGracefullyAsync(IServiceProvider services, TraceSourceRingBuffer trace)
    {
        try
        {
            ITunnelSessionManager sessionManager = services.GetRequiredService<ITunnelSessionManager>();
            await sessionManager.DisposeAllAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            trace.Log(TraceEventType.Warning, "TuiShutdown", $"Error stopping tunnel sessions: {ex.Message}");
        }

        try
        {
            IUserModeSshServerManager userSshd = services.GetRequiredService<IUserModeSshServerManager>();
            if (userSshd.IsSupported)
            {
                await userSshd.StopAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            trace.Log(TraceEventType.Warning, "TuiShutdown", $"Error stopping user-mode sshd: {ex.Message}");
        }

        try
        {
            services.GetRequiredService<StartupAutoHostCoordinator>().Dispose();
            services.GetRequiredService<MainWindowViewModel>().Dispose();
        }
        catch
        {
            // Best-effort cleanup on exit.
        }
    }
}
