using DevTunnelUi.Core.Ssh;
using DevTunnelUi.Tui;
using DevTunnelUi.Tui.Cli;
using DevTunnelUi.Tui.Services;
using DevTunnelUi.ViewModels;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class TuiTests
{
    [Fact]
    public void TuiCliOptions_ParsesInteractiveFlagsHelpVersionAndSshProxySubcommand()
    {
        Assert.True(TuiCliOptions.TryParse([], out TuiCliOptions? interactive, out string? err));
        Assert.Null(err);
        Assert.Equal(TuiCliMode.Interactive, interactive!.Mode);
        Assert.False(interactive.ForceDeviceCode);
        Assert.False(interactive.AllowPlaintextTokenCache);

        Assert.True(TuiCliOptions.TryParse(["--device-code", "--allow-plaintext-token-cache"], out TuiCliOptions? flags, out _));
        Assert.Equal(TuiCliMode.Interactive, flags!.Mode);
        Assert.True(flags.ForceDeviceCode);
        Assert.True(flags.AllowPlaintextTokenCache);

        Assert.True(TuiCliOptions.TryParse(["--help"], out TuiCliOptions? help, out _));
        Assert.Equal(TuiCliMode.Help, help!.Mode);

        Assert.True(TuiCliOptions.TryParse(["-v"], out TuiCliOptions? version, out _));
        Assert.Equal(TuiCliMode.Version, version!.Mode);

        Assert.True(TuiCliOptions.TryParse(
            ["ssh-proxy", "devtunnel", "connect", "box.usw2", "-p", "2222", "--connect-timeout", "45", "--access-token", "jwt"],
            out TuiCliOptions? proxy,
            out string? proxyErr));
        Assert.Null(proxyErr);
        Assert.Equal(TuiCliMode.SshProxy, proxy!.Mode);
        Assert.NotNull(proxy.ProxyOptions);
        Assert.Equal("box.usw2", proxy.ProxyOptions!.TunnelTarget);
        Assert.Equal((ushort)2222, proxy.ProxyOptions.Port);
        Assert.Equal(TimeSpan.FromSeconds(45), proxy.ProxyOptions.ConnectTimeout);
        Assert.Equal("jwt", proxy.ProxyOptions.AccessToken);

        Assert.False(TuiCliOptions.TryParse(["--unknown-flag"], out _, out string? unknownErr));
        Assert.Contains("Unknown argument", unknownErr);

        Assert.False(TuiCliOptions.TryParse(["ssh-proxy"], out _, out string? badProxyErr));
        Assert.NotNull(badProxyErr);
    }

    [Fact]
    public void TuiClipboardLauncher_EmitsOsc52AndFallsBackToCopyInHeadlessSessions()
    {
        TuiAppContext ctx = new();
        string? emittedOsc52 = null;
        string? launchedUrl = null;

        TuiClipboardLauncher headless = new(
            ctx,
            isHeadlessSession: () => true,
            writeOsc52: s => emittedOsc52 = s,
            launchProcess: u => launchedUrl = u);

        headless.CopyText("hello-tunnel");
        Assert.Equal("hello-tunnel", headless.LastCopiedText);
        Assert.Equal("\x1b]52;c;aGVsbG8tdHVubmVs\x07", emittedOsc52);

        // In headless mode, OpenUrl copies the URL rather than invoking a browser.
        headless.OpenUrl("https://microsoft.com/devicelogin");
        Assert.Null(launchedUrl);
        Assert.Equal("https://microsoft.com/devicelogin", headless.LastCopiedText);

        // Non-headless opens valid HTTP(S) URLs and ignores unsafe schemes.
        TuiClipboardLauncher desktop = new(
            ctx,
            isHeadlessSession: () => false,
            writeOsc52: _ => { },
            launchProcess: u => launchedUrl = u);

        desktop.OpenUrl("javascript:alert(1)");
        Assert.Null(launchedUrl);

        desktop.OpenUrl("https://github.com/login/device");
        Assert.Equal("https://github.com/login/device", launchedUrl);
    }

    [Fact]
    public async Task TuiHostAdapters_QueueSshCommandsAndReportExpectedHostMetadata()
    {
        TuiAppContext ctx = new();
        TuiSshTerminalLauncher launcher = new(ctx);

        launcher.LaunchSshHost("dt-workstation");
        PendingExternalCommand? hostCmd = ctx.TakePendingExternalCommand();
        Assert.NotNull(hostCmd);
        Assert.Equal("ssh", hostCmd!.FileName);
        Assert.Equal(["dt-workstation"], hostCmd.Arguments);
        Assert.Null(ctx.TakePendingExternalCommand());

        launcher.LaunchSshWithProxyCommand("devtunnel-ui ssh-proxy devtunnel connect t1.usw2 -p 22", "alice@t1.usw2");
        PendingExternalCommand? proxyCmd = ctx.TakePendingExternalCommand();
        Assert.NotNull(proxyCmd);
        Assert.Equal("ssh", proxyCmd!.FileName);
        Assert.Equal(["-o", "ProxyCommand=devtunnel-ui ssh-proxy devtunnel connect t1.usw2 -p 22", "alice@t1.usw2"], proxyCmd.Arguments);

        TuiStartupTaskService startup = new();
        StartupTaskStatusInfo status = await startup.GetStatusAsync();
        Assert.False(status.IsSupported);
        Assert.False(status.IsEnabled);

        TuiAppInfoProvider appInfo = new();
        Assert.Equal("Idle", appInfo.IdleSessionBadgeText);
        Assert.Contains("Terminal UI", appInfo.AboutDescription);
    }

    [Fact]
    public void BuildTuiHost_ResolvesAllViewModelsAndUsesBuiltInSshProxyCommandToken()
    {
        using IHost host = DevTunnelUi.Tui.Program.BuildTuiHost(new TuiCliOptions(TuiCliMode.Interactive));
        IServiceProvider sp = host.Services;

        IDtsshService dtssh = sp.GetRequiredService<IDtsshService>();
        DtsshDetectionResult detected = dtssh.Detect();
        Assert.True(detected.IsAvailable);
        Assert.Equal(DtsshSourceKind.Bundled, detected.Source);
        Assert.Equal(TuiCliOptions.BuiltInProxyCommandToken, detected.CommandToken);

        MainWindowViewModel mainVm = sp.GetRequiredService<MainWindowViewModel>();
        Assert.Equal("Idle", mainVm.SessionBadgeText);

        Assert.NotNull(sp.GetRequiredService<TunnelsViewModel>());
        Assert.NotNull(sp.GetRequiredService<SessionsViewModel>());
        Assert.NotNull(sp.GetRequiredService<SshConfigViewModel>());
        Assert.NotNull(sp.GetRequiredService<SshHostViewModel>());
        Assert.NotNull(sp.GetRequiredService<AccountViewModel>());
        Assert.NotNull(sp.GetRequiredService<DiagnosticsViewModel>());
        Assert.NotNull(sp.GetRequiredService<SettingsViewModel>());
        Assert.NotNull(sp.GetRequiredService<IDialogService>());

        mainVm.Dispose();
    }
}
