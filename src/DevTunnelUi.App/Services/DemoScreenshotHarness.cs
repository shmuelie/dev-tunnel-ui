#if DEBUG
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace DevTunnelUi.App.Services;

internal static class DemoScreenshotHarness
{
    private const int TargetWidth = 1920;
    private const int TargetHeight = 1080;
    private const int DwmwaExtendedFrameBounds = 9;

    public static string? TryGetOutputDirectory(string[]? args = null)
    {
        string? fromArgs = ParseOutputDirectory(args ?? Environment.GetCommandLineArgs());
        if (!string.IsNullOrWhiteSpace(fromArgs))
        {
            return fromArgs;
        }

        try
        {
            Microsoft.Windows.AppLifecycle.AppActivationArguments activated =
                Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
            if (activated.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launchArgs
                && !string.IsNullOrWhiteSpace(launchArgs.Arguments))
            {
                return ParseOutputDirectory(SplitCommandLine(launchArgs.Arguments));
            }
        }
        catch
        {
            // Ignore when AppInstance activation data is unavailable.
        }

        return null;
    }

    private static string? ParseOutputDirectory(IReadOnlyList<string> argv)
    {
        for (int i = 0; i < argv.Count; i++)
        {
            if (string.Equals(argv[i], "--capture-screenshots", StringComparison.OrdinalIgnoreCase)
                && i + 1 < argv.Count
                && !string.IsNullOrWhiteSpace(argv[i + 1]))
            {
                return argv[i + 1].Trim('"');
            }
        }

        return null;
    }

    private static List<string> SplitCommandLine(string commandLine)
    {
        List<string> parts = [];
        System.Text.StringBuilder current = new();
        bool inQuotes = false;
        foreach (char c in commandLine)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString());
        }

        return parts;
    }

    public static void ConfigureDemoServices(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IAppSettingsStore, DemoSettingsStore>());
        services.Replace(ServiceDescriptor.Singleton<IDevTunnelAuthService, DemoAuthService>());
        services.Replace(ServiceDescriptor.Singleton<IDevTunnelManagementService, DemoManagementService>());
        services.Replace(ServiceDescriptor.Singleton<ITunnelSessionManager, DemoSessionManager>());
        services.Replace(ServiceDescriptor.Singleton<IDtsshService, DemoDtsshService>());
        services.Replace(ServiceDescriptor.Singleton<ISshConfigFileEditor, DemoSshConfigFileEditor>());
        services.Replace(ServiceDescriptor.Singleton<ILocalSshServerService, DemoLocalSshServerService>());
        services.Replace(ServiceDescriptor.Singleton<IUserModeSshServerManager, DemoUserModeSshServerManager>());
        services.Replace(ServiceDescriptor.Singleton<IStartupTaskService, DemoStartupTaskService>());
    }

    public static void SeedDiagnostics(TraceSourceRingBuffer trace)
    {
        trace.Log(TraceEventType.Information, "Auth", "Signed in via Windows Account Manager (WAM) as alex@contoso.com (shared CLI DPAPI cache).");
        trace.Log(TraceEventType.Information, "Management", "Loaded 4 tunnels from cluster usw2 (US West 2) in 142 ms.");
        trace.Log(TraceEventType.Information, "Session.Host", "TunnelRelayTunnelHost connected for api-gateway-dev.usw2 (forwarding ports 5001/https, 8080/http).");
        trace.Log(TraceEventType.Information, "Ssh.UserMode", "Started loopback user-mode sshd.exe on 127.0.0.1:2222 (PID 4812, Job Object bound).");
        trace.Log(TraceEventType.Information, "Session.Host", "TunnelRelayTunnelHost connected for workstation-ssh.usw2 (owner-only SSH port 2222).");
        trace.Log(TraceEventType.Information, "Session.Client", "TunnelRelayTunnelClient connected to staging-db.eus2 (local listener 127.0.0.1:5432 -> remote :5432).");
        trace.Log(TraceEventType.Information, "AutoHost", "Startup auto-host completed: 2 pinned tunnels active, 0 failures.");
    }

    public static async Task RunCaptureSequenceAsync(MainWindow window, IServiceProvider services, string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        SeedDiagnostics(services.GetRequiredService<TraceSourceRingBuffer>());

        // Ensure no real machine/user names appear in SSH client snippets
        SshHostViewModel sshHostVm = services.GetRequiredService<SshHostViewModel>();
        sshHostVm.ClientUserName = "alex";
        sshHostVm.NewTunnelName = "dev-workstation-ssh";

        // Size window so the visible DWM extended frame is exact 1920x1080
        window.PrepareForExactScreenshotCapture(TargetWidth, TargetHeight);
        await Task.Delay(700);
        window.PrepareForExactScreenshotCapture(TargetWidth, TargetHeight);
        await Task.Delay(500);

        // 1. Tunnels dashboard
        window.NavigateTo("tunnels");
        await Task.Delay(1200);
        TunnelsViewModel tunnelsVm = services.GetRequiredService<TunnelsViewModel>();
        if (tunnelsVm.SelectedTunnel is null && tunnelsVm.FilteredTunnels.Count > 0)
        {
            tunnelsVm.SelectedTunnel = tunnelsVm.FilteredTunnels[0];
        }
        await Task.Delay(800);
        CaptureWindow(window, Path.Combine(outputDirectory, "01-tunnels.png"));

        // 2. Active Sessions
        window.NavigateTo("sessions");
        await Task.Delay(1200);
        CaptureWindow(window, Path.Combine(outputDirectory, "02-active-sessions.png"));

        // 3. SSH — This Machine (Host)
        window.NavigateTo("ssh");
        await Task.Delay(1300);
        sshHostVm.ClientUserName = "alex";
        await Task.Delay(400);
        CaptureWindow(window, Path.Combine(outputDirectory, "03-ssh-host.png"));

        // 4. SSH — Remote Hosts (dtssh)
        window.SelectSshRemoteTabForScreenshot();
        SshConfigViewModel sshConfigVm = services.GetRequiredService<SshConfigViewModel>();
        if (sshConfigVm.SelectedEntry is null && sshConfigVm.Entries.Count > 0)
        {
            sshConfigVm.SelectedEntry = sshConfigVm.Entries[0];
        }
        await Task.Delay(900);
        CaptureWindow(window, Path.Combine(outputDirectory, "04-ssh-remote.png"));

        // 5. Account
        window.NavigateTo("account");
        await Task.Delay(1100);
        CaptureWindow(window, Path.Combine(outputDirectory, "05-account.png"));

        // 6. Quotas & Logs
        window.NavigateTo("diagnostics");
        await Task.Delay(1200);
        CaptureWindow(window, Path.Combine(outputDirectory, "06-diagnostics.png"));

        // 7. Settings
        window.NavigateTo("settings");
        await Task.Delay(1100);
        CaptureWindow(window, Path.Combine(outputDirectory, "07-settings.png"));
    }

    internal static void AdjustWindowToExactVisibleSize(nint hwnd, AppWindow appWindow, int desiredWidth, int desiredHeight)
    {
        appWindow.Show();
        if (appWindow.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State != OverlappedPresenterState.Restored)
            {
                presenter.Restore();
            }

            presenter.IsAlwaysOnTop = true;
        }

        // First move/resize at (0,0) so we can measure the DWM invisible border delta
        appWindow.MoveAndResize(new RectInt32(0, 0, desiredWidth, desiredHeight));
        PInvoke.SetForegroundWindow(new HWND(hwnd));

        if (TryGetExtendedFrameBounds(hwnd, out NativeRect ext))
        {
            PointInt32 winPos = appWindow.Position;
            SizeInt32 winSize = appWindow.Size;
            int borderLeft = ext.Left - winPos.X;
            int borderTop = ext.Top - winPos.Y;
            int borderW = winSize.Width - (ext.Right - ext.Left);
            int borderH = winSize.Height - (ext.Bottom - ext.Top);
            if (borderW >= 0 && borderW <= 40 && borderH >= 0 && borderH <= 40)
            {
                appWindow.MoveAndResize(new RectInt32(-borderLeft, -borderTop, desiredWidth + borderW, desiredHeight + borderH));
            }
        }
    }

    private static void CaptureWindow(MainWindow window, string destinationPath)
    {
        nint hwnd = window.GetNativeHandleForScreenshot();
        PInvoke.SetForegroundWindow(new HWND(hwnd));

        int left;
        int top;
        int width;
        int height;

        if (TryGetExtendedFrameBounds(hwnd, out NativeRect rect))
        {
            left = rect.Left;
            top = rect.Top;
            width = rect.Right - rect.Left;
            height = rect.Bottom - rect.Top;
        }
        else
        {
            PointInt32 pos = window.AppWindow.Position;
            SizeInt32 sz = window.AppWindow.Size;
            left = pos.X;
            top = pos.Y;
            width = sz.Width;
            height = sz.Height;
        }

        using Bitmap raw = new(width, height, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(raw))
        {
            g.CopyFromScreen(left, top, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
        }

        if (width == TargetWidth && height == TargetHeight)
        {
            raw.Save(destinationPath, ImageFormat.Png);
            return;
        }

        using Bitmap normalized = new(TargetWidth, TargetHeight, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(normalized))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(raw, new Rectangle(0, 0, TargetWidth, TargetHeight));
        }

        normalized.Save(destinationPath, ImageFormat.Png);
    }

    private static bool TryGetExtendedFrameBounds(nint hwnd, out NativeRect rect)
    {
        rect = default;
        int hr = DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out rect, Marshal.SizeOf<NativeRect>());
        return hr == 0 && (rect.Right - rect.Left) > 100 && (rect.Bottom - rect.Top) > 100;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int dwAttribute, out NativeRect pvAttribute, int cbAttribute);

    private static class DemoData
    {
        public static readonly DateTimeOffset Now = new(2026, 12, 24, 15, 0, 0, TimeSpan.FromHours(-8));

        public static List<Tunnel> CreateTunnels()
        {
            Tunnel apiGateway = new()
            {
                TunnelId = "api-gateway-dev",
                ClusterId = "usw2",
                Name = "api-gateway-dev",
                Description = "Local ASP.NET Core API & Swagger preview tunnel",
                Domain = "devtunnels.ms",
                Labels = ["backend", "dotnet", "https"],
                Created = Now.AddDays(-6).UtcDateTime,
                Status = new TunnelStatus
                {
                    HostConnectionCount = 1,
                    ClientConnectionCount = 2,
                },
                AccessControl = new TunnelAccessControl
                {
                    Entries =
                    [
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Organizations,
                            Provider = "microsoft",
                            Subjects = ["contoso.com"],
                            Scopes = [TunnelAccessScopes.Connect],
                        },
                    ],
                },
                Ports =
                [
                    new TunnelPort
                    {
                        TunnelId = "api-gateway-dev",
                        ClusterId = "usw2",
                        PortNumber = 5001,
                        Protocol = TunnelProtocol.Https,
                        PortForwardingUris = ["https://api-gateway-dev-5001.usw2.devtunnels.ms"],
                        InspectionUri = "https://api-gateway-dev-5001-inspect.usw2.devtunnels.ms",
                        Status = new TunnelPortStatus { ClientConnectionCount = 2 },
                    },
                    new TunnelPort
                    {
                        TunnelId = "api-gateway-dev",
                        ClusterId = "usw2",
                        PortNumber = 8080,
                        Protocol = TunnelProtocol.Http,
                        PortForwardingUris = ["https://api-gateway-dev-8080.usw2.devtunnels.ms"],
                        Status = new TunnelPortStatus { ClientConnectionCount = 0 },
                    },
                ],
            };

            Tunnel workstationSsh = new()
            {
                TunnelId = "workstation-ssh",
                ClusterId = "usw2",
                Name = "workstation-ssh",
                Description = "Private owner-only OpenSSH tunnel for DEV-WORKSTATION",
                Domain = "devtunnels.ms",
                Labels = ["ssh", "workstation", "auto-host"],
                Created = Now.AddDays(-14).UtcDateTime,
                Status = new TunnelStatus
                {
                    HostConnectionCount = 1,
                    ClientConnectionCount = 1,
                },
                AccessControl = new TunnelAccessControl
                {
                    Entries = [],
                },
                Ports =
                [
                    new TunnelPort
                    {
                        TunnelId = "workstation-ssh",
                        ClusterId = "usw2",
                        PortNumber = 2222,
                        Protocol = TunnelProtocol.Auto,
                        Status = new TunnelPortStatus { ClientConnectionCount = 1 },
                    },
                ],
            };

            Tunnel docsPreview = new()
            {
                TunnelId = "docs-preview",
                ClusterId = "eus2",
                Name = "docs-preview",
                Description = "DocFX documentation site review tunnel",
                Domain = "devtunnels.ms",
                Labels = ["docs", "web"],
                Created = Now.AddDays(-2).UtcDateTime,
                Status = new TunnelStatus
                {
                    HostConnectionCount = 0,
                    ClientConnectionCount = 0,
                },
                AccessControl = new TunnelAccessControl
                {
                    Entries =
                    [
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Anonymous,
                            Subjects = [],
                            Scopes = [TunnelAccessScopes.Connect],
                        },
                    ],
                },
                Ports =
                [
                    new TunnelPort
                    {
                        TunnelId = "docs-preview",
                        ClusterId = "eus2",
                        PortNumber = 8081,
                        Protocol = TunnelProtocol.Http,
                        PortForwardingUris = ["https://docs-preview-8081.eus2.devtunnels.ms"],
                    },
                ],
            };

            Tunnel stagingDb = new()
            {
                TunnelId = "staging-db",
                ClusterId = "eus2",
                Name = "staging-db",
                Description = "Shared PostgreSQL tunnel for integration testing",
                Domain = "devtunnels.ms",
                Labels = ["database", "tcp"],
                Created = Now.AddDays(-9).UtcDateTime,
                Status = new TunnelStatus
                {
                    HostConnectionCount = 1,
                    ClientConnectionCount = 1,
                },
                AccessControl = new TunnelAccessControl
                {
                    Entries =
                    [
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Organizations,
                            Provider = "microsoft",
                            Subjects = ["contoso.com"],
                            Scopes = [TunnelAccessScopes.Connect],
                        },
                    ],
                },
                Ports =
                [
                    new TunnelPort
                    {
                        TunnelId = "staging-db",
                        ClusterId = "eus2",
                        PortNumber = 5432,
                        Protocol = TunnelProtocol.Auto,
                        Status = new TunnelPortStatus { ClientConnectionCount = 1 },
                    },
                ],
            };

            return [apiGateway, workstationSsh, docsPreview, stagingDb];
        }
    }

    private sealed class DemoSettingsStore : IAppSettingsStore
    {
        public string FilePath => @"C:\Users\alex\AppData\Local\DevTunnelUi\settings.json";

        public AppSettings Current { get; private set; } = new()
        {
            Environment = DevTunnelEnvironment.Production,
            Theme = AppThemePreference.Dark,
            ShareCliTokenCache = true,
            StartWithWindows = true,
            StartMinimizedToTray = false,
            MinimizeToTrayOnClose = true,
            EnableToastNotifications = true,
            AutoReconnect = true,
            DefaultPortProtocol = "auto",
            MachineSshHostMode = MachineSshHostMode.UserMode,
            UserModeSshPort = 2222,
            MachineSshTunnelId = "workstation-ssh",
            MachineSshClusterId = "usw2",
            PinnedTunnels =
            [
                new PinnedTunnelEntry
                {
                    TunnelId = "api-gateway-dev",
                    ClusterId = "usw2",
                    DisplayName = "api-gateway-dev",
                    DefaultPorts = [5001, 8080],
                    AutoHostOnStartup = true,
                },
                new PinnedTunnelEntry
                {
                    TunnelId = "workstation-ssh",
                    ClusterId = "usw2",
                    DisplayName = "workstation-ssh",
                    DefaultPorts = [2222],
                    AutoHostOnStartup = true,
                },
            ],
        };

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, settings);
            return Task.CompletedTask;
        }
    }

    private sealed class DemoAuthService : IDevTunnelAuthService
    {
        public AccountInfo CurrentAccount { get; } = new()
        {
            Provider = AuthProviderKind.Microsoft,
            Status = AuthTokenStatus.Valid,
            Username = "alex@contoso.com",
            TenantId = "72f988bf-86f1-41af-91ab-2d7cd011db47",
            ObjectId = "a4b8c2d0-1122-4455-99aa-bbccddeeff00",
            AccessToken = "demo-token-not-real",
            ExpiresAt = DemoData.Now.AddHours(6),
            TokenCachePath = @"C:\Users\alex\AppData\Local\DevTunnels\msal.cache",
        };

        public DevTunnelEnvironment CurrentEnvironment => DevTunnelEnvironment.Production;
        public bool ShareCliTokenCache => true;

        public event EventHandler<AccountInfo>? AccountChanged;

        public Task<AccountInfo> RefreshCurrentAccountAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentAccount);

        public Task<AuthenticationHeaderValue?> GetAuthorizationHeaderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<AuthenticationHeaderValue?>(new AuthenticationHeaderValue("Bearer", CurrentAccount.AccessToken));

        public Task<AccountInfo> SignInMicrosoftAsync(DeviceCodeCallback? deviceCodeCallback = null, bool preferDeviceCode = false, CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentAccount);

        public Task<AccountInfo> SignInGitHubAsync(DeviceCodeCallback deviceCodeCallback, CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentAccount);

        public Task<AccountInfo> SignInWithAccessTokenAsync(string accessToken, CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentAccount);

        public Task SignOutAsync(CancellationToken cancellationToken = default)
        {
            AccountChanged?.Invoke(this, AccountInfo.SignedOut);
            return Task.CompletedTask;
        }

        public void Configure(DevTunnelEnvironment environment, bool shareCliTokenCache, bool allowPlaintextTokenCache = false) { }
    }

    private sealed class DemoManagementService : IDevTunnelManagementService
    {
        private readonly List<Tunnel> tunnels = DemoData.CreateTunnels();

        public Task<IReadOnlyList<Tunnel>> ListTunnelsAsync(
            string? clusterId = null,
            bool ownedTunnelsOnly = true,
            string[]? labels = null,
            bool requireAllLabels = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Tunnel>>(tunnels);

        public Task<Tunnel?> GetTunnelAsync(
            string tunnelId,
            string? clusterId = null,
            bool includePorts = true,
            bool includeAccessControl = true,
            string[]? tokenScopes = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(tunnels.FirstOrDefault(t => string.Equals(t.TunnelId, tunnelId, StringComparison.OrdinalIgnoreCase)));

        public Task<bool> CheckNameAvailabilityAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<Tunnel> CreateTunnelAsync(CreateTunnelRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(tunnels[0]);

        public Task<Tunnel> UpdateTunnelAsync(Tunnel tunnel, CancellationToken cancellationToken = default) =>
            Task.FromResult(tunnel);

        public Task<bool> DeleteTunnelAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<IReadOnlyList<TunnelPort>> ListPortsAsync(Tunnel tunnel, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TunnelPort>>(tunnel.Ports ?? []);

        public Task<TunnelPort> UpsertPortAsync(Tunnel tunnel, UpsertPortRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TunnelPort { PortNumber = request.PortNumber, Protocol = request.Protocol });

        public Task<bool> DeletePortAsync(Tunnel tunnel, ushort portNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<IReadOnlyList<AccessRuleView>> GetAccessRulesAsync(Tunnel tunnel, CancellationToken cancellationToken = default)
        {
            List<AccessRuleView> rules = [];
            TunnelAccessControlEntry[]? entries = tunnel.AccessControl?.Entries;
            if (entries is not null)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    TunnelAccessControlEntry e = entries[i];
                    string subjects = e.Subjects is { Length: > 0 } ? string.Join(", ", e.Subjects) : e.Type.ToString();
                    string scopes = e.Scopes is { Length: > 0 } ? string.Join(", ", e.Scopes) : "connect";
                    rules.Add(new AccessRuleView(i, e.Type, subjects, scopes, e.Provider, e.Organization, e.IsDeny, e.IsInherited, e));
                }
            }

            return Task.FromResult<IReadOnlyList<AccessRuleView>>(rules);
        }

        public Task<Tunnel> AddAccessRuleAsync(Tunnel tunnel, AccessRuleInput input, CancellationToken cancellationToken = default) =>
            Task.FromResult(tunnel);

        public Task<Tunnel> RemoveAccessRuleAsync(Tunnel tunnel, int ruleIndex, CancellationToken cancellationToken = default) =>
            Task.FromResult(tunnel);

        public Task<IReadOnlyList<MintedAccessToken>> MintAccessTokensAsync(Tunnel tunnel, string[] scopes, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MintedAccessToken>>([]);

        public Task<IReadOnlyList<ClusterDetails>> ListClustersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClusterDetails>>(
            [
                new ClusterDetails("usw2", "https://usw2-data.rel.tunnels.api.visualstudio.com", "West US 2"),
                new ClusterDetails("eus2", "https://eus2-data.rel.tunnels.api.visualstudio.com", "East US 2"),
                new ClusterDetails("weu", "https://weu-data.rel.tunnels.api.visualstudio.com", "West Europe"),
            ]);

        public Task<ClusterRecommendationResponse?> GetClusterRecommendationsAsync(string? preferredClusterId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<ClusterRecommendationResponse?>(null);

        public Task<IReadOnlyList<QuotaSummary>> ListUserLimitsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<QuotaSummary>>(
            [
                new QuotaSummary("Tunnels", 4, 10, "User", null, null),
                new QuotaSummary("PortsPerTunnel", 2, 10, "Tunnel", null, null),
                new QuotaSummary("HostConnections", 2, 10, "User", null, null),
                new QuotaSummary("ClientConnections", 3, 25, "User", null, null),
            ]);
    }

    private sealed class DemoSessionManager : ITunnelSessionManager
    {
        private readonly List<TunnelSessionSnapshot> sessions;

        public DemoSessionManager()
        {
            List<Tunnel> tunnels = DemoData.CreateTunnels();
            Tunnel api = tunnels[0];
            Tunnel ssh = tunnels[1];
            Tunnel db = tunnels[3];

            sessions =
            [
                new TunnelSessionSnapshot(
                    "host:usw2:api-gateway-dev",
                    TunnelSessionKind.Host,
                    "api-gateway-dev",
                    "usw2",
                    "api-gateway-dev (usw2)",
                    ConnectionStatus.Connected,
                    DemoData.Now.AddMinutes(-38),
                    DemoData.Now.AddSeconds(-12),
                    null,
                    [
                        new ActiveForwardedPort(5001, "https", 5001, "https://api-gateway-dev-5001.usw2.devtunnels.ms", "https://api-gateway-dev-5001-inspect.usw2.devtunnels.ms"),
                        new ActiveForwardedPort(8080, "http", 8080, "https://api-gateway-dev-8080.usw2.devtunnels.ms", null),
                    ],
                    [
                        "14:22:10 Connected to Dev Tunnels relay usw2 (TLS 1.3)",
                        "14:22:11 Forwarding localhost:5001 (https) -> api-gateway-dev-5001.usw2.devtunnels.ms",
                        "14:22:11 Forwarding localhost:8080 (http) -> api-gateway-dev-8080.usw2.devtunnels.ms",
                        "14:49:04 Client connected (contoso.com organization policy matched)",
                    ],
                    api),
                new TunnelSessionSnapshot(
                    "host:usw2:workstation-ssh",
                    TunnelSessionKind.Host,
                    "workstation-ssh",
                    "usw2",
                    "workstation-ssh (usw2)",
                    ConnectionStatus.Connected,
                    DemoData.Now.AddHours(-2),
                    DemoData.Now.AddSeconds(-5),
                    null,
                    [
                        new ActiveForwardedPort(2222, "auto", 2222, null, null),
                    ],
                    [
                        "13:01:02 User-mode sshd verified on 127.0.0.1:2222 (PID 4812)",
                        "13:01:03 TunnelRelayTunnelHost connected (owner-only ACL)",
                        "14:55:19 OpenSSH client authenticated via Ed25519 key",
                    ],
                    ssh),
                new TunnelSessionSnapshot(
                    "client:eus2:staging-db",
                    TunnelSessionKind.Client,
                    "staging-db",
                    "eus2",
                    "staging-db (eus2)",
                    ConnectionStatus.Connected,
                    DemoData.Now.AddMinutes(-19),
                    DemoData.Now.AddSeconds(-3),
                    null,
                    [
                        new ActiveForwardedPort(5432, "auto", 5432, null, null),
                    ],
                    [
                        "14:41:08 Connected to staging-db.eus2 relay",
                        "14:41:09 Local TCP listener active on 127.0.0.1:5432 -> remote :5432",
                    ],
                    db),
            ];
        }

        public IReadOnlyList<TunnelSessionSnapshot> Sessions => sessions;
        public int ActiveHostCount => 2;
        public int ActiveClientCount => 1;
        public bool HasWarningOrError => false;

        public event EventHandler? SessionsChanged;
        public event EventHandler<TunnelSessionNotification>? NotificationRaised;

        public Task<TunnelSessionSnapshot> StartHostingAsync(Tunnel tunnel, bool autoReconnect = true, CancellationToken cancellationToken = default) =>
            Task.FromResult(sessions[0]);

        public Task<TunnelSessionSnapshot> QuickHostAsync(ushort[] ports, string protocol = "auto", bool allowAnonymous = false, string? name = null, bool autoReconnect = true, CancellationToken cancellationToken = default) =>
            Task.FromResult(sessions[0]);

        public Task RefreshHostedPortsAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task StopHostingAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<TunnelSessionSnapshot> StartConnectingAsync(string tunnelId, string? clusterId = null, string? accessToken = null, bool autoReconnect = true, CancellationToken cancellationToken = default) =>
            Task.FromResult(sessions[2]);

        public Task StopConnectingAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task StopSessionAsync(string sessionKey, CancellationToken cancellationToken = default)
        {
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            NotificationRaised?.Invoke(this, new TunnelSessionNotification(sessionKey, TunnelSessionKind.Host, "Stopped", "Session stopped", SessionNotificationSeverity.Info));
            return Task.CompletedTask;
        }

        public Task DisposeAllAsync(TimeSpan? timeout = null) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class DemoDtsshService : IDtsshService
    {
        private readonly DtsshService inner = new(_ => false, () => null, () => null, () => null);

        public DtsshDetectionResult Detect(string? configuredPath = null) =>
            new(
                IsAvailable: true,
                ResolvedPath: @"C:\Users\alex\AppData\Local\Microsoft\WindowsApps\devtunnelui-ssh.exe",
                StatusText: "Built-in devtunnelui-ssh.exe ProxyCommand ready",
                Source: DtsshSourceKind.Bundled,
                CommandToken: DtsshService.BundledAliasName);

        public string ResolveTunnelTarget(Tunnel tunnel, bool preferGlobalName = false) =>
            inner.ResolveTunnelTarget(tunnel, preferGlobalName);

        public string ResolveTunnelTarget(string? tunnelName, string? tunnelId, string? clusterId, bool preferGlobalName = false) =>
            inner.ResolveTunnelTarget(tunnelName, tunnelId, clusterId, preferGlobalName);

        public bool IsSshPortCandidate(TunnelPort port) => inner.IsSshPortCandidate(port);

        public string BuildDefaultHostAlias(Tunnel tunnel, ushort port) => inner.BuildDefaultHostAlias(tunnel, port);

        public string BuildProxyCommand(string tunnelTarget, ushort port = 22, string? executablePath = null, int? connectTimeoutSeconds = null) =>
            inner.BuildProxyCommand(tunnelTarget, port, executablePath ?? DtsshService.BundledAliasName, connectTimeoutSeconds);

        public string BuildOpenSshTokenProxyCommand(string? executablePath = null, int? connectTimeoutSeconds = null) =>
            inner.BuildOpenSshTokenProxyCommand(executablePath ?? DtsshService.BundledAliasName, connectTimeoutSeconds);

        public string BuildSshCommand(string tunnelTarget, ushort port = 22, string? userName = null, string? executablePath = null, int? connectTimeoutSeconds = null) =>
            inner.BuildSshCommand(tunnelTarget, port, userName, executablePath ?? DtsshService.BundledAliasName, connectTimeoutSeconds);

        public string BuildSshConfigSnippet(
            string hostAlias,
            string tunnelTarget,
            ushort port = 22,
            string? userName = null,
            string? executablePath = null,
            int? connectTimeoutSeconds = null,
            bool useOpenSshTokens = false,
            string? identityFile = null) =>
            inner.BuildSshConfigSnippet(
                hostAlias,
                tunnelTarget,
                port,
                userName,
                executablePath ?? DtsshService.BundledAliasName,
                connectTimeoutSeconds,
                useOpenSshTokens,
                identityFile);
    }

    private sealed class DemoSshConfigFileEditor : ISshConfigFileEditor
    {
        private readonly List<SshConfigEntry> entries =
        [
            new SshConfigEntry(
                HostAlias: "workstation-dev",
                HostName: "workstation-ssh.usw2",
                User: "alex",
                Port: 2222,
                IdentityFile: "~/.ssh/id_ed25519",
                ProxyCommand: "devtunnelui-ssh.exe --tunnel %h --port %p",
                IsManaged: true,
                UsesOpenSshTokens: true,
                RawBlock: "Host workstation-dev\n    HostName workstation-ssh.usw2\n    User alex\n    Port 2222\n    IdentityFile ~/.ssh/id_ed25519\n    ProxyCommand devtunnelui-ssh.exe --tunnel %h --port %p"),
            new SshConfigEntry(
                HostAlias: "gpu-buildbox",
                HostName: "buildbox-linux.eus2",
                User: "dev",
                Port: 22,
                IdentityFile: "~/.ssh/id_ed25519",
                ProxyCommand: "devtunnelui-ssh.exe --tunnel %h --port %p",
                IsManaged: true,
                UsesOpenSshTokens: true,
                RawBlock: "Host gpu-buildbox\n    HostName buildbox-linux.eus2\n    User dev\n    Port 22\n    IdentityFile ~/.ssh/id_ed25519\n    ProxyCommand devtunnelui-ssh.exe --tunnel %h --port %p"),
            new SshConfigEntry(
                HostAlias: "staging-bastion",
                HostName: "staging-ssh.weu",
                User: "ops",
                Port: 22,
                IdentityFile: null,
                ProxyCommand: "devtunnelui-ssh.exe --tunnel staging-ssh.weu --port 22",
                IsManaged: true,
                UsesOpenSshTokens: false,
                RawBlock: "Host staging-bastion\n    HostName staging-ssh.weu\n    User ops\n    Port 22\n    ProxyCommand devtunnelui-ssh.exe --tunnel staging-ssh.weu --port 22"),
        ];

        public string DefaultConfigPath => @"C:\Users\alex\.ssh\config";

        public IReadOnlyList<SshConfigEntry> ParseDtsshEntries(string content) => entries;

        public Task<IReadOnlyList<SshConfigEntry>> ReadEntriesAsync(string? configPath = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SshConfigEntry>>(entries);

        public string UpsertManagedBlock(string existingContent, string hostAlias, string snippet) => existingContent;
        public string RemoveManagedBlock(string existingContent, string hostAlias) => existingContent;

        public Task<string> SaveManagedEntryAsync(string hostAlias, string snippet, string? configPath = null, string? previousHostAlias = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(DefaultConfigPath);

        public Task<string> RemoveManagedEntryAsync(string hostAlias, string? configPath = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(DefaultConfigPath);
    }

    private sealed class DemoLocalSshServerService : ILocalSshServerService
    {
        public LocalSshServerStatus Inspect() =>
            new(
                IsOpenSshServerInstalled: true,
                SshdExecutablePath: @"C:\Windows\System32\OpenSSH\sshd.exe",
                ServiceState: SshdServiceState.Running,
                ServiceStartType: SshdServiceStartType.Automatic,
                Config: new SshdConfigInfo(
                    ConfigPath: @"C:\ProgramData\ssh\sshd_config",
                    ConfigExists: true,
                    ConfigReadable: true,
                    EffectivePort: 22,
                    PubkeyAuthentication: true,
                    PasswordAuthentication: false,
                    HasAdminAuthorizedKeysMatch: false),
                IsCurrentUserAdministrator: false,
                ActiveAuthorizedKeysPath: @"C:\Users\alex\.ssh\authorized_keys",
                ActiveAuthorizedKeysExists: true,
                SuggestedUsernames: ["alex"],
                SummaryText: "Windows OpenSSH Server (sshd) is installed and running on Port 22.",
                HostKeyFingerprints:
                [
                    new SshHostKeyFingerprint(
                        "ssh-ed25519",
                        "ED25519",
                        "SHA256:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU",
                        @"C:\ProgramData\ssh\ssh_host_ed25519_key.pub"),
                ]);

        public Task<string> AppendStandardUserAuthorizedKeyAsync(string publicKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(@"C:\Users\alex\.ssh\authorized_keys");
    }

    private sealed class DemoUserModeSshServerManager : IUserModeSshServerManager
    {
        public UserModeSshStatus CurrentStatus { get; } = new(
            IsRunning: true,
            Port: 2222,
            ProcessId: 4812,
            SshdExecutablePath: @"C:\Windows\System32\OpenSSH\sshd.exe",
            ConfigPath: @"C:\Users\alex\AppData\Local\DevTunnelUi\ssh\sshd_config",
            AuthorizedKeysPath: @"C:\Users\alex\.ssh\authorized_keys",
            LastError: null,
            RecentLogs:
            [
                "Server listening on 127.0.0.1 port 2222.",
                "Accepted publickey for alex from 127.0.0.1 port 53104 ssh2: ED25519 SHA256:demoKeyFingerprint",
            ],
            HostKeyFingerprints:
            [
                new SshHostKeyFingerprint(
                    "ssh-ed25519",
                    "ED25519",
                    "SHA256:47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU",
                    @"C:\Users\alex\AppData\Local\DevTunnelUi\ssh\ssh_host_ed25519_key.pub"),
            ]);

        public event EventHandler? StatusChanged;

        public string? DetectSshdExecutable(string? configuredPath = null) => @"C:\Windows\System32\OpenSSH\sshd.exe";

        public Task<UserModeSshStatus> StartAsync(ushort? preferredPort = null, string? configuredSshdPath = null, string? authorizedKeysPath = null, CancellationToken cancellationToken = default)
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(CurrentStatus);
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class DemoStartupTaskService : IStartupTaskService
    {
        public Task<StartupTaskStatusInfo> GetStatusAsync() =>
            Task.FromResult(new StartupTaskStatusInfo(
                IsSupported: true,
                IsEnabled: true,
                StatusText: "Enabled — DevTunnel UI starts automatically when you sign in to Windows"));

        public Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable) => GetStatusAsync();
    }
}
#endif
