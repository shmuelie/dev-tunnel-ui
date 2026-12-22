using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.App.Services;

public sealed class LocalSshServerSetupLauncher : ILocalSshServerSetupLauncher
{
    private const int ErrorCancelled = 1223;

    public async Task<ElevatedCommandResult> LaunchElevatedCommandAsync(
        string powerShellCommand,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(powerShellCommand);

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(powerShellCommand));
        ProcessStartInfo psi = new()
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Normal,
        };

        try
        {
            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return new ElevatedCommandResult(false, false, null, "Could not start elevated PowerShell process.");
            }

            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return proc.ExitCode == 0
                ? new ElevatedCommandResult(true, false, 0, "Setup command completed successfully.")
                : new ElevatedCommandResult(false, false, proc.ExitCode, $"Setup command exited with code {proc.ExitCode}.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return new ElevatedCommandResult(
                Succeeded: false,
                Cancelled: true,
                ExitCode: null,
                Message: "Administrator elevation was cancelled. You can copy the PowerShell command and run it manually.");
        }
    }

    public void OpenOptionalFeaturesSettings()
    {
        ProcessStartInfo psi = new()
        {
            FileName = "ms-settings:optionalfeatures",
            UseShellExecute = true,
        };
        Process.Start(psi);
    }
}
