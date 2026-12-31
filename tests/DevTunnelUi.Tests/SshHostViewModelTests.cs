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
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class SshHostViewModelTests
{
    [Fact]
    public void SshHostSetupSnippetBuilder_SanitizesMachineNameAndBuildsAllThreeClientWorkflows()
    {
        Assert.Equal("dev-box-01-ssh", SshHostSetupSnippetBuilder.SanitizeMachineTunnelName("DEV_BOX 01!"));
        Assert.Equal("workstation-ssh", SshHostSetupSnippetBuilder.SanitizeMachineTunnelName("workstation-ssh"));
        Assert.Equal("this-machine-ssh", SshHostSetupSnippetBuilder.SanitizeMachineTunnelName("   "));

        DtsshService dtssh = new(_ => false, () => null);
        SshHostClientSnippets snippets = SshHostSetupSnippetBuilder.BuildClientSnippets(
            dtssh,
            tunnelTarget: "t1.usw2",
            port: 2222,
            userName: "alice");

        Assert.Equal("dt-t1.usw2-2222", snippets.HostAlias);
        Assert.Contains("Host dt-t1.usw2-2222", snippets.DtsshConfigBlock);
        Assert.Contains("HostName t1.usw2", snippets.DtsshConfigBlock);
        Assert.Contains("User alice", snippets.DtsshConfigBlock);
        Assert.Contains("Port 2222", snippets.DtsshConfigBlock);
        Assert.Contains("ProxyCommand dtssh devtunnel connect %h --port %p", snippets.DtsshConfigBlock);
        Assert.Contains("ssh -o ProxyCommand=", snippets.DtsshOneLiner);
        Assert.Contains("alice@t1.usw2", snippets.DtsshOneLiner);
        Assert.Contains("devtunnel connect t1.usw2", snippets.DevTunnelCliSteps);
        Assert.Contains("ssh alice@127.0.0.1 -p 2222", snippets.DevTunnelCliSteps);
        Assert.Equal("code --remote ssh-remote+dt-t1.usw2-2222", snippets.VsCodeRemoteCommand);
    }

    [Fact]
    public async Task SshHostViewModel_CreatesOwnerOnlyTunnel_HostsWithUserModeSshd_AndSyncsSnippets()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        FakeTunnelConnectionFactory connFactory = new();
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, connFactory, trace);
        InMemorySettingsStore settings = new();
        FakeClipboardLauncher clipboard = new();
        FakeLocalSshService localSsh = new();
        FakeUserSshManager userSsh = new();

        SshHostViewModel vm = new(
            auth,
            mgmt,
            sessions,
            localSsh,
            userSsh,
            new DtsshService(_ => false, () => null),
            settings,
            clipboard,
            new ImmediateUiDispatcher(),
            messenger,
            getMachineName: () => "MY_DEVBOX");

        await vm.ActivateAsync();

        Assert.True(vm.IsUserModeSelected);
        Assert.Equal("my-devbox-ssh", vm.NewTunnelName);
        Assert.Equal((ushort)2222, vm.ActiveSshPort);

        // Create private machine tunnel: must NEVER enable anonymous access.
        await vm.CreateMachineTunnelCommand.ExecuteAsync(null);
        Tunnel created = Assert.Single(fakeMgmt.Tunnels);
        Assert.Equal("my-devbox-ssh", created.Name);
        Assert.True(created.AccessControl is null || !created.AccessControl.Entries.Any(e => e.Type == TunnelAccessControlEntryType.Anonymous));
        Assert.Contains(created.Ports!, p => p.PortNumber == 2222);
        Assert.Equal(created.TunnelId, settings.Current.MachineSshTunnelId);
        Assert.True(vm.HasSelectedTunnel);

        // Snippets reflect tunnel ID+cluster and port 2222, and update when toggling PreferGlobalTunnelName.
        Assert.Contains($"{created.TunnelId}.{created.ClusterId}", vm.DtsshConfigSnippet);
        Assert.Contains("Port 2222", vm.DtsshConfigSnippet);
        vm.PreferGlobalTunnelName = true;
        Assert.Contains("HostName my-devbox-ssh", vm.DtsshConfigSnippet);

        // Toggle hosting starts user-mode sshd and hosts the tunnel.
        await vm.ToggleHostingCommand.ExecuteAsync(null);
        Assert.Equal(1, userSsh.StartCalls);
        Assert.Equal(1, sessions.ActiveHostCount);
        Assert.True(vm.IsMachineTunnelHosted);
        Assert.Equal("Stop Hosting", vm.HostActionButtonText);

        // Auto-host toggle persists into PinnedTunnels.
        vm.AutoHostOnStartup = true;
        Assert.True(Assert.Single(settings.Current.PinnedTunnels).AutoHostOnStartup);

        // Switching to System Service mode updates ActiveSshPort to system sshd_config port (2202) and updates snippets.
        vm.HostModeIndex = 1;
        Assert.True(vm.IsSystemServiceModeSelected);
        Assert.Equal((ushort)2202, vm.ActiveSshPort);
        Assert.Contains("Port 2202", vm.DtsshConfigSnippet);
        Assert.Contains("-p 2202", vm.DevTunnelCliSnippet);

        vm.Deactivate();
    }

    [Fact]
    public async Task SshHostViewModel_HandlesSignedOutAndStaleSavedTunnelGracefully()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new() { CurrentAccount = AccountInfo.SignedOut };
        FakeTunnelManagementClient fakeMgmt = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        InMemorySettingsStore settings = new();
        await settings.SaveAsync(new AppSettings
        {
            MachineSshTunnelId = "deleted-tunnel",
            MachineSshClusterId = "usw2",
        });

        SshHostViewModel vm = new(
            auth,
            mgmt,
            sessions,
            new FakeLocalSshService(),
            new FakeUserSshManager(),
            new DtsshService(_ => false, () => null),
            settings,
            new FakeClipboardLauncher(),
            new ImmediateUiDispatcher(),
            messenger);

        // Signed out: local sshd status still inspects cleanly without throwing.
        await vm.ActivateAsync();
        Assert.True(vm.IsSignedOut);
        Assert.True(vm.IsOpenSshInstalled);
        Assert.False(vm.HasSelectedTunnel);

        // Sign in with stale saved tunnel ID: flags stale warning cleanly.
        auth.CurrentAccount = new AccountInfo
        {
            Provider = AuthProviderKind.Microsoft,
            Status = AuthTokenStatus.Valid,
            Username = "alice@contoso.com",
            AccessToken = "tok",
        };
        await vm.RefreshTunnelsCommand.ExecuteAsync(null);
        Assert.False(vm.IsSignedOut);
        Assert.True(vm.HasStaleTunnelWarning);
        Assert.Contains("deleted-tunnel", vm.StaleTunnelWarningText);

        vm.Deactivate();
    }

    [Fact]
    public void SshTunnelAccessEvaluator_ClassifiesOwnerOnlySharedAndAnonymousWithPasswordCaveat()
    {
        Tunnel ownerOnly = new() { TunnelId = "t-owner", ClusterId = "usw2" };
        SshTunnelAccessAssessment ownerResult = SshTunnelAccessEvaluator.Evaluate(ownerOnly, activeSshPort: 22);
        Assert.Equal(SshTunnelAccessLevel.OwnerOnly, ownerResult.Level);
        Assert.False(ownerResult.BlocksSshHosting);

        // Anonymous inspect-only does not grant connect access.
        Tunnel inspectOnly = new()
        {
            TunnelId = "t-inspect",
            ClusterId = "usw2",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Inspect],
                },
            ]),
        };
        Assert.Equal(SshTunnelAccessLevel.OwnerOnly, SshTunnelAccessEvaluator.Evaluate(inspectOnly, activeSshPort: 22).Level);

        // Tunnel-level anonymous allow is blocked and removable when not inherited.
        Tunnel anonTunnel = new()
        {
            TunnelId = "t-anon",
            ClusterId = "usw2",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Connect],
                },
            ]),
        };
        SshTunnelAccessAssessment anonResult = SshTunnelAccessEvaluator.Evaluate(
            anonTunnel,
            activeSshPort: 22,
            isSystemServiceMode: true,
            passwordAuthentication: null);
        Assert.Equal(SshTunnelAccessLevel.Anonymous, anonResult.Level);
        Assert.True(anonResult.BlocksSshHosting);
        Assert.True(anonResult.CanRemoveTunnelAnonymousRule);
        Assert.Contains("PasswordAuthentication no", anonResult.Message);

        // Explicitly disabled PasswordAuthentication omits password caveat.
        SshTunnelAccessAssessment noPwResult = SshTunnelAccessEvaluator.Evaluate(
            anonTunnel,
            activeSshPort: 22,
            isSystemServiceMode: true,
            passwordAuthentication: false);
        Assert.DoesNotContain("PasswordAuthentication no", noPwResult.Message);

        // Inherited anonymous rule is blocked and not removable directly here.
        Tunnel inheritedAnon = new()
        {
            TunnelId = "t-inh",
            ClusterId = "usw2",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Connect],
                    IsInherited = true,
                },
            ]),
        };
        SshTunnelAccessAssessment inhResult = SshTunnelAccessEvaluator.Evaluate(inheritedAnon, activeSshPort: 22);
        Assert.True(inhResult.BlocksSshHosting);
        Assert.False(inhResult.CanRemoveTunnelAnonymousRule);

        // Port-level anonymous rule blocks only when active SSH port matches.
        Tunnel portAnon = new()
        {
            TunnelId = "t-port-anon",
            ClusterId = "usw2",
            Ports =
            [
                new TunnelPort
                {
                    PortNumber = 2222,
                    AccessControl = new TunnelAccessControl([
                        new TunnelAccessControlEntry
                        {
                            Type = TunnelAccessControlEntryType.Anonymous,
                            Scopes = [TunnelAccessScopes.Connect],
                        },
                    ]),
                },
            ],
        };
        SshTunnelAccessAssessment matchedPort = SshTunnelAccessEvaluator.Evaluate(portAnon, activeSshPort: 2222);
        Assert.True(matchedPort.BlocksSshHosting);
        Assert.False(matchedPort.CanRemoveTunnelAnonymousRule);
        Assert.Contains("port 2222", matchedPort.Message);
        Assert.Equal(SshTunnelAccessLevel.OwnerOnly, SshTunnelAccessEvaluator.Evaluate(portAnon, activeSshPort: 22).Level);

        // Explicit anonymous deny overrides allow.
        Tunnel deniedAnon = new()
        {
            TunnelId = "t-deny",
            ClusterId = "usw2",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry { Type = TunnelAccessControlEntryType.Anonymous, Scopes = [TunnelAccessScopes.Connect] },
                new TunnelAccessControlEntry { Type = TunnelAccessControlEntryType.Anonymous, Scopes = [TunnelAccessScopes.Connect], IsDeny = true },
            ]),
        };
        Assert.Equal(SshTunnelAccessLevel.OwnerOnly, SshTunnelAccessEvaluator.Evaluate(deniedAnon, activeSshPort: 22).Level);

        // Shared tunnel (Org + Users) warns without blocking.
        Tunnel sharedTunnel = new()
        {
            TunnelId = "t-shared",
            ClusterId = "usw2",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry { Type = TunnelAccessControlEntryType.Organizations, Subjects = ["org-1"], Scopes = [TunnelAccessScopes.Connect] },
                new TunnelAccessControlEntry { Type = TunnelAccessControlEntryType.Users, Subjects = ["user-1"], Scopes = [TunnelAccessScopes.Connect] },
            ]),
        };
        SshTunnelAccessAssessment sharedResult = SshTunnelAccessEvaluator.Evaluate(sharedTunnel, activeSshPort: 2222);
        Assert.Equal(SshTunnelAccessLevel.Shared, sharedResult.Level);
        Assert.False(sharedResult.BlocksSshHosting);
        Assert.Contains("Organizations", sharedResult.NonOwnerPrincipals);
        Assert.Contains("Users", sharedResult.NonOwnerPrincipals);
    }

    [Fact]
    public async Task SshHostViewModel_BlocksAnonymousTunnel_AllowsOneClickRemoval_WarnsShared_AndSwitchesHostKeyFingerprints()
    {
        WeakReferenceMessenger messenger = new();
        List<DevTunnelUi.ViewModels.Messages.BannerMessage> banners = [];
        object recipient = new();
        messenger.Register<DevTunnelUi.ViewModels.Messages.BannerMessage>(recipient, (_, m) => banners.Add(m));

        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-anon",
            ClusterId = "usw2",
            Name = "public-web",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Connect],
                },
            ]),
        });
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-shared",
            ClusterId = "usw2",
            Name = "team-box",
            AccessControl = new TunnelAccessControl([
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Organizations,
                    Subjects = ["contoso"],
                    Scopes = [TunnelAccessScopes.Connect],
                },
            ]),
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        InMemorySettingsStore settings = new();
        FakeClipboardLauncher clipboard = new();
        FakeLocalSshService localSsh = new();
        FakeUserSshManager userSsh = new();

        SshHostViewModel vm = new(
            auth,
            mgmt,
            sessions,
            localSsh,
            userSsh,
            new DtsshService(_ => false, () => null),
            settings,
            clipboard,
            new ImmediateUiDispatcher(),
            messenger);

        await vm.ActivateAsync();

        // User-mode fingerprint is shown initially; switching to Windows Service switches to system fingerprint.
        Assert.True(vm.HasHostKeyFingerprints);
        Assert.Contains("SHA256:UserModeMockFingerprint", vm.HostKeyFingerprintsText);
        vm.CopyHostKeyFingerprintsCommand.Execute(null);
        Assert.Contains("SHA256:UserModeMockFingerprint", Assert.Single(clipboard.CopiedTexts));

        vm.HostModeIndex = 1;
        Assert.Contains("SHA256:SystemServiceMockFingerprint", vm.HostKeyFingerprintsText);
        vm.HostModeIndex = 0;

        // Picker labels annotate access levels.
        int anonIdx = vm.AvailableTunnels.ToList().FindIndex(o => o.Tunnel.TunnelId == "t-anon");
        int sharedIdx = vm.AvailableTunnels.ToList().FindIndex(o => o.Tunnel.TunnelId == "t-shared");
        Assert.Contains("[Anonymous — blocked]", vm.AvailableTunnels[anonIdx].DisplayLabel);
        Assert.Contains("[Shared]", vm.AvailableTunnels[sharedIdx].DisplayLabel);

        // Selecting anonymous tunnel blocks hosting and auto-host.
        vm.SelectedMachineTunnelIndex = anonIdx;
        Assert.True(vm.IsSelectedTunnelBlockedForSsh);
        Assert.True(vm.CanRemoveTunnelAnonymousRule);
        Assert.False(vm.ToggleHostingCommand.CanExecute(null));
        Assert.False(vm.CanEnableAutoHost);

        vm.AutoHostOnStartup = true;
        Assert.False(vm.AutoHostOnStartup);
        Assert.Empty(settings.Current.PinnedTunnels);

        // One-click Remove Anonymous Access strips the rule and unblocks hosting.
        Assert.True(vm.RemoveAnonymousAccessCommand.CanExecute(null));
        await vm.RemoveAnonymousAccessCommand.ExecuteAsync(null);
        Assert.False(vm.IsSelectedTunnelBlockedForSsh);
        Assert.Equal(SshTunnelAccessLevel.OwnerOnly, vm.SelectedTunnelAccessLevel);
        Assert.True(vm.ToggleHostingCommand.CanExecute(null));

        // If anonymous access is re-added remotely before Start Hosting, fresh GetTunnelAsync catches it.
        fakeMgmt.Tunnels.First(t => t.TunnelId == "t-anon").AccessControl = new TunnelAccessControl([
            new TunnelAccessControlEntry { Type = TunnelAccessControlEntryType.Anonymous, Scopes = [TunnelAccessScopes.Connect] },
        ]);
        await vm.ToggleHostingCommand.ExecuteAsync(null);
        Assert.Equal(0, userSsh.StartCalls);
        Assert.Equal(0, sessions.ActiveHostCount);
        Assert.True(vm.IsSelectedTunnelBlockedForSsh);
        Assert.Contains(banners, b => b.Severity == DevTunnelUi.ViewModels.Messages.BannerSeverity.Error);

        // Selecting shared tunnel shows warning but still allows hosting.
        vm.SelectedMachineTunnelIndex = vm.AvailableTunnels.ToList().FindIndex(o => o.Tunnel.TunnelId == "t-shared");
        Assert.True(vm.IsSharedAccessWarning);
        Assert.False(vm.IsSelectedTunnelBlockedForSsh);
        Assert.True(vm.ToggleHostingCommand.CanExecute(null));
        await vm.ToggleHostingCommand.ExecuteAsync(null);
        Assert.Equal(1, userSsh.StartCalls);
        Assert.Equal(1, sessions.ActiveHostCount);

        vm.Deactivate();
    }

    private sealed class FakeLocalSshService : ILocalSshServerService
    {
        public LocalSshServerStatus Inspect() => new(
            IsOpenSshServerInstalled: true,
            SshdExecutablePath: @"C:\Windows\System32\OpenSSH\sshd.exe",
            ServiceState: SshdServiceState.Running,
            ServiceStartType: SshdServiceStartType.Automatic,
            Config: new SshdConfigInfo(@"C:\ProgramData\ssh\sshd_config", true, true, 2202, true, false, false),
            IsCurrentUserAdministrator: false,
            ActiveAuthorizedKeysPath: @"C:\Users\alice\.ssh\authorized_keys",
            ActiveAuthorizedKeysExists: true,
            SuggestedUsernames: ["alice"],
            SummaryText: "Windows OpenSSH Server is running on port 2202 (Automatic).",
            HostKeyFingerprints:
            [
                new SshHostKeyFingerprint("ssh-ed25519", "ED25519", "SHA256:SystemServiceMockFingerprint", @"C:\ProgramData\ssh\ssh_host_ed25519_key.pub"),
            ]);

        public Task<string> AppendStandardUserAuthorizedKeyAsync(string publicKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(@"C:\Users\alice\.ssh\authorized_keys");
    }

    private sealed class FakeUserSshManager : IUserModeSshServerManager
    {
        public int StartCalls { get; private set; }
        public UserModeSshStatus CurrentStatus { get; private set; } = new(
            false,
            2222,
            null,
            @"C:\Windows\System32\OpenSSH\sshd.exe",
            "cfg",
            "keys",
            null,
            [],
            [
                new SshHostKeyFingerprint("ssh-ed25519", "ED25519", "SHA256:UserModeMockFingerprint", @"C:\Users\alice\AppData\Local\DevTunnelUi\ssh\ssh_host_ed25519_key.pub"),
            ]);
        public event EventHandler? StatusChanged;

        public string? DetectSshdExecutable(string? configuredPath = null) => @"C:\Windows\System32\OpenSSH\sshd.exe";

        public Task<UserModeSshStatus> StartAsync(
            ushort? preferredPort = null,
            string? configuredSshdPath = null,
            string? authorizedKeysPath = null,
            CancellationToken cancellationToken = default)
        {
            StartCalls++;
            CurrentStatus = CurrentStatus with { IsRunning = true, Port = preferredPort ?? 2222, ProcessId = 9999 };
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(CurrentStatus);
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            CurrentStatus = CurrentStatus with { IsRunning = false, ProcessId = null };
            StatusChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
