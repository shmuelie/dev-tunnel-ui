namespace DevTunnelUi.ViewModels.Abstractions;

public sealed record ElevatedCommandResult(
    bool Succeeded,
    bool Cancelled,
    int? ExitCode,
    string Message);

public interface ILocalSshServerSetupLauncher
{
    Task<ElevatedCommandResult> LaunchElevatedCommandAsync(
        string powerShellCommand,
        CancellationToken cancellationToken = default);

    void OpenOptionalFeaturesSettings();
}
