using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Tests.Fakes;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class ViewModelTests
{
    [Fact]
    public async Task MainWindowViewModel_ReceivesBannerAndNavigateMessagesAndTracksSessions()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel { TunnelId = "t1", ClusterId = "usw2", Name = "api" });
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);

        using MainWindowViewModel vm = new(auth, sessions, new ImmediateUiDispatcher(), messenger);
        string? navigatedTo = null;
        vm.NavigationRequested += (_, tag) => navigatedTo = tag;

        Assert.Contains("alice@contoso.com", vm.AccountStatusText);
        Assert.Equal("Idle — ready in tray", vm.SessionBadgeText);

        messenger.Send(new BannerMessage("Copied", "https://example", BannerSeverity.Success));
        Assert.True(vm.IsBannerOpen);
        Assert.Equal("Copied", vm.BannerTitle);
        Assert.Equal(BannerSeverity.Success, vm.BannerSeverity);

        vm.DismissBannerCommand.Execute(null);
        Assert.False(vm.IsBannerOpen);

        messenger.Send(new NavigateMessage("sessions"));
        Assert.Equal("sessions", vm.SelectedNavTag);
        Assert.Equal("sessions", navigatedTo);

        await sessions.StartHostingAsync(fakeMgmt.Tunnels[0]);
        Assert.Equal("Hosting 1 tunnel(s)", vm.SessionBadgeText);

        // Custom host copy (e.g., TUI without system tray) overrides idle badge text.
        using MainWindowViewModel tuiVm = new(
            auth,
            sessions,
            new ImmediateUiDispatcher(),
            messenger,
            appInfo: new CustomHostAppInfoProvider());
        await sessions.StopHostingAsync("t1", "usw2");
        Assert.Equal("Idle", tuiVm.SessionBadgeText);
    }

    private sealed class CustomHostAppInfoProvider : IAppInfoProvider
    {
        public string AppVersion => "1.0.0";
        public string? ThirdPartyNoticesFilePath => null;
        public string AboutDescription => "Cross-platform Terminal UI companion.";
        public string IdleSessionBadgeText => "Idle";
    }

    [Fact]
    public async Task TunnelsViewModel_FiltersSelectsPinsAndHostsTunnel()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-web",
            ClusterId = "usw2",
            Name = "web-app",
            Labels = ["frontend"],
            Ports = [new TunnelPort { PortNumber = 3000, Protocol = TunnelProtocol.Http }],
        });
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-api",
            ClusterId = "eus",
            Name = "backend-api",
            Labels = ["api"],
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        InMemorySettingsStore settings = new();
        FakeDialogService dialogs = new();
        FakeClipboardLauncher clipboard = new();

        TunnelsViewModel vm = new(auth, mgmt, sessions, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger);
        await vm.ActivateAsync();

        Assert.Equal(2, vm.FilteredTunnels.Count);
        Assert.False(vm.ToggleHostCommand.CanExecute(null));

        vm.SearchQuery = "frontend";
        Assert.Single(vm.FilteredTunnels);
        Assert.Equal("web-app", vm.FilteredTunnels[0].Title);

        vm.SelectedTunnel = vm.FilteredTunnels[0];
        Assert.True(vm.HasSelection);
        Assert.True(vm.ToggleHostCommand.CanExecute(null));
        Assert.Single(vm.Ports);

        await vm.TogglePinCommand.ExecuteAsync(null);
        Assert.Single(settings.Current.PinnedTunnels);
        Assert.Equal("Unpin from Tray", vm.PinButtonText);

        await vm.ToggleHostCommand.ExecuteAsync(null);
        Assert.Equal(1, sessions.ActiveHostCount);
        Assert.Equal("Stop Hosting", vm.HostButtonText);

        vm.CopyCliCommand.Execute(null);
        Assert.Single(clipboard.CopiedTexts);
        Assert.Equal("devtunnel connect t-web.usw2", clipboard.CopiedTexts[0]);

        vm.Deactivate();
    }

    [Fact]
    public async Task SessionsViewModel_TracksActiveSessionsAndCanExecuteStopAll()
    {
        WeakReferenceMessenger messenger = new();
        FakeTunnelManagementClient fakeMgmt = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        InMemorySettingsStore settings = new();
        FakeDialogService dialogs = new()
        {
            NextQuickHost = new QuickHostResult([5000], TunnelProtocol.Http, "quick-api", AllowAnonymous: true),
        };
        FakeClipboardLauncher clipboard = new();

        SessionsViewModel vm = new(sessions, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger);
        vm.Activate();
        Assert.False(vm.HasSessions);
        Assert.False(vm.StopAllCommand.CanExecute(null));

        await vm.QuickHostCommand.ExecuteAsync(null);
        Assert.True(vm.HasSessions);
        Assert.True(vm.StopAllCommand.CanExecute(null));
        Assert.Single(vm.Sessions);
        Assert.True(vm.Sessions[0].IsHost);

        await vm.StopAllCommand.ExecuteAsync(null);
        Assert.False(vm.HasSessions);
        Assert.Empty(vm.Sessions);
        vm.Deactivate();
    }

    [Fact]
    public async Task DiagnosticsViewModel_FiltersLogLevelAndLoadsQuotasAndClusters()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Clusters.Add(new ClusterDetails("usw2", "https://usw2.example", "West US 2"));
        fakeMgmt.Recommendations = new ClusterRecommendationResponse { RecommendedClusterId = "usw2" };
        fakeMgmt.Limits.Add(new NamedRateStatus { Name = "Tunnels", Current = 2, Limit = 10 });

        TraceSourceRingBuffer trace = new();
        trace.Log(TraceEventType.Information, "Test", "info-line");
        trace.Log(TraceEventType.Error, "Test", "error-line");

        DevTunnelManagementService mgmt = new(new FakeManagementClientFactory(fakeMgmt), trace);
        FakeClipboardLauncher clipboard = new();

        DiagnosticsViewModel vm = new(auth, mgmt, trace, clipboard, new ImmediateUiDispatcher(), messenger);
        await vm.ActivateAsync();

        Assert.Single(vm.Clusters);
        Assert.Contains("★", vm.Clusters[0].DisplayText);
        Assert.Single(vm.Quotas);
        Assert.False(vm.ShowQuotasEmpty);
        Assert.Contains("info-line", vm.LogText);
        Assert.Contains("error-line", vm.LogText);

        // Index 3 = Error only
        vm.SelectedLevelIndex = 3;
        Assert.DoesNotContain("info-line", vm.LogText);
        Assert.Contains("error-line", vm.LogText);

        vm.CopyLogsCommand.Execute(null);
        Assert.Single(clipboard.CopiedTexts);

        vm.ClearLogsCommand.Execute(null);
        Assert.Equal(string.Empty, vm.LogText);
        vm.Deactivate();
    }

    [Fact]
    public async Task AccountViewModel_CancelCommandCancelsDeviceCodeSignIn()
    {
        WeakReferenceMessenger messenger = new();
        TaskCompletionSource promptShown = new();
        FakeAuthService auth = new()
        {
            OnSignInMicrosoft = async (cb, ct) =>
            {
                if (cb is not null)
                {
                    await cb(new DeviceCodePromptInfo("Enter code", "https://microsoft.com/devicelogin", "ABCD-1234"), ct);
                }

                promptShown.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return AccountInfo.SignedOut;
            },
        };
        InMemorySettingsStore settings = new();
        FakeDialogService dialogs = new();
        FakeClipboardLauncher clipboard = new();

        AccountViewModel vm = new(auth, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger);
        vm.Activate();

        Task signInTask = vm.SignInMicrosoftDeviceCodeCommand.ExecuteAsync(null);
        await promptShown.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(vm.IsDeviceCodeVisible);
        Assert.Equal("ABCD-1234", vm.DeviceCodeValue);

        vm.CopyDeviceCodeCommand.Execute(null);
        Assert.Contains("ABCD-1234", clipboard.CopiedTexts);

        vm.CancelActiveSignInCommand.Execute(null);
        await signInTask;

        Assert.False(vm.IsDeviceCodeVisible);
        Assert.False(vm.IsBusy);
        vm.Deactivate();
    }

    [Fact]
    public async Task SettingsViewModel_LoadsPersistsAndUnpins()
    {
        WeakReferenceMessenger messenger = new();
        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            Theme = AppThemePreference.Dark,
            DefaultPortProtocol = "https",
            PinnedTunnels = [new PinnedTunnelEntry { TunnelId = "t1", ClusterId = "usw2", DisplayName = "My Tunnel" }],
        });

        FakeAuthService auth = new();
        FakeStartupTaskService startup = new();
        SettingsViewModel vm = new(settings, auth, startup, messenger);

        await vm.LoadCommand.ExecuteAsync(null);
        Assert.Equal(2, vm.SelectedThemeIndex); // Dark
        Assert.Equal(2, vm.SelectedProtocolIndex); // https
        Assert.True(vm.HasPinnedTunnels);
        Assert.Single(vm.PinnedTunnels);

        vm.SelectedThemeIndex = 1; // Light
        await vm.PersistTogglesAsync();
        Assert.Equal(AppThemePreference.Light, settings.Current.Theme);

        await vm.PinnedTunnels[0].UnpinCommand.ExecuteAsync(null);
        Assert.False(vm.HasPinnedTunnels);
        Assert.Empty(settings.Current.PinnedTunnels);

        await vm.ApplyShareCliCacheAsync(false);
        Assert.False(auth.ShareCliTokenCache);
    }

    [Fact]
    public async Task SettingsViewModel_SurfacesAsyncErrorsViaErrorBanner()
    {
        WeakReferenceMessenger messenger = new();
        TaskCompletionSource<BannerMessage> bannerTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        object recipient = new();
        messenger.Register<BannerMessage>(recipient, (_, msg) => bannerTcs.TrySetResult(msg));

        ThrowingSettingsStore failingStore = new();
        FakeAuthService auth = new();
        FakeStartupTaskService startup = new();
        SettingsViewModel vm = new(failingStore, auth, startup, messenger);

        await vm.LoadCommand.ExecuteAsync(null);
        vm.AutoReconnect = false;

        BannerMessage banner = await bannerTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(BannerSeverity.Error, banner.Severity);
        Assert.Contains("disk full", banner.Message);

        // Startup failure path
        TaskCompletionSource<BannerMessage> startupBannerTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        messenger.UnregisterAll(recipient);
        messenger.Register<BannerMessage>(recipient, (_, msg) => startupBannerTcs.TrySetResult(msg));

        ThrowingStartupTaskService failingStartup = new();
        SettingsViewModel vm2 = new(new InMemorySettingsStore(), auth, failingStartup, messenger);
        await vm2.LoadCommand.ExecuteAsync(null);
        vm2.StartWithWindows = true;

        BannerMessage startupBanner = await startupBannerTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(BannerSeverity.Error, startupBanner.Severity);
        Assert.Contains("startup denied", startupBanner.Message);
    }

    private sealed class ThrowingSettingsStore : IAppSettingsStore
    {
        public string FilePath => "memory://failing-settings.json";
        public AppSettings Current { get; private set; } = new();
        public event EventHandler<AppSettings>? SettingsChanged;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _ = SettingsChanged;
            return Task.FromException(new IOException("disk full"));
        }
    }

    private sealed class ThrowingStartupTaskService : IStartupTaskService
    {
        public Task<StartupTaskStatusInfo> GetStatusAsync() =>
            Task.FromResult(new StartupTaskStatusInfo(true, false, "Disabled"));

        public Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable) =>
            Task.FromException<StartupTaskStatusInfo>(new InvalidOperationException("startup denied"));
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset currentUtc = startUtc;

        public override DateTimeOffset GetUtcNow() => currentUtc;

        public void Advance(TimeSpan delta) => currentUtc += delta;
    }

    [Fact]
    public async Task TunnelsViewModel_CachesWithinTtl_DeduplicatesInFlight_AndClearsOnSignOut()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-web",
            ClusterId = "usw2",
            Name = "web-app",
            Labels = ["frontend"],
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        InMemorySettingsStore settings = new();
        FakeDialogService dialogs = new();
        FakeClipboardLauncher clipboard = new();
        AdjustableTimeProvider clock = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

        TunnelsViewModel vm = new(auth, mgmt, sessions, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger, clock);

        // Initial navigation loads once and populates LastUpdatedText.
        await vm.OnNavigatedToAsync();
        Assert.Equal(1, fakeMgmt.ListTunnelsCalls);
        Assert.True(vm.HasLoadedOnce);
        Assert.StartsWith("Updated ", vm.LastUpdatedText);

        // Navigating away and back within the 2-minute TTL uses cache.
        vm.OnNavigatedFrom();
        clock.Advance(TimeSpan.FromSeconds(90));
        await vm.OnNavigatedToAsync("frontend");
        Assert.Equal(1, fakeMgmt.ListTunnelsCalls);
        Assert.Equal("frontend", vm.SearchQuery);
        Assert.Single(vm.FilteredTunnels);

        // Advancing past 2-minute TTL triggers a fresh load.
        clock.Advance(TimeSpan.FromSeconds(45));
        await vm.OnNavigatedToAsync();
        Assert.Equal(2, fakeMgmt.ListTunnelsCalls);

        // Concurrent forced refreshes deduplicate via SemaphoreSlim.
        TaskCompletionSource releaseList = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fakeMgmt.OnListTunnels = _ => releaseList.Task;
        Task first = vm.EnsureLoadedAsync(forceRefresh: true);
        Task second = vm.EnsureLoadedAsync(forceRefresh: true);
        releaseList.SetResult();
        await Task.WhenAll(first, second);
        fakeMgmt.OnListTunnels = null;
        Assert.Equal(3, fakeMgmt.ListTunnelsCalls);

        // Sign-out message clears cached state immediately.
        auth.CurrentAccount = AccountInfo.SignedOut;
        messenger.Send(new AccountSessionChangedMessage(false, DevTunnelEnvironment.Production));
        Assert.False(vm.HasLoadedOnce);
        Assert.Empty(vm.FilteredTunnels);
        Assert.True(vm.IsEmptyList);
        Assert.Equal(string.Empty, vm.LastUpdatedText);

        // Network reconnect on active view refreshes when signed back in.
        auth.CurrentAccount = new AccountInfo
        {
            Provider = AuthProviderKind.Microsoft,
            Status = AuthTokenStatus.Valid,
            Username = "alice@contoso.com",
            AccessToken = "token-2",
        };
        messenger.Send(new NetworkReconnectedMessage("WiFi"));
        Assert.Equal(4, fakeMgmt.ListTunnelsCalls);

        vm.OnNavigatedFrom();
    }

    [Fact]
    public async Task DiagnosticsViewModel_CachesWithinTtl_AndMainWindowPublishesReconnectAndSessionMessages()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Clusters.Add(new ClusterDetails("usw2", "https://usw2.example", "West US 2"));
        fakeMgmt.Limits.Add(new NamedRateStatus { Name = "Tunnels", Current = 1, Limit = 10 });

        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        AdjustableTimeProvider clock = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));

        using MainWindowViewModel shell = new(auth, sessions, new ImmediateUiDispatcher(), messenger);
        DiagnosticsViewModel vm = new(auth, mgmt, trace, new FakeClipboardLauncher(), new ImmediateUiDispatcher(), messenger, clock);

        await vm.OnNavigatedToAsync();
        Assert.Equal(1, fakeMgmt.ListClustersCalls);
        Assert.Single(vm.Quotas);

        // Cached within TTL.
        vm.OnNavigatedFrom();
        await vm.OnNavigatedToAsync();
        Assert.Equal(1, fakeMgmt.ListClustersCalls);

        // Offline -> Online transition sends NetworkReconnectedMessage and reloads active view.
        shell.UpdateNetworkStatus(false);
        Assert.False(shell.IsOnline);
        Assert.Equal("Offline", shell.NetworkStatusText);
        Assert.Equal(1, fakeMgmt.ListClustersCalls);

        shell.UpdateNetworkStatus(true, "Ethernet");
        Assert.True(shell.IsOnline);
        Assert.Equal("Online", shell.NetworkStatusText);
        Assert.Equal(2, fakeMgmt.ListClustersCalls);

        // Sign-out via auth service triggers AccountSessionChangedMessage through MainWindowViewModel.
        await auth.SignOutAsync();
        Assert.Empty(vm.Quotas);
        Assert.True(vm.ShowQuotasEmpty);

        vm.OnNavigatedFrom();
    }

    [Fact]
    public async Task AccountViewModel_GatesNonProductionEnvironmentsInReleaseMode()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        auth.Configure(DevTunnelEnvironment.Staging, shareCliTokenCache: true);
        InMemorySettingsStore settings = new();

        AccountViewModel gatedVm = new(
            auth,
            settings,
            new FakeDialogService(),
            new FakeClipboardLauncher(),
            new ImmediateUiDispatcher(),
            messenger,
            allowNonProductionEnvironments: false);

        Assert.False(gatedVm.ShowEnvironmentSelector);
        Assert.Single(gatedVm.EnvironmentChoices);
        Assert.Contains("Production", gatedVm.EnvironmentChoices[0]);

        // Attempt to switch to Staging while gated coerces to Production.
        await gatedVm.SwitchEnvironmentAsync(DevTunnelEnvironment.Staging);
        Assert.Equal(DevTunnelEnvironment.Production, auth.CurrentEnvironment);
        Assert.Equal(DevTunnelEnvironment.Production, settings.Current.Environment);

        // Opt-in enables all three environments.
        AccountViewModel optInVm = new(
            auth,
            settings,
            new FakeDialogService(),
            new FakeClipboardLauncher(),
            new ImmediateUiDispatcher(),
            messenger,
            allowNonProductionEnvironments: true);

        Assert.True(optInVm.ShowEnvironmentSelector);
        Assert.Equal(3, optInVm.EnvironmentChoices.Count);
        await optInVm.SwitchEnvironmentAsync(DevTunnelEnvironment.Staging);
        Assert.Equal(DevTunnelEnvironment.Staging, auth.CurrentEnvironment);
    }

    [Fact]
    public void DevTunnelEnvironmentPolicy_RespectsExplicitEnvVarOverride()
    {
        Assert.True(DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled(_ => "1"));
        Assert.True(DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled(_ => "true"));
        Assert.False(DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled(_ => "0"));
        Assert.False(DevTunnelEnvironmentPolicy.AreNonProductionEnvironmentsEnabled(_ => "false"));
        Assert.Equal(
            DevTunnelEnvironment.Production,
            DevTunnelEnvironmentPolicy.Normalize(DevTunnelEnvironment.Development, allowNonProduction: false));
        Assert.Equal(
            DevTunnelEnvironment.Development,
            DevTunnelEnvironmentPolicy.Normalize(DevTunnelEnvironment.Development, allowNonProduction: true));
    }

    [Fact]
    public void SettingsViewModel_ExposesDynamicVersionAndLegalLinks()
    {
        WeakReferenceMessenger messenger = new();
        FakeClipboardLauncher clipboard = new();
        FakeAppInfoProvider appInfo = new()
        {
            AppVersion = "2.4.6.0",
            ThirdPartyNoticesFilePath = @"C:\app\THIRD-PARTY-NOTICES.txt",
        };

        SettingsViewModel vm = new(
            new InMemorySettingsStore(),
            new FakeAuthService(),
            new FakeStartupTaskService(),
            messenger,
            clipboard,
            appInfo);

        Assert.Equal("Version 2.4.6.0", vm.AppVersionText);
        Assert.DoesNotContain("1.3.85", vm.AboutDescription);

        vm.OpenDocumentationCommand.Execute(null);
        vm.OpenRepositoryCommand.Execute(null);
        vm.OpenPrivacyPolicyCommand.Execute(null);
        vm.OpenSecurityPolicyCommand.Execute(null);
        vm.OpenLicenseCommand.Execute(null);
        vm.OpenThirdPartyNoticesCommand.Execute(null);

        Assert.Equal(
            [
                SettingsViewModel.DocumentationUrl,
                SettingsViewModel.RepositoryUrl,
                SettingsViewModel.PrivacyPolicyUrl,
                SettingsViewModel.SecurityPolicyUrl,
                SettingsViewModel.LicenseUrl,
                @"C:\app\THIRD-PARTY-NOTICES.txt",
            ],
            clipboard.OpenedUrls);

        // Falls back to GitHub URL when bundled local notices file is absent.
        FakeClipboardLauncher fallbackClipboard = new();
        SettingsViewModel fallbackVm = new(
            new InMemorySettingsStore(),
            new FakeAuthService(),
            new FakeStartupTaskService(),
            messenger,
            fallbackClipboard,
            new FakeAppInfoProvider { ThirdPartyNoticesFilePath = null });

        fallbackVm.OpenThirdPartyNoticesCommand.Execute(null);
        Assert.Equal([SettingsViewModel.ThirdPartyNoticesUrl], fallbackClipboard.OpenedUrls);
    }

    [Fact]
    public void MainWindowViewModel_IncludesLiveValuesInTitleBarAutomationNames()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);

        using MainWindowViewModel vm = new(auth, sessions, new ImmediateUiDispatcher(), messenger);

        Assert.Equal("Network: Online", vm.NetworkStatusAutomationName);
        Assert.Contains("Idle", vm.SessionBadgeAutomationName);
        Assert.Contains("alice@contoso.com", vm.AccountStatusAutomationName);

        vm.UpdateNetworkStatus(false);
        Assert.Equal("Network: Offline", vm.NetworkStatusAutomationName);
    }

    [Fact]
    public async Task TunnelsViewModel_SignedOutShowsSignInCtaAndGuidesCreateOrQuickHost()
    {
        WeakReferenceMessenger messenger = new();
        BannerMessage? lastBanner = null;
        NavigateMessage? lastNav = null;
        object recipient = new();
        messenger.Register<BannerMessage>(recipient, (_, msg) => lastBanner = msg);
        messenger.Register<NavigateMessage>(recipient, (_, msg) => lastNav = msg);

        FakeAuthService auth = new() { CurrentAccount = AccountInfo.SignedOut };
        FakeTunnelManagementClient fakeMgmt = new();
        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);

        TunnelsViewModel vm = new(
            auth,
            mgmt,
            sessions,
            new InMemorySettingsStore(),
            new FakeDialogService(),
            new FakeClipboardLauncher(),
            new ImmediateUiDispatcher(),
            messenger);

        await vm.OnNavigatedToAsync();
        Assert.True(vm.IsSignedOut);
        Assert.True(vm.IsEmptyList);

        await vm.CreateTunnelCommand.ExecuteAsync(null);
        Assert.NotNull(lastBanner);
        Assert.True(lastBanner!.ShowAccountAction);
        Assert.Equal("Sign in required", lastBanner.Title);

        lastBanner = null;
        await vm.QuickHostCommand.ExecuteAsync(null);
        Assert.NotNull(lastBanner);
        Assert.True(lastBanner!.ShowAccountAction);

        vm.OpenAccountCommand.Execute(null);
        Assert.Equal("account", lastNav?.PageTag);
    }

    [Fact]
    public async Task TunnelsAndSessionsViewModels_ReflectConnectingRetryingAndDisconnectedHostStatus()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "shared-id",
            ClusterId = "usw2",
            Name = "west-app",
            Ports = [new TunnelPort { PortNumber = 8080, Protocol = TunnelProtocol.Http }],
        });
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "shared-id",
            ClusterId = "eus",
            Name = "east-app",
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TaskCompletionSource hostEnteredConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeTunnelConnectionFactory connFactory = new()
        {
            OnNextHostConnectAsync = async (host, tunnel, _, _) =>
            {
                hostEnteredConnect.TrySetResult();
                await releaseConnect.Task;
                host.SimulateConnected(tunnel);
            },
        };
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        InMemorySettingsStore settings = new();
        FakeDialogService dialogs = new();
        FakeClipboardLauncher clipboard = new();

        TunnelsViewModel tunnelsVm = new(auth, mgmt, sessions, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger);
        SessionsViewModel sessionsVm = new(sessions, settings, dialogs, clipboard, new ImmediateUiDispatcher(), messenger);
        await tunnelsVm.ActivateAsync();
        sessionsVm.Activate();

        tunnelsVm.SelectedTunnel = tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "usw2");

        // Start hosting in the background so we can inspect Connecting + Retrying states.
        Task hostTask = sessions.StartHostingAsync(fakeMgmt.Tunnels[0]);
        await hostEnteredConnect.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // While connecting (not yet connected): never shows HOSTING, active counts stay 0, different cluster unaffected.
        Assert.Equal("CONNECTING", tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "usw2").LiveBadge);
        Assert.Equal(string.Empty, tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "eus").LiveBadge);
        Assert.Equal("Cancel Hosting", tunnelsVm.HostButtonText);
        Assert.Equal(0, sessionsVm.ActiveHostCount);
        Assert.Equal(0, sessionsVm.TotalForwardedPortCount);
        Assert.Equal("Cancel Hosting", Assert.Single(sessionsVm.Sessions).StopButtonText);

        // Simulate transient retry failure: surfaces warning ErrorMessage in SessionsViewModel and RETRYING badge.
        connFactory.CreatedHosts[0].SimulateRetry(new IOException("Relay timeout"), attemptNumber: 1);
        Assert.Equal("HOSTING (RETRYING)", tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "usw2").LiveBadge);
        Assert.Equal(0, sessionsVm.ActiveHostCount);
        Assert.True(Assert.Single(sessionsVm.Sessions).HasError);
        Assert.Equal("Relay timeout", Assert.Single(sessionsVm.Sessions).ErrorMessage);

        // Complete connection: badge becomes HOSTING, counts increment, error clears.
        releaseConnect.SetResult();
        await hostTask;
        Assert.Equal("HOSTING", tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "usw2").LiveBadge);
        Assert.Equal("Stop Hosting", tunnelsVm.HostButtonText);
        Assert.Equal(1, sessionsVm.ActiveHostCount);
        Assert.Equal(1, sessionsVm.TotalForwardedPortCount);
        Assert.False(Assert.Single(sessionsVm.Sessions).HasError);

        // Simulate disconnect with error: badge becomes HOST FAILED, button becomes Retry Hosting, counts drop to 0.
        connFactory.CreatedHosts[0].SimulateDisconnect(new IOException("Relay dropped"));
        Assert.Equal("HOST FAILED", tunnelsVm.FilteredTunnels.Single(t => t.Tunnel.ClusterId == "usw2").LiveBadge);
        Assert.Equal("Retry Hosting", tunnelsVm.HostButtonText);
        Assert.Equal(0, sessionsVm.ActiveHostCount);
        Assert.Equal(0, sessionsVm.TotalForwardedPortCount);
        Assert.True(Assert.Single(sessionsVm.Sessions).HasError);
        Assert.Equal("Dismiss", Assert.Single(sessionsVm.Sessions).StopButtonText);

        tunnelsVm.Deactivate();
        sessionsVm.Deactivate();
    }
}
