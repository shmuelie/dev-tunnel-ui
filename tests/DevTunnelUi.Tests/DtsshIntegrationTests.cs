using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.Tests.Fakes;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class DtsshIntegrationTests
{
    [Fact]
    public void DtsshService_BuildsCommandsAndSnippets_WithQuotingCustomPortsTargetsAndTimeout()
    {
        DtsshService service = new(_ => false, () => null);

        string idTarget = service.ResolveTunnelTarget("my-global-tunnel", "abc123", "usw2", preferGlobalName: false);
        Assert.Equal("abc123.usw2", idTarget);

        string globalTarget = service.ResolveTunnelTarget("my-global-tunnel", "abc123", "usw2", preferGlobalName: true);
        Assert.Equal("my-global-tunnel", globalTarget);

        string proxy = service.BuildProxyCommand(
            idTarget,
            port: 2222,
            executablePath: @"C:\Program Files\Dev Tools\dtssh.exe",
            connectTimeoutSeconds: 45);
        Assert.Equal(
            "\"C:\\Program Files\\Dev Tools\\dtssh.exe\" devtunnel connect abc123.usw2 -p 2222 --connect-timeout 45",
            proxy);

        string sshCmd = service.BuildSshCommand(
            idTarget,
            port: 2222,
            userName: "devuser",
            executablePath: @"C:\Program Files\Dev Tools\dtssh.exe",
            connectTimeoutSeconds: 45);
        Assert.Equal(
            "ssh -o ProxyCommand=\"\\\"C:\\Program Files\\Dev Tools\\dtssh.exe\\\" devtunnel connect abc123.usw2 -p 2222 --connect-timeout 45\" devuser@abc123.usw2",
            sshCmd);

        string snippet = service.BuildSshConfigSnippet(
            "dt-devbox-2222",
            globalTarget,
            port: 2222,
            userName: "devuser",
            connectTimeoutSeconds: 60);
        Assert.Contains("Host dt-devbox-2222", snippet);
        Assert.Contains("HostName my-global-tunnel", snippet);
        Assert.Contains("User devuser", snippet);
        Assert.Contains("ProxyCommand dtssh devtunnel connect my-global-tunnel -p 2222 --connect-timeout 60", snippet);

        Assert.Throws<ArgumentOutOfRangeException>(() => service.BuildProxyCommand(idTarget, 22, connectTimeoutSeconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.BuildProxyCommand(idTarget, 22, connectTimeoutSeconds: 86401));
        Assert.Throws<ArgumentException>(() => service.BuildProxyCommand("bad;rm -rf /", 22));
        Assert.Throws<ArgumentException>(() => DtsshService.ValidateHostAlias("bad alias"));
    }

    [Fact]
    public void DtsshService_DetectsCustomPathAndPathEnvironment()
    {
        string pathCandidate = Path.Combine(@"C:\Tools\Bin", "dtssh.exe");
        DtsshService service = new(
            p => string.Equals(p, pathCandidate, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, @"D:\custom\dtssh.exe", StringComparison.OrdinalIgnoreCase),
            () => @"C:\Windows\System32;C:\Tools\Bin");

        DtsshDetectionResult fromPath = service.Detect();
        Assert.True(fromPath.IsAvailable);
        Assert.Equal(pathCandidate, fromPath.ResolvedPath);

        DtsshDetectionResult fromCustom = service.Detect(@"D:\custom\dtssh.exe");
        Assert.True(fromCustom.IsAvailable);
        Assert.Equal(@"D:\custom\dtssh.exe", fromCustom.ResolvedPath);

        DtsshDetectionResult missingCustom = service.Detect(@"D:\missing\dtssh.exe");
        Assert.False(missingCustom.IsAvailable);
        Assert.Null(missingCustom.ResolvedPath);
    }

    [Fact]
    public async Task SshConfigFileEditor_UpsertsManagedBlockWithoutCorruptingUserEntries()
    {
        SshConfigFileEditor editor = new();
        string tempDir = Path.Combine(Path.GetTempPath(), $"dtssh-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string configPath = Path.Combine(tempDir, "config");

        try
        {
            string initial = """
                Host existing-server
                    HostName 10.0.0.5
                    User ops
                """;
            await File.WriteAllTextAsync(configPath, initial);

            string snippetV1 = """
                Host dt-devbox
                    HostName t1.usw2
                    ProxyCommand dtssh devtunnel connect t1.usw2 -p 22
                """;
            await editor.SaveManagedEntryAsync("dt-devbox", snippetV1, configPath);
            string afterAppend = await File.ReadAllTextAsync(configPath);

            Assert.Contains("Host existing-server", afterAppend);
            Assert.Contains("# BEGIN DevTunnel UI: dt-devbox", afterAppend);
            Assert.Contains("ProxyCommand dtssh devtunnel connect t1.usw2 -p 22", afterAppend);
            Assert.Contains("# END DevTunnel UI: dt-devbox", afterAppend);

            // Re-saving same alias updates in place without duplicating the block.
            string snippetV2 = """
                Host dt-devbox
                    HostName t1.usw2
                    ProxyCommand dtssh devtunnel connect t1.usw2 -p 2222 --connect-timeout 45
                """;
            await editor.SaveManagedEntryAsync("dt-devbox", snippetV2, configPath);
            string afterUpdate = await File.ReadAllTextAsync(configPath);

            Assert.Contains("Host existing-server", afterUpdate);
            Assert.DoesNotContain("-p 22\n", afterUpdate);
            Assert.Contains("-p 2222 --connect-timeout 45", afterUpdate);
            Assert.Equal(1, afterUpdate.Split("# BEGIN DevTunnel UI: dt-devbox").Length - 1);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task TunnelsAndSettingsViewModels_IntegrateDtsshActionsAndCacheHint()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-ssh",
            ClusterId = "usw2",
            Name = "devbox",
            Ports =
            [
                new TunnelPort { PortNumber = 22, Protocol = "ssh" },
                new TunnelPort { PortNumber = 8080, Protocol = TunnelProtocol.Http },
            ],
        });

        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        InMemorySettingsStore settings = new();
        FakeClipboardLauncher clipboard = new();
        RecordingTerminalLauncher terminal = new();

        string fakeDtsshPath = @"C:\Tools\dtssh.exe";
        DtsshService dtssh = new(
            p => string.Equals(p, fakeDtsshPath, StringComparison.OrdinalIgnoreCase),
            () => @"C:\Tools");

        string tempConfigDir = Path.Combine(Path.GetTempPath(), $"dtssh-vm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempConfigDir);
        string tempConfigPath = Path.Combine(tempConfigDir, "config");

        try
        {
            SshConfigFileEditor editor = new();
            TestConfigEditor customEditor = new(editor, tempConfigPath);
            FakeDialogService dialogs = new()
            {
                NextSshConfigSave = new SshConfigSaveResult(
                    "dt-devbox",
                    dtssh.BuildSshConfigSnippet("dt-devbox", "t-ssh.usw2", 22),
                    CopyOnly: false),
            };

            TunnelsViewModel tunnelsVm = new(
                auth,
                mgmt,
                sessions,
                settings,
                dialogs,
                clipboard,
                new ImmediateUiDispatcher(),
                messenger,
                dtsshService: dtssh,
                sshConfigEditor: customEditor,
                sshTerminalLauncher: terminal);

            await tunnelsVm.OnNavigatedToAsync();
            tunnelsVm.SelectedTunnel = tunnelsVm.FilteredTunnels[0];

            Assert.Equal(2, tunnelsVm.Ports.Count);
            PortItemViewModel sshPort = tunnelsVm.Ports[0];
            PortItemViewModel httpPort = tunnelsVm.Ports[1];

            Assert.True(sshPort.HasDtsshActions);
            Assert.True(sshPort.CanLaunchDtsshTerminal);
            Assert.False(httpPort.HasDtsshActions);

            sshPort.CopyDtsshCommandCommand.Execute(null);
            Assert.Contains("ssh -o ProxyCommand=\"dtssh devtunnel connect t-ssh.usw2 -p 22\" t-ssh.usw2", clipboard.CopiedTexts);

            sshPort.CopyDtsshConfigCommand.Execute(null);
            Assert.Contains(clipboard.CopiedTexts, c => c.Contains("Host dt-devbox") && c.Contains("ProxyCommand dtssh devtunnel connect t-ssh.usw2 -p 22"));

            sshPort.OpenDtsshTerminalCommand.Execute(null);
            Assert.Single(terminal.Launches);
            Assert.Equal(("dtssh devtunnel connect t-ssh.usw2 -p 22", "t-ssh.usw2"), terminal.Launches[0]);

            await sshPort.SaveDtsshConfigCommand.ExecuteAsync(null);
            string saved = await File.ReadAllTextAsync(tempConfigPath);
            Assert.Contains("# BEGIN DevTunnel UI: dt-devbox", saved);

            // SettingsViewModel: timeout validation, persistence, and CLI cache hint.
            SettingsViewModel settingsVm = new(
                settings,
                auth,
                new FakeStartupTaskService(),
                messenger,
                clipboard,
                new FakeAppInfoProvider(),
                dtssh);
            await settingsVm.LoadCommand.ExecuteAsync(null);

            Assert.True(settingsVm.IsDtsshAvailable);
            Assert.False(settingsVm.ShowDtsshCacheHint);

            settingsVm.ShareCliTokenCache = false;
            Assert.True(settingsVm.ShowDtsshCacheHint);

            settingsVm.DtsshConnectTimeoutText = "60";
            await settingsVm.SaveDtsshSettingsCommand.ExecuteAsync(null);
            Assert.Equal(60, settings.Current.DtsshConnectTimeoutSeconds);
        }
        finally
        {
            Directory.Delete(tempConfigDir, recursive: true);
        }
    }

    [Fact]
    public void SshConfigDialogViewModel_ValidatesAliasAndUpdatesPreview()
    {
        DtsshService dtssh = new(_ => false, () => null);
        SshConfigDialogViewModel vm = new(dtssh, "dt-api", "t1.usw2", 22, @"C:\Users\dev\.ssh\config");

        Assert.True(vm.ValidateAndReport());
        Assert.Contains("Host dt-api", vm.PreviewSnippet);

        vm.UserName = "ubuntu";
        Assert.Contains("User ubuntu", vm.PreviewSnippet);

        vm.HostAlias = "invalid host";
        Assert.False(vm.ValidateAndReport());
        Assert.True(vm.HasErrors);
    }

    private sealed class RecordingTerminalLauncher : ISshTerminalLauncher
    {
        public List<(string ProxyCommand, string Destination)> Launches { get; } = [];

        public void LaunchSshWithProxyCommand(string proxyCommand, string destination) =>
            Launches.Add((proxyCommand, destination));
    }

    private sealed class TestConfigEditor(SshConfigFileEditor inner, string configPath) : ISshConfigFileEditor
    {
        public string DefaultConfigPath => configPath;

        public string UpsertManagedBlock(string existingContent, string hostAlias, string snippet) =>
            inner.UpsertManagedBlock(existingContent, hostAlias, snippet);

        public Task<string> SaveManagedEntryAsync(
            string hostAlias,
            string snippet,
            string? path = null,
            CancellationToken cancellationToken = default) =>
            inner.SaveManagedEntryAsync(hostAlias, snippet, path ?? configPath, cancellationToken);
    }
}
