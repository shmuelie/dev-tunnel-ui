using System.Diagnostics;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.App.Services;

public sealed class SshTerminalLauncher : ISshTerminalLauncher
{
    public void LaunchSshWithProxyCommand(string proxyCommand, string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(proxyCommand);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        string? wtPath = FindOnPath("wt.exe");
        if (!string.IsNullOrWhiteSpace(wtPath))
        {
            ProcessStartInfo wtInfo = new()
            {
                FileName = wtPath,
                UseShellExecute = false,
            };
            wtInfo.ArgumentList.Add("new-tab");
            wtInfo.ArgumentList.Add("--title");
            wtInfo.ArgumentList.Add($"SSH {destination}");
            wtInfo.ArgumentList.Add("--");
            wtInfo.ArgumentList.Add("ssh.exe");
            wtInfo.ArgumentList.Add("-o");
            wtInfo.ArgumentList.Add($"ProxyCommand={proxyCommand}");
            wtInfo.ArgumentList.Add(destination);
            Process.Start(wtInfo);
            return;
        }

        ProcessStartInfo sshInfo = new()
        {
            FileName = "ssh.exe",
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        sshInfo.ArgumentList.Add("-o");
        sshInfo.ArgumentList.Add($"ProxyCommand={proxyCommand}");
        sshInfo.ArgumentList.Add(destination);
        Process.Start(sshInfo);
    }

    public void LaunchSshHost(string hostAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostAlias);

        string? wtPath = FindOnPath("wt.exe");
        if (!string.IsNullOrWhiteSpace(wtPath))
        {
            ProcessStartInfo wtInfo = new()
            {
                FileName = wtPath,
                UseShellExecute = false,
            };
            wtInfo.ArgumentList.Add("new-tab");
            wtInfo.ArgumentList.Add("--title");
            wtInfo.ArgumentList.Add($"SSH {hostAlias}");
            wtInfo.ArgumentList.Add("--");
            wtInfo.ArgumentList.Add("ssh.exe");
            wtInfo.ArgumentList.Add(hostAlias);
            Process.Start(wtInfo);
            return;
        }

        ProcessStartInfo sshInfo = new()
        {
            FileName = "ssh.exe",
            UseShellExecute = false,
            CreateNoWindow = false,
        };
        sshInfo.ArgumentList.Add(hostAlias);
        Process.Start(sshInfo);
    }

    private static string? FindOnPath(string fileName)
    {
        string? path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        foreach (string raw in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string dir = raw.Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            try
            {
                string candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }
}
