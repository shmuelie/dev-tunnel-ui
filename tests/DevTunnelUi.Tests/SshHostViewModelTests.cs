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
            SummaryText: "Windows OpenSSH Server is running on port 2202 (Automatic).");

        public Task<string> AppendStandardUserAuthorizedKeyAsync(string publicKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(@"C:\Users\alice\.ssh\authorized_keys");
    }

    private sealed class FakeUserSshManager : IUserModeSshServerManager
    {
        public int StartCalls { get; private set; }
        public UserModeSshStatus CurrentStatus { get; private set; } = new(false, 2222, null, @"C:\Windows\System32\OpenSSH\sshd.exe", "cfg", "keys", null, []);
        public event EventHandler? StatusChanged;

        public string? DetectSshdExecutable(string? configuredPath = null) => @"C:\Windows\System32\OpenSSH\sshd.exe";

        public Task<UserModeSshStatus> StartAsync(
            ushort? preferredPort = null,
            string? configuredSshdPath = null,
            string? authorizedKeysPath = null,
            CancellationToken cancellationToken = default)
        {
            StartCalls++;
            CurrentStatus = new UserModeSshStatus(true, preferredPort ?? 2222, 9999, @"C:\Windows\System32\OpenSSH\sshd.exe", "cfg", "keys", null, []);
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
