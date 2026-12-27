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
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Connections;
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
        string sysDir = Path.Combine(Path.GetTempPath(), "devtunnelui-sys");
        string toolsDir = Path.Combine(Path.GetTempPath(), "devtunnelui-tools", "bin");
        string pathCandidate = Path.Combine(toolsDir, "dtssh.exe");
        string customPath = Path.Combine(Path.GetTempPath(), "devtunnelui-custom", "dtssh.exe");
        string missingPath = Path.Combine(Path.GetTempPath(), "devtunnelui-missing", "dtssh.exe");

        DtsshService service = new(
            p => string.Equals(p, pathCandidate, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, customPath, StringComparison.OrdinalIgnoreCase),
            () => $"{sysDir}{Path.PathSeparator}{toolsDir}");

        DtsshDetectionResult fromPath = service.Detect();
        Assert.True(fromPath.IsAvailable);
        Assert.Equal(pathCandidate, fromPath.ResolvedPath);

        DtsshDetectionResult fromCustom = service.Detect(customPath);
        Assert.True(fromCustom.IsAvailable);
        Assert.Equal(customPath, fromCustom.ResolvedPath);

        DtsshDetectionResult missingCustom = service.Detect(missingPath);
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

        string fakeToolsDir = Path.Combine(Path.GetTempPath(), "devtunnelui-tools");
        string fakeDtsshPath = Path.Combine(fakeToolsDir, "dtssh.exe");
        DtsshService dtssh = new(
            p => string.Equals(p, fakeDtsshPath, StringComparison.OrdinalIgnoreCase),
            () => fakeToolsDir);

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

    [Fact]
    public void DtsshService_SupportsOpenSshTokensIdentityFileAndSafeHostPatterns()
    {
        DtsshService service = new(_ => false, () => null);

        string snippet = service.BuildSshConfigSnippet(
            "dev.local.example",
            "dev-local.usw2",
            port: 2222,
            userName: "root",
            connectTimeoutSeconds: 45,
            useOpenSshTokens: true,
            identityFile: @"C:\Users\dev user\.ssh\id_ed25519");

        Assert.Contains("Host dev.local.example", snippet);
        Assert.Contains("HostName dev-local.usw2", snippet);
        Assert.Contains("User root", snippet);
        Assert.Contains("Port 2222", snippet);
        Assert.Contains("IdentityFile \"C:\\Users\\dev user\\.ssh\\id_ed25519\"", snippet);
        Assert.Contains("ProxyCommand dtssh devtunnel connect %h --port %p --connect-timeout 45", snippet);

        Assert.Equal("*.usw2", DtsshService.ValidateHostAlias("*.usw2"));
        Assert.Throws<ArgumentException>(() => DtsshService.ValidateHostAlias("*"));
    }

    [Fact]
    public async Task SshConfigFileEditor_ParsesManagedAndUserEntriesAndSupportsRenameAndRemoval()
    {
        SshConfigFileEditor editor = new();
        string tempDir = Path.Combine(Path.GetTempPath(), $"dtssh-parse-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string configPath = Path.Combine(tempDir, "config");

        try
        {
            string initial = """
                Host regular-server
                    HostName 10.0.0.5
                    User ops

                Host dev.local.example
                    HostName dev-local.usw2
                    User root
                    Port 22
                    ProxyCommand dtssh devtunnel connect %h --port %p
                """;
            await File.WriteAllTextAsync(configPath, initial);

            string managedSnippet = """
                Host dt-api
                    HostName api-123.usw2
                    Port 2222
                    ProxyCommand dtssh devtunnel connect %h --port %p
                """;
            await editor.SaveManagedEntryAsync("dt-api", managedSnippet, configPath);

            IReadOnlyList<SshConfigEntry> entries = await editor.ReadEntriesAsync(configPath);
            Assert.Equal(2, entries.Count);

            SshConfigEntry userEntry = Assert.Single(entries, e => !e.IsManaged);
            Assert.Equal("dev.local.example", userEntry.HostAlias);
            Assert.Equal("dev-local.usw2", userEntry.HostName);
            Assert.Equal("root", userEntry.User);
            Assert.Equal((ushort)22, userEntry.Port);
            Assert.True(userEntry.UsesOpenSshTokens);

            SshConfigEntry managedEntry = Assert.Single(entries, e => e.IsManaged);
            Assert.Equal("dt-api", managedEntry.HostAlias);
            Assert.Equal((ushort)2222, managedEntry.Port);

            // Rename managed entry from dt-api -> dt-api-v2.
            string renamedSnippet = """
                Host dt-api-v2
                    HostName api-123.usw2
                    Port 2222
                    ProxyCommand dtssh devtunnel connect %h --port %p
                """;
            await editor.SaveManagedEntryAsync("dt-api-v2", renamedSnippet, previousHostAlias: "dt-api", configPath: configPath);
            entries = await editor.ReadEntriesAsync(configPath);
            Assert.Equal(2, entries.Count);
            Assert.DoesNotContain(entries, e => e.HostAlias == "dt-api");
            Assert.Contains(entries, e => e.HostAlias == "dt-api-v2" && e.IsManaged);

            // Remove managed entry and confirm user blocks stay intact.
            await editor.RemoveManagedEntryAsync("dt-api-v2", configPath);
            string afterRemove = await File.ReadAllTextAsync(configPath);
            Assert.Contains("Host regular-server", afterRemove);
            Assert.Contains("Host dev.local.example", afterRemove);
            Assert.DoesNotContain("dt-api-v2", afterRemove);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void MainWindowViewModel_TracksDtsshAvailabilityWhileKeepingSshNavigationAlwaysAccessible()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        TunnelSessionManager sessions = new(mgmt, mgmtFactory, new FakeTunnelConnectionFactory(), trace);
        InMemorySettingsStore settings = new();

        bool dtsshInstalled = false;
        DtsshService dtssh = new(
            p => dtsshInstalled && p.EndsWith("dtssh.exe", StringComparison.OrdinalIgnoreCase),
            () => @"C:\Tools");

        using MainWindowViewModel vm = new(auth, sessions, new ImmediateUiDispatcher(), messenger, settings, dtssh);
        Assert.False(vm.IsDtsshAvailable);

        dtsshInstalled = true;
        messenger.Send(new SettingsChangedMessage(settings.Current));
        Assert.True(vm.IsDtsshAvailable);

        // Staying on unified SSH page does not redirect away even if dtssh is unavailable.
        string? lastNav = null;
        vm.NavigationRequested += (_, tag) => lastNav = tag;
        vm.SelectedNavTag = "ssh";

        dtsshInstalled = false;
        messenger.Send(new SettingsChangedMessage(settings.Current));
        Assert.False(vm.IsDtsshAvailable);
        Assert.Equal("ssh", vm.SelectedNavTag);
        Assert.Null(lastNav);
    }

    [Fact]
    public async Task SshConfigViewModel_LoadsEntriesQuickFillsSavesLaunchesAndRemoves()
    {
        WeakReferenceMessenger messenger = new();
        FakeAuthService auth = new();
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-box",
            ClusterId = "usw2",
            Name = "my-devbox",
            Ports = [new TunnelPort { PortNumber = 22, Protocol = "ssh" }],
        });

        TraceSourceRingBuffer trace = new();
        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        DevTunnelManagementService mgmt = new(mgmtFactory, trace);
        InMemorySettingsStore settings = new();
        FakeClipboardLauncher clipboard = new();
        RecordingTerminalLauncher terminal = new();
        FakeDialogService dialogs = new() { NextConfirm = true };

        string toolsDir = Path.Combine(Path.GetTempPath(), "devtunnelui-tools");
        string toolsDtssh = Path.Combine(toolsDir, "dtssh.exe");
        DtsshService dtssh = new(
            p => string.Equals(p, toolsDtssh, StringComparison.OrdinalIgnoreCase),
            () => toolsDir);

        string tempDir = Path.Combine(Path.GetTempPath(), $"dtssh-sshvm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string configPath = Path.Combine(tempDir, "config");

        try
        {
            await File.WriteAllTextAsync(configPath, """
                Host existing-dt
                    HostName existing.usw2
                    Port 22
                    ProxyCommand dtssh devtunnel connect %h --port %p
                """);

            TestConfigEditor editor = new(new SshConfigFileEditor(), configPath);
            SshConfigViewModel vm = new(
                auth,
                mgmt,
                settings,
                dtssh,
                editor,
                dialogs,
                clipboard,
                terminal,
                new ImmediateUiDispatcher(),
                messenger);

            await vm.OnNavigatedToAsync();

            Assert.Single(vm.Entries);
            Assert.False(vm.Entries[0].IsManaged);
            Assert.Single(vm.TunnelCandidates);

            // Quick-fill from tunnel candidate.
            vm.SelectedTunnelCandidateIndex = 0;
            Assert.Equal("dt-my-devbox", vm.HostAlias);
            Assert.Equal("t-box.usw2", vm.HostName);
            Assert.Equal(22, vm.PortNumber);
            Assert.Contains("ProxyCommand dtssh devtunnel connect %h --port %p", vm.PreviewSnippet);

            // Toggle global tunnel name.
            vm.UseGlobalTunnelName = true;
            Assert.Equal("my-devbox", vm.HostName);

            // Save managed entry to ~/.ssh/config.
            vm.UserName = "ubuntu";
            await vm.SaveEntryCommand.ExecuteAsync(null);
            Assert.Equal(2, vm.Entries.Count);
            Assert.NotNull(vm.SelectedEntry);
            Assert.Equal("dt-my-devbox", vm.SelectedEntry!.HostAlias);
            Assert.True(vm.CanRemoveSelected);

            // Launch saved entry uses short ssh <alias>.
            vm.OpenSshTerminalCommand.Execute(null);
            Assert.Single(terminal.HostLaunches);
            Assert.Equal("dt-my-devbox", terminal.HostLaunches[0]);

            // Copy SSH command for saved entry copies `ssh <alias>`.
            vm.CopySshCommandCommand.Execute(null);
            Assert.Contains("ssh dt-my-devbox", clipboard.CopiedTexts);

            // Collision with unmanaged user alias is rejected cleanly.
            vm.NewEntryCommand.Execute(null);
            vm.HostAlias = "existing-dt";
            vm.HostName = "other.usw2";
            await vm.SaveEntryCommand.ExecuteAsync(null);
            Assert.True(vm.HasValidationError);

            // Remove managed entry.
            vm.SelectedEntry = vm.Entries.First(e => e.IsManaged);
            await vm.RemoveSelectedEntryCommand.ExecuteAsync(null);
            Assert.Single(vm.Entries);
            Assert.Equal("existing-dt", vm.Entries[0].HostAlias);

            vm.OnNavigatedFrom();
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void DtsshService_PrecedencePrefersCustomThenBundledAliasThenLocalBinaryThenPath()
    {
        string winAppsAlias = Path.Combine(@"C:\Users\dev\AppData\Local\Microsoft\WindowsApps", DtsshService.BundledAliasName);
        string appLocalProxy = Path.Combine(@"C:\App", DtsshService.BundledExecutableFileName);
        string pathDtssh = Path.Combine(@"C:\Tools", "dtssh.exe");
        string customDtssh = @"D:\custom\dtssh.exe";

        // 1. All present: custom wins when provided; bundled alias wins by default.
        DtsshService withAlias = new(
            p => string.Equals(p, winAppsAlias, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, appLocalProxy, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, pathDtssh, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, customDtssh, StringComparison.OrdinalIgnoreCase),
            () => @"C:\Tools",
            () => @"C:\App",
            () => @"C:\Users\dev\AppData\Local\Microsoft\WindowsApps");

        DtsshDetectionResult bundledAliasResult = withAlias.Detect();
        Assert.True(bundledAliasResult.IsAvailable);
        Assert.Equal(DtsshSourceKind.Bundled, bundledAliasResult.Source);
        Assert.Equal(DtsshService.BundledAliasName, bundledAliasResult.CommandToken);
        Assert.Equal(
            "devtunnelui-ssh.exe devtunnel connect t1.usw2 -p 22",
            withAlias.BuildProxyCommand("t1.usw2", 22));
        Assert.Contains(
            "ProxyCommand devtunnelui-ssh.exe devtunnel connect %h --port %p",
            withAlias.BuildSshConfigSnippet("dt-box", "t1.usw2", 2222, useOpenSshTokens: true));

        DtsshDetectionResult customResult = withAlias.Detect(customDtssh);
        Assert.True(customResult.IsAvailable);
        Assert.Equal(DtsshSourceKind.Custom, customResult.Source);
        Assert.Equal(customDtssh, customResult.ResolvedPath);

        DtsshDetectionResult missingCustom = withAlias.Detect(@"D:\missing\dtssh.exe");
        Assert.False(missingCustom.IsAvailable);
        Assert.Equal(DtsshSourceKind.None, missingCustom.Source);

        // 2. Side-by-side unpackaged proxy when alias is not registered.
        DtsshService withLocalOnly = new(
            p => string.Equals(p, appLocalProxy, StringComparison.OrdinalIgnoreCase)
                 || string.Equals(p, pathDtssh, StringComparison.OrdinalIgnoreCase),
            () => @"C:\Tools",
            () => @"C:\App",
            () => @"C:\Users\dev\AppData\Local\Microsoft\WindowsApps");

        DtsshDetectionResult localResult = withLocalOnly.Detect();
        Assert.True(localResult.IsAvailable);
        Assert.Equal(DtsshSourceKind.Bundled, localResult.Source);
        Assert.Equal(appLocalProxy, localResult.ResolvedPath);
        Assert.Equal(appLocalProxy, localResult.CommandToken);

        // 3. SettingsViewModel hides CLI cache mismatch hint when bundled helper is active.
        WeakReferenceMessenger messenger = new();
        InMemorySettingsStore settings = new();
        SettingsViewModel settingsVm = new(
            settings,
            new FakeAuthService(),
            new FakeStartupTaskService(),
            messenger,
            new FakeClipboardLauncher(),
            dtsshService: withAlias);
        settingsVm.RefreshDtsshDetection();
        settingsVm.ShareCliTokenCache = false;
        Assert.Equal(DtsshSourceKind.Bundled, settingsVm.ActiveDtsshSource);
        Assert.False(settingsVm.ShowDtsshCacheHint);
    }

    [Fact]
    public void DtsshProxyOptions_ParsesSupportedFormsAndRejectsInvalidArguments()
    {
        Assert.True(DtsshProxyOptions.TryParse(
            ["devtunnel", "connect", "abc123.usw2", "-p", "2222", "--connect-timeout", "45"],
            out DtsshProxyOptions? opts,
            out string? err));
        Assert.Null(err);
        Assert.NotNull(opts);
        Assert.Equal("abc123.usw2", opts!.TunnelTarget);
        Assert.Equal((ushort)2222, opts.Port);
        Assert.Equal(TimeSpan.FromSeconds(45), opts.ConnectTimeout);
        Assert.Equal(("abc123", "usw2"), opts.SplitTarget());

        Assert.True(DtsshProxyOptions.TryParse(
            ["devtunnel", "connect", "my-global-tunnel", "--port=22", "--connect-timeout=15", "--access-token", "tok"],
            out DtsshProxyOptions? globalOpts,
            out _));
        Assert.Equal(("my-global-tunnel", (string?)null), globalOpts!.SplitTarget());
        Assert.Equal("tok", globalOpts.AccessToken);

        Assert.True(DtsshProxyOptions.TryParse(["--help"], out DtsshProxyOptions? helpOpts, out _));
        Assert.True(helpOpts!.ShowHelp);

        Assert.False(DtsshProxyOptions.TryParse(["devtunnel", "connect"], out _, out string? missingTargetErr));
        Assert.Contains("target", missingTargetErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(DtsshProxyOptions.TryParse(["devtunnel", "connect", "t1.usw2", "-p", "0"], out _, out _));
        Assert.False(DtsshProxyOptions.TryParse(["devtunnel", "connect", "t1.usw2", "--connect-timeout", "99999"], out _, out _));
        Assert.False(DtsshProxyOptions.TryParse(["devtunnel", "connect", "t1.usw2", "--bogus"], out _, out _));
    }

    [Fact]
    public async Task DtsshProxyBridge_ConnectsWithoutLocalListenerAndPumpsStdio()
    {
        FakeTunnelManagementClient fakeMgmt = new();
        fakeMgmt.Tunnels.Add(new Tunnel
        {
            TunnelId = "t-ssh",
            ClusterId = "usw2",
            Ports = [new TunnelPort { PortNumber = 2222, Protocol = "ssh" }],
        });

        FakeManagementClientFactory mgmtFactory = new(fakeMgmt);
        TraceSourceRingBuffer trace = new();
        DevTunnelManagementService mgmtService = new(mgmtFactory, trace);

        byte[] remoteBytes = "SSH-2.0-OpenSSH_9.9\r\n"u8.ToArray();
        byte[] clientBytes = "SSH-2.0-Client\r\n"u8.ToArray();
        DuplexMemoryStream fakeTunnelStream = new(remoteBytes);

        FakeTunnelConnectionFactory connFactory = new();
        DtsshProxyBridge bridge = new(mgmtService, mgmtFactory, connFactory, trace);

        // Configure client stream once created via factory subclass / callback:
        StreamCallbackConnectionFactory wrappedFactory = new(connFactory, fakeTunnelStream);
        DtsshProxyBridge wrappedBridge = new(mgmtService, mgmtFactory, wrappedFactory, trace);

        using BlockingAfterPayloadStream stdin = new(clientBytes);
        using MemoryStream stdout = new();

        DtsshProxyOptions options = new("t-ssh.usw2", 2222, TimeSpan.FromSeconds(10), "jwt-token");
        await wrappedBridge.RunAsync(options, stdin, stdout);

        FakeTunnelClient createdClient = Assert.Single(connFactory.CreatedClients);
        Assert.False(createdClient.AcceptLocalConnectionsForForwardedPorts);
        Assert.Equal(2222, createdClient.WaitedPort);
        Assert.Equal(2222, createdClient.ConnectedForwardedPort);
        Assert.Equal("jwt-token", createdClient.ConnectedTunnel?.AccessTokens?["connect"]);
        Assert.Equal(remoteBytes, stdout.ToArray());
        Assert.Equal(clientBytes, fakeTunnelStream.WrittenBytes);

        // SshConfigFileEditor recognizes devtunnelui-ssh.exe ProxyCommand blocks too.
        SshConfigFileEditor editor = new();
        IReadOnlyList<SshConfigEntry> parsed = editor.ParseDtsshEntries("""
            Host devbox
                HostName t-ssh.usw2
                Port 2222
                ProxyCommand devtunnelui-ssh.exe devtunnel connect %h --port %p
            """);
        SshConfigEntry entry = Assert.Single(parsed);
        Assert.Equal("devbox", entry.HostAlias);
        Assert.Equal((ushort)2222, entry.Port);
        Assert.True(entry.UsesOpenSshTokens);
    }

    [Fact]
    public void DtsshService_SupportsBundledTuiCommandTokenAndEditorRecognition()
    {
        DtsshService tuiDtssh = new(
            fileExists: _ => false,
            getPathEnvironment: () => null,
            getAppBaseDirectory: () => null,
            getWindowsAppsDirectory: () => null,
            bundledCommandToken: "devtunnel-ui ssh-proxy",
            bundledResolvedPath: "/usr/local/bin/devtunnel-ui",
            includeWindowsExeNames: false);

        DtsshDetectionResult detected = tuiDtssh.Detect();
        Assert.True(detected.IsAvailable);
        Assert.Equal(DtsshSourceKind.Bundled, detected.Source);
        Assert.Equal("devtunnel-ui ssh-proxy", detected.CommandToken);
        Assert.Equal(
            "devtunnel-ui ssh-proxy devtunnel connect t1.usw2 -p 2222",
            tuiDtssh.BuildProxyCommand("t1.usw2", 2222));

        string snippet = tuiDtssh.BuildSshConfigSnippet("dt-linux", "t1.usw2", 2222, useOpenSshTokens: true);
        Assert.Contains("ProxyCommand devtunnel-ui ssh-proxy devtunnel connect %h --port %p", snippet);

        SshConfigFileEditor editor = new();
        IReadOnlyList<SshConfigEntry> parsed = editor.ParseDtsshEntries(snippet);
        SshConfigEntry entry = Assert.Single(parsed);
        Assert.Equal("dt-linux", entry.HostAlias);
        Assert.Equal((ushort)2222, entry.Port);
    }

    private sealed class StreamCallbackConnectionFactory(
        FakeTunnelConnectionFactory inner,
        Stream tunnelStream) : ITunnelConnectionFactory
    {
        public ITunnelHost CreateHost(Microsoft.DevTunnels.Management.ITunnelManagementClient managementClient, System.Diagnostics.TraceSource trace) =>
            inner.CreateHost(managementClient, trace);

        public ITunnelClient CreateClient(Microsoft.DevTunnels.Management.ITunnelManagementClient managementClient, System.Diagnostics.TraceSource trace)
        {
            FakeTunnelClient client = (FakeTunnelClient)inner.CreateClient(managementClient, trace);
            client.OnConnectToForwardedPort = _ => tunnelStream;
            return client;
        }
    }

    private sealed class DuplexMemoryStream(byte[] readPayload) : Stream
    {
        private readonly MemoryStream reader = new(readPayload);
        private readonly MemoryStream writer = new();
        private readonly TaskCompletionSource firstWriteReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public byte[] WrittenBytes => writer.ToArray();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => writer.Flush();
        public override int Read(byte[] buffer, int offset, int count) => reader.Read(buffer, offset, count);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await firstWriteReceived.Task.WaitAsync(cancellationToken);
            return await reader.ReadAsync(buffer, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => writer.Write(buffer, offset, count);
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await writer.WriteAsync(buffer, cancellationToken);
            firstWriteReceived.TrySetResult();
        }
    }

    private sealed class BlockingAfterPayloadStream(byte[] payload) : Stream
    {
        private readonly MemoryStream inner = new(payload);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int n = await inner.ReadAsync(buffer, cancellationToken);
            if (n > 0)
            {
                return n;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class RecordingTerminalLauncher : ISshTerminalLauncher
    {
        public List<(string ProxyCommand, string Destination)> Launches { get; } = [];
        public List<string> HostLaunches { get; } = [];

        public void LaunchSshWithProxyCommand(string proxyCommand, string destination) =>
            Launches.Add((proxyCommand, destination));

        public void LaunchSshHost(string hostAlias) =>
            HostLaunches.Add(hostAlias);
    }

    private sealed class TestConfigEditor(SshConfigFileEditor inner, string configPath) : ISshConfigFileEditor
    {
        public string DefaultConfigPath => configPath;

        public IReadOnlyList<SshConfigEntry> ParseDtsshEntries(string content) =>
            inner.ParseDtsshEntries(content);

        public Task<IReadOnlyList<SshConfigEntry>> ReadEntriesAsync(
            string? path = null,
            CancellationToken cancellationToken = default) =>
            inner.ReadEntriesAsync(path ?? configPath, cancellationToken);

        public string UpsertManagedBlock(string existingContent, string hostAlias, string snippet) =>
            inner.UpsertManagedBlock(existingContent, hostAlias, snippet);

        public string RemoveManagedBlock(string existingContent, string hostAlias) =>
            inner.RemoveManagedBlock(existingContent, hostAlias);

        public Task<string> SaveManagedEntryAsync(
            string hostAlias,
            string snippet,
            string? path = null,
            string? previousHostAlias = null,
            CancellationToken cancellationToken = default) =>
            inner.SaveManagedEntryAsync(hostAlias, snippet, path ?? configPath, previousHostAlias, cancellationToken);

        public Task<string> RemoveManagedEntryAsync(
            string hostAlias,
            string? path = null,
            CancellationToken cancellationToken = default) =>
            inner.RemoveManagedEntryAsync(hostAlias, path ?? configPath, cancellationToken);
    }
}
