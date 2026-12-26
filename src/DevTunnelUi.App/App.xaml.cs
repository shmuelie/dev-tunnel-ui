using System.Diagnostics;
using DevTunnelUi.App.Services;
using DevTunnelUi.Core;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace DevTunnelUi.App;

public partial class App : Application
{
    private readonly IHost host;
    private MainWindow? mainWindow;
    private TrayIconController? trayController;
    private DispatcherQueue? uiDispatcher;

    public App()
    {
        InitializeComponent();

        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(settings: null);
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        builder.Services.AddDevTunnelCore();
        builder.Services.AddDevTunnelViewModels();

        builder.Services.AddSingleton<WindowHandleService>();
        builder.Services.AddSingleton<IWindowHandleProvider>(sp => sp.GetRequiredService<WindowHandleService>());
        builder.Services.AddSingleton<WinUiDispatcher>();
        builder.Services.AddSingleton<IUiDispatcher>(sp => sp.GetRequiredService<WinUiDispatcher>());
        builder.Services.AddSingleton<IClipboardLauncher, ClipboardLauncher>();
        builder.Services.AddSingleton<ISshTerminalLauncher, SshTerminalLauncher>();
        builder.Services.AddSingleton<ILocalSshServerSetupLauncher, LocalSshServerSetupLauncher>();
        builder.Services.AddSingleton<IAppInfoProvider, AppInfoProvider>();
        builder.Services.AddSingleton<IStartupTaskService, StartupTaskService>();
        builder.Services.AddSingleton<WinUiDialogService>();
        builder.Services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<WinUiDialogService>());
        builder.Services.AddSingleton<ToastNotificationService>();
        builder.Services.AddSingleton<TrayIconController>();
        builder.Services.AddSingleton<MainWindow>();

#if DEBUG
        if (DemoScreenshotHarness.TryGetOutputDirectory() is not null)
        {
            DemoScreenshotHarness.ConfigureDemoServices(builder.Services);
        }
#endif

        host = builder.Build();
        Services = host.Services;

        UnhandledException += (_, e) =>
        {
            Services.GetRequiredService<TraceSourceRingBuffer>()
                .Log(TraceEventType.Critical, "App", $"Unhandled UI exception: {e.Exception}");
#if DEBUG
            string? captureOut = DemoScreenshotHarness.TryGetOutputDirectory();
            if (!string.IsNullOrWhiteSpace(captureOut))
            {
                try
                {
                    Directory.CreateDirectory(captureOut);
                    File.WriteAllText(Path.Combine(captureOut, "capture-error.log"), e.Exception.ToString());
                }
                catch { }
            }
#endif
        };
    }

    public static IServiceProvider Services { get; private set; } = null!;
    public static App? CurrentApp => Current as App;
    public bool IsQuitting { get; private set; }

    public static void NotifySecondInstanceActivated()
    {
        CurrentApp?.ShowDashboard();
    }

    public void ShowDashboard(string? navigateTag = null)
    {
        if (uiDispatcher is null || mainWindow is null)
        {
            return;
        }

        uiDispatcher.TryEnqueue(() =>
        {
            mainWindow.RestoreFromTray(navigateTag);
        });
    }

    public async Task QuitApplicationAsync()
    {
        if (IsQuitting)
        {
            return;
        }

        IsQuitting = true;
        TraceSourceRingBuffer trace = Services.GetRequiredService<TraceSourceRingBuffer>();
        trace.Log(TraceEventType.Information, "App", "Quit requested; shutting down active tunnel sessions...");

        try
        {
            ITunnelSessionManager sessionManager = Services.GetRequiredService<ITunnelSessionManager>();
            await sessionManager.DisposeAllAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            trace.Log(TraceEventType.Warning, "App", $"Error during session cleanup: {ex.Message}");
        }

        try
        {
            IUserModeSshServerManager userSshd = Services.GetRequiredService<IUserModeSshServerManager>();
            await userSshd.StopAsync();
        }
        catch (Exception ex)
        {
            trace.Log(TraceEventType.Warning, "App", $"Error stopping user-mode sshd: {ex.Message}");
        }

        if (mainWindow is not null)
        {
            await mainWindow.SaveWindowBoundsAsync();
        }

        Services.GetRequiredService<StartupAutoHostCoordinator>().Dispose();
        Services.GetRequiredService<MainWindowViewModel>().Dispose();
        trayController?.Dispose();
        Services.GetRequiredService<ToastNotificationService>().Dispose();
        host.Dispose();

        uiDispatcher?.TryEnqueue(() =>
        {
            mainWindow?.Close();
            Exit();
        });
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        uiDispatcher = DispatcherQueue.GetForCurrentThread();
        Services.GetRequiredService<WinUiDispatcher>().Queue = uiDispatcher;

        IAppSettingsStore settingsStore = Services.GetRequiredService<IAppSettingsStore>();
        AppSettings settings = await settingsStore.LoadAsync();

        IDevTunnelAuthService authService = Services.GetRequiredService<IDevTunnelAuthService>();
        bool allowNonProd = DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled();
        DevTunnelEnvironment effectiveEnvironment = DevTunnelEnvironmentPolicy.Normalize(settings.Environment, allowNonProd);
        authService.Configure(effectiveEnvironment, settings.ShareCliTokenCache, settings.AllowPlaintextTokenCache);

        ToastNotificationService toastService = Services.GetRequiredService<ToastNotificationService>();
        toastService.Initialize(() => ShowDashboard("sessions"));

        ITunnelSessionManager sessionManager = Services.GetRequiredService<ITunnelSessionManager>();
        sessionManager.NotificationRaised += (_, notification) =>
        {
            if (settingsStore.Current.EnableToastNotifications)
            {
                toastService.Show(notification.Title, notification.Message);
            }
        };

        mainWindow = Services.GetRequiredService<MainWindow>();
        Services.GetRequiredService<WinUiDialogService>().AttachWindow(mainWindow);

#if DEBUG
        string? screenshotDir = DemoScreenshotHarness.TryGetOutputDirectory();
        if (!string.IsNullOrWhiteSpace(screenshotDir))
        {
            mainWindow.Activate();
            try
            {
                await DemoScreenshotHarness.RunCaptureSequenceAsync(mainWindow, Services, screenshotDir);
            }
            finally
            {
                await QuitApplicationAsync();
            }

            return;
        }
#endif

        trayController = Services.GetRequiredService<TrayIconController>();
        trayController.Initialize(uiDispatcher, ShowDashboard, () => _ = QuitApplicationAsync());

        bool startMinimized = settings.StartMinimizedToTray
            || Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        if (!startMinimized)
        {
            mainWindow.Activate();
        }
        else
        {
            mainWindow.HideToTray();
        }

        // Warm-up account status silently in the background, then auto-host designated tunnels.
        _ = Task.Run(async () =>
        {
            try
            {
                await authService.RefreshCurrentAccountAsync();
            }
            catch (Exception ex)
            {
                Services.GetRequiredService<TraceSourceRingBuffer>()
                    .Log(TraceEventType.Warning, "Auth", $"Initial silent auth check failed: {ex.Message}");
            }

            try
            {
                StartupAutoHostCoordinator coordinator = Services.GetRequiredService<StartupAutoHostCoordinator>();
                StartupAutoHostResult result = await coordinator.RunStartupAutoHostAsync();
                if (result.SkippedNotSignedIn && settingsStore.Current.EnableToastNotifications)
                {
                    toastService.Show(
                        "Auto-host requires sign-in",
                        "Open DevTunnel UI and sign in on the Account page to auto-host your tunnels.");
                }
                else if (result.Failures.Count > 0 && settingsStore.Current.EnableToastNotifications)
                {
                    toastService.Show("Auto-host warning", result.Failures[0]);
                }
            }
            catch (Exception ex)
            {
                Services.GetRequiredService<TraceSourceRingBuffer>()
                    .Log(TraceEventType.Warning, "AutoHost", $"Startup auto-host failed: {ex.Message}");
            }
        });
    }
}
