using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.Tests.Fakes;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class StartupAutoHostTests
{
    [Fact]
    public async Task PinnedTunnelEntry_AutoHostDefaultsToFalseForLegacySettingsJson()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"autohost-legacy-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempFile, """
                {
                  "pinnedTunnels": [
                    { "tunnelId": "t1", "clusterId": "usw2", "displayName": "legacy" }
                  ]
                }
                """);
            JsonAppSettingsStore store = new(tempFile);
            AppSettings loaded = await store.LoadAsync();
            PinnedTunnelEntry entry = Assert.Single(loaded.PinnedTunnels);
            Assert.False(entry.AutoHostOnStartup);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task Coordinator_HostsOnlyOptedInTunnels_IsolatesFailures_AndStartsUserModeSshd()
    {
        WeakReferenceMessenger messenger = new();
        List<BannerMessage> banners = [];
        object recipient = new();
        messenger.Register<BannerMessage>(recipient, (_, m) => banners.Add(m));

        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-ssh", ClusterId = "usw2", Name = "my-pc" });
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-manual", ClusterId = "usw2", Name = "manual-only" });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        FakeUserModeSshServerManager userSsh = new();

        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            MachineSshHostMode = MachineSshHostMode.UserMode,
            UserModeSshPort = 2222,
            MachineSshTunnelId = "t-ssh",
            MachineSshClusterId = "usw2",
            PinnedTunnels =
            [
                new PinnedTunnelEntry { TunnelId = "t-missing", ClusterId = "usw2", DisplayName = "deleted", AutoHostOnStartup = true },
                new PinnedTunnelEntry { TunnelId = "t-ssh", ClusterId = "usw2", DisplayName = "my-pc", AutoHostOnStartup = true },
                new PinnedTunnelEntry { TunnelId = "t-manual", ClusterId = "usw2", DisplayName = "manual-only", AutoHostOnStartup = false },
            ],
        });

        using StartupAutoHostCoordinator coordinator = new(
            settings,
            auth,
            mgmt,
            sessions,
            trace,
            messenger,
            userSsh);

        StartupAutoHostResult result = await coordinator.RunStartupAutoHostAsync();

        Assert.False(result.SkippedNotSignedIn);
        Assert.Equal(1, result.StartedCount);
        Assert.Single(result.Failures);
        Assert.Contains("deleted", result.Failures[0]);
        Assert.Equal(1, userSsh.StartCalls);
        Assert.Equal((ushort)2222, userSsh.LastRequestedPort);
        Assert.Equal(1, sessions.ActiveHostCount);
        Assert.Equal("t-ssh", Assert.Single(sessions.Sessions).TunnelId);
        Assert.Contains(banners, b => b.Severity == BannerSeverity.Warning);

        // Re-running is idempotent and does not duplicate already-running sessions.
        StartupAutoHostResult second = await coordinator.RunStartupAutoHostAsync();
        Assert.Equal(0, second.StartedCount);
        Assert.Equal(1, second.SkippedAlreadyRunningCount);
        Assert.Equal(1, sessions.ActiveHostCount);
    }

    [Fact]
    public async Task Coordinator_HandlesSignedOutGracefullyWithoutInteractiveLogin()
    {
        WeakReferenceMessenger messenger = new();
        BannerMessage? received = null;
        object recipient = new();
        messenger.Register<BannerMessage>(recipient, (_, m) => received = m);

        FakeAuthService auth = new() { CurrentAccount = AccountInfo.SignedOut };
        FakeTunnelManagementClient fakeMgmt = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);

        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            PinnedTunnels =
            [
                new PinnedTunnelEntry { TunnelId = "t1", ClusterId = "usw2", AutoHostOnStartup = true },
            ],
        });

        using StartupAutoHostCoordinator coordinator = new(settings, auth, mgmt, sessions, trace, messenger);
        StartupAutoHostResult result = await coordinator.RunStartupAutoHostAsync();

        Assert.True(result.SkippedNotSignedIn);
        Assert.Equal(0, result.StartedCount);
        Assert.NotNull(received);
        Assert.True(received!.ShowAccountAction);
    }

    [Fact]
    public async Task Coordinator_RetriesOnceOnNetworkReconnectWithoutDuplicatingSessions()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-net", ClusterId = "usw2", Name = "net-app" });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new()
        {
            FailNextHostConnectWith = new HttpRequestException("Offline at boot"),
        };
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);

        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            PinnedTunnels =
            [
                new PinnedTunnelEntry { TunnelId = "t-net", ClusterId = "usw2", DisplayName = "net-app", AutoHostOnStartup = true },
            ],
        });

        TaskCompletionSource hosted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sessions.SessionsChanged += (_, _) =>
        {
            if (sessions.ActiveHostCount == 1)
            {
                hosted.TrySetResult();
            }
        };

        using StartupAutoHostCoordinator coordinator = new(settings, auth, mgmt, sessions, trace, messenger);

        StartupAutoHostResult first = await coordinator.RunStartupAutoHostAsync();
        Assert.Equal(0, first.StartedCount);
        Assert.Equal(1, coordinator.PendingOfflineRetryCount);

        // Network returns -> triggers automatic one-shot retry.
        messenger.Send(new NetworkReconnectedMessage("WiFi"));
        await hosted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1, sessions.ActiveHostCount);
        Assert.Equal(0, coordinator.PendingOfflineRetryCount);
    }

    [Fact]
    public async Task SettingsAndTunnelsViewModels_ToggleAutoHostAndShowStartupTaskHint()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t-auto", ClusterId = "usw2", Name = "auto-app" });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        InMemorySettingsStore settings = new();

        TunnelsViewModel tunnelsVm = new(
            auth,
            mgmt,
            sessions,
            settings,
            new FakeDialogService(),
            new FakeClipboardLauncher(),
            new ImmediateUiDispatcher(),
            messenger);

        await tunnelsVm.ActivateAsync();
        tunnelsVm.SelectedTunnel = Assert.Single(tunnelsVm.FilteredTunnels);
        Assert.Equal("Auto-host on Startup", tunnelsVm.AutoHostButtonText);

        // Toggling auto-host auto-pins the tunnel.
        await tunnelsVm.ToggleAutoHostCommand.ExecuteAsync(null);
        Assert.Equal("Auto-host: On", tunnelsVm.AutoHostButtonText);
        Assert.Equal("Unpin from Tray", tunnelsVm.PinButtonText);
        Assert.True(Assert.Single(settings.Current.PinnedTunnels).AutoHostOnStartup);

        SettingsViewModel settingsVm = new(settings, auth, new FakeStartupTaskService(), messenger);
        await settingsVm.LoadCommand.ExecuteAsync(null);
        Assert.True(settingsVm.HasAutoHostTunnels);
        Assert.True(settingsVm.ShowAutoHostStartupTaskHint);

        tunnelsVm.Deactivate();
    }

    [Fact]
    public async Task Coordinator_RefusesToAutoHostAnonymousMachineSshTunnelAndDoesNotStartUserModeSshd()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-anon-ssh",
            ClusterId = "usw2",
            Name = "exposed-pc",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Connect],
                },
            ]),
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        FakeUserModeSshServerManager userSsh = new();

        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            MachineSshHostMode = MachineSshHostMode.UserMode,
            UserModeSshPort = 2222,
            MachineSshTunnelId = "t-anon-ssh",
            MachineSshClusterId = "usw2",
            PinnedTunnels =
            [
                new PinnedTunnelEntry
                {
                    TunnelId = "t-anon-ssh",
                    ClusterId = "usw2",
                    DisplayName = "exposed-pc",
                    DefaultPorts = [2222],
                    AutoHostOnStartup = true,
                },
            ],
        });

        using StartupAutoHostCoordinator coordinator = new(
            settings,
            auth,
            mgmt,
            sessions,
            trace,
            messenger,
            userSsh);

        StartupAutoHostResult result = await coordinator.RunStartupAutoHostAsync();

        Assert.Equal(0, result.StartedCount);
        Assert.Equal(0, userSsh.StartCalls);
        Assert.Equal(0, sessions.ActiveHostCount);
        string failure = Assert.Single(result.Failures);
        Assert.Contains("anonymous access", failure, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Coordinator_SystemServiceMode_FailsClosedOnPortAnonymousAclEvenWithStalePinnedPorts()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-sys-ssh",
            ClusterId = "usw2",
            Name = "sys-pc",
            Ports =
            [
                new TunnelPort
                {
                    PortNumber = 22,
                    Protocol = "ssh",
                    AccessControl = new TunnelAccessControl([
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Anonymous,
                            Scopes = [TunnelAccessScopes.Connect],
                        },
                    ]),
                },
                new TunnelPort
                {
                    PortNumber = 2222,
                    AccessControl = new TunnelAccessControl([
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Anonymous,
                            Scopes = [TunnelAccessScopes.Connect],
                            IsDeny = true,
                        },
                    ]),
                },
            ],
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);

        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            MachineSshHostMode = MachineSshHostMode.SystemService,
            MachineSshTunnelId = "t-sys-ssh",
            MachineSshClusterId = "usw2",
            PinnedTunnels =
            [
                new PinnedTunnelEntry
                {
                    TunnelId = "t-sys-ssh",
                    ClusterId = "usw2",
                    DisplayName = "sys-pc",
                    DefaultPorts = [2222], // stale port from earlier user-mode configuration
                    AutoHostOnStartup = true,
                },
            ],
        });

        using StartupAutoHostCoordinator coordinator = new(settings, auth, mgmt, sessions, trace, messenger);
        StartupAutoHostResult result = await coordinator.RunStartupAutoHostAsync();

        Assert.Equal(0, result.StartedCount);
        Assert.Equal(0, sessions.ActiveHostCount);
        Assert.Contains("anonymous access", Assert.Single(result.Failures), StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeUserModeSshServerManager : IUserModeSshServerManager
    {
        public int StartCalls { get; private set; }
        public ushort? LastRequestedPort { get; private set; }
        public UserModeSshStatus CurrentStatus { get; private set; } = new(false, 2222, null, null, string.Empty, string.Empty, null, []);
        public event EventHandler? StatusChanged;

        public string? DetectSshdExecutable(string? configuredPath = null) => @"C:\Windows\System32\OpenSSH\sshd.exe";

        public Task<UserModeSshStatus> StartAsync(
            ushort? preferredPort = null,
            string? configuredSshdPath = null,
            string? authorizedKeysPath = null,
            CancellationToken cancellationToken = default)
        {
            StartCalls++;
            LastRequestedPort = preferredPort;
            CurrentStatus = new UserModeSshStatus(true, preferredPort ?? 2222, 4242, @"C:\Windows\System32\OpenSSH\sshd.exe", "cfg", "keys", null, []);
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(CurrentStatus);
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
