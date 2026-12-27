using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.Tui.Services;

internal sealed class TuiSshTerminalLauncher(TuiAppContext appContext) : ISshTerminalLauncher
{
    public void LaunchSshWithProxyCommand(string proxyCommand, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proxyCommand);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        string[] args = ["-o", $"ProxyCommand={proxyCommand}", destination];
        string display = $"ssh -o ProxyCommand=\"{proxyCommand.Replace("\"", "\\\"", StringComparison.Ordinal)}\" {destination}";
        appContext.RequestExternalCommand("ssh", args, display);
    }

    public void LaunchSshHost(string hostAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostAlias);

        string trimmed = hostAlias.Trim();
        appContext.RequestExternalCommand("ssh", [trimmed], $"ssh {trimmed}");
    }
}

internal sealed class TuiStartupTaskService : IStartupTaskService
{
    private static readonly StartupTaskStatusInfo Unsupported = new(
        IsSupported: false,
        IsEnabled: false,
        StatusText: "Not applicable in Terminal UI");

    public Task<StartupTaskStatusInfo> GetStatusAsync() => Task.FromResult(Unsupported);
    public Task<StartupTaskStatusInfo> SetEnabledAsync(bool enable) => Task.FromResult(Unsupported);
}

internal sealed class TuiLocalSshServerSetupLauncher : ILocalSshServerSetupLauncher
{
    public Task<ElevatedCommandResult> LaunchElevatedCommandAsync(
        string powerShellCommand,
        CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(new ElevatedCommandResult(
                Succeeded: false,
                Cancelled: false,
                ExitCode: null,
                Message: "Elevated Windows OpenSSH Server setup is only supported on Windows."));
        }

        return Task.FromResult(new ElevatedCommandResult(
            Succeeded: false,
            Cancelled: false,
            ExitCode: null,
            Message: "Copy and run the PowerShell setup command in an elevated Windows PowerShell terminal."));
    }

    public void OpenOptionalFeaturesSettings()
    {
        // Not applicable in terminal UI.
    }
}
