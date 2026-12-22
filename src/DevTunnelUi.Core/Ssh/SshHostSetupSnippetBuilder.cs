using System.Text;

namespace DevTunnelUi.Core.Ssh;

public sealed record SshHostClientSnippets(
    string HostAlias,
    string DtsshConfigBlock,
    string DtsshOneLiner,
    string DevTunnelCliSteps,
    string VsCodeRemoteCommand);

public static class SshHostSetupSnippetBuilder
{
    public static string SanitizeMachineTunnelName(string? machineName)
    {
        if (string.IsNullOrWhiteSpace(machineName))
        {
            return "this-machine-ssh";
        }

        StringBuilder sb = new(machineName.Length + 4);
        foreach (char ch in machineName.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        string clean = sb.ToString().Trim('-');
        if (clean.Length == 0)
        {
            return "this-machine-ssh";
        }

        if (clean.Length > 48)
        {
            clean = clean[..48].TrimEnd('-');
        }

        return clean.EndsWith("-ssh", StringComparison.Ordinal) ? clean : $"{clean}-ssh";
    }

    public static SshHostClientSnippets BuildClientSnippets(
        IDtsshService dtsshService,
        string tunnelTarget,
        ushort port,
        string? userName,
        string? hostAlias = null,
        string? remoteProxyExecutable = null)
    {
        ArgumentNullException.ThrowIfNull(dtsshService);
        ArgumentException.ThrowIfNullOrWhiteSpace(tunnelTarget);

        string effectiveAlias = string.IsNullOrWhiteSpace(hostAlias)
            ? BuildAliasFromTarget(tunnelTarget, port)
            : DtsshService.ValidateHostAlias(hostAlias);

        // On remote client machines, external dtssh is the universal cross-platform ProxyCommand unless specified.
        string proxyExe = string.IsNullOrWhiteSpace(remoteProxyExecutable) ? "dtssh" : remoteProxyExecutable;

        string dtsshBlock = dtsshService.BuildSshConfigSnippet(
            hostAlias: effectiveAlias,
            tunnelTarget: tunnelTarget,
            port: port,
            userName: string.IsNullOrWhiteSpace(userName) ? null : userName.Trim(),
            executablePath: proxyExe,
            useOpenSshTokens: true);

        string dtsshOneLiner = dtsshService.BuildSshCommand(
            tunnelTarget: tunnelTarget,
            port: port,
            userName: string.IsNullOrWhiteSpace(userName) ? null : userName.Trim(),
            executablePath: proxyExe);

        string userPrefix = string.IsNullOrWhiteSpace(userName) ? string.Empty : $"{userName.Trim()}@";
        string cliSteps = $"# Terminal 1 — open local port forwarding{Environment.NewLine}"
            + $"devtunnel connect {tunnelTarget}{Environment.NewLine}{Environment.NewLine}"
            + $"# Terminal 2 — connect with OpenSSH{Environment.NewLine}"
            + $"ssh {userPrefix}127.0.0.1 -p {port}";

        string vsCodeCmd = $"code --remote ssh-remote+{effectiveAlias}";

        return new SshHostClientSnippets(
            HostAlias: effectiveAlias,
            DtsshConfigBlock: dtsshBlock,
            DtsshOneLiner: dtsshOneLiner,
            DevTunnelCliSteps: cliSteps,
            VsCodeRemoteCommand: vsCodeCmd);
    }

    private static string BuildAliasFromTarget(string target, ushort port)
    {
        StringBuilder sb = new(target.Length + 8);
        foreach (char ch in target.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')
            {
                sb.Append(ch);
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        string baseAlias = sb.ToString().Trim('-');
        if (string.IsNullOrEmpty(baseAlias))
        {
            baseAlias = "machine";
        }

        return port == 22 ? $"dt-{baseAlias}" : $"dt-{baseAlias}-{port}";
    }
}
