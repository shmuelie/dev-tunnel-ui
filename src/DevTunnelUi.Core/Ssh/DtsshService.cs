using System.Text;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Ssh;

public sealed record DtsshDetectionResult(
    bool IsAvailable,
    string? ResolvedPath,
    string StatusText);

public interface IDtsshService
{
    DtsshDetectionResult Detect(string? configuredPath = null);
    string ResolveTunnelTarget(Tunnel tunnel, bool preferGlobalName = false);
    string ResolveTunnelTarget(string? tunnelName, string? tunnelId, string? clusterId, bool preferGlobalName = false);
    bool IsSshPortCandidate(TunnelPort port);
    string BuildDefaultHostAlias(Tunnel tunnel, ushort port);
    string BuildProxyCommand(string tunnelTarget, ushort port = 22, string? executablePath = null, int? connectTimeoutSeconds = null);
    string BuildOpenSshTokenProxyCommand(string? executablePath = null, int? connectTimeoutSeconds = null);
    string BuildSshCommand(string tunnelTarget, ushort port = 22, string? userName = null, string? executablePath = null, int? connectTimeoutSeconds = null);
    string BuildSshConfigSnippet(
        string hostAlias,
        string tunnelTarget,
        ushort port = 22,
        string? userName = null,
        string? executablePath = null,
        int? connectTimeoutSeconds = null,
        bool useOpenSshTokens = false,
        string? identityFile = null);
}

public sealed class DtsshService : IDtsshService
{
    public const int MinConnectTimeoutSeconds = 1;
    public const int MaxConnectTimeoutSeconds = 86400;

    private readonly Func<string, bool> fileExists;
    private readonly Func<string?> getPathEnvironment;

    public DtsshService()
        : this(File.Exists, () => Environment.GetEnvironmentVariable("PATH"))
    {
    }

    public DtsshService(Func<string, bool> fileExists, Func<string?> getPathEnvironment)
    {
        this.fileExists = fileExists;
        this.getPathEnvironment = getPathEnvironment;
    }

    public DtsshDetectionResult Detect(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string trimmed = configuredPath.Trim().Trim('"');
            if (fileExists(trimmed))
            {
                return new DtsshDetectionResult(true, trimmed, $"Detected (custom path): {trimmed}");
            }

            return new DtsshDetectionResult(false, null, $"Configured dtssh executable not found: {trimmed}");
        }

        string? pathEnv = getPathEnvironment();
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            string[] candidateNames = ["dtssh.exe", "dtssh"];
            foreach (string rawEntry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string dir = rawEntry.Trim('"');
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                foreach (string name in candidateNames)
                {
                    string candidate;
                    try
                    {
                        candidate = Path.Combine(dir, name);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    if (fileExists(candidate))
                    {
                        return new DtsshDetectionResult(true, candidate, $"Detected on PATH: {candidate}");
                    }
                }
            }
        }

        return new DtsshDetectionResult(
            false,
            null,
            "Not found on PATH — install dtssh or set a custom path below (snippet copy still works).");
    }

    public string ResolveTunnelTarget(Tunnel tunnel, bool preferGlobalName = false)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        return ResolveTunnelTarget(tunnel.Name, tunnel.TunnelId, tunnel.ClusterId, preferGlobalName);
    }

    public string ResolveTunnelTarget(
        string? tunnelName,
        string? tunnelId,
        string? clusterId,
        bool preferGlobalName = false)
    {
        string? cleanName = SanitizeTokenOrNull(tunnelName);
        string? cleanId = SanitizeTokenOrNull(tunnelId);
        string? cleanCluster = SanitizeTokenOrNull(clusterId);

        if (preferGlobalName && !string.IsNullOrWhiteSpace(cleanName))
        {
            return cleanName;
        }

        if (!string.IsNullOrWhiteSpace(cleanId) && !string.IsNullOrWhiteSpace(cleanCluster))
        {
            return $"{cleanId}.{cleanCluster}";
        }

        if (!string.IsNullOrWhiteSpace(cleanName))
        {
            return cleanName;
        }

        if (!string.IsNullOrWhiteSpace(cleanId))
        {
            return cleanId;
        }

        throw new ArgumentException("A tunnel ID or global tunnel name is required.");
    }

    public bool IsSshPortCandidate(TunnelPort port)
    {
        ArgumentNullException.ThrowIfNull(port);
        if (port.PortNumber == 22)
        {
            return true;
        }

        string protocol = port.Protocol?.Trim() ?? string.Empty;
        return string.IsNullOrEmpty(protocol)
            || string.Equals(protocol, "ssh", StringComparison.OrdinalIgnoreCase)
            || string.Equals(protocol, TunnelProtocol.Auto, StringComparison.OrdinalIgnoreCase);
    }

    public string BuildDefaultHostAlias(Tunnel tunnel, ushort port)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        string rawBase = !string.IsNullOrWhiteSpace(tunnel.Name)
            ? tunnel.Name
            : tunnel.TunnelId ?? "devtunnel";

        StringBuilder sb = new(rawBase.Length + 8);
        foreach (char ch in rawBase.Trim().ToLowerInvariant())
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

        string alias = sb.ToString().Trim('-');
        if (string.IsNullOrEmpty(alias))
        {
            alias = "devtunnel";
        }

        return port == 22 ? $"dt-{alias}" : $"dt-{alias}-{port}";
    }

    public string BuildProxyCommand(
        string tunnelTarget,
        ushort port = 22,
        string? executablePath = null,
        int? connectTimeoutSeconds = null)
    {
        string target = ValidateNoControlOrWhitespace(tunnelTarget, nameof(tunnelTarget));
        if (port == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        if (connectTimeoutSeconds is { } timeout
            && (timeout < MinConnectTimeoutSeconds || timeout > MaxConnectTimeoutSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(connectTimeoutSeconds),
                $"Connect timeout must be between {MinConnectTimeoutSeconds} and {MaxConnectTimeoutSeconds} seconds.");
        }

        string exe = FormatExecutableToken(executablePath);
        StringBuilder sb = new();
        sb.Append(exe).Append(" devtunnel connect ").Append(target).Append(" -p ").Append(port);

        if (connectTimeoutSeconds is { } validTimeout)
        {
            sb.Append(" --connect-timeout ").Append(validTimeout);
        }

        return sb.ToString();
    }

    public string BuildOpenSshTokenProxyCommand(
        string? executablePath = null,
        int? connectTimeoutSeconds = null)
    {
        if (connectTimeoutSeconds is { } timeout
            && (timeout < MinConnectTimeoutSeconds || timeout > MaxConnectTimeoutSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(connectTimeoutSeconds),
                $"Connect timeout must be between {MinConnectTimeoutSeconds} and {MaxConnectTimeoutSeconds} seconds.");
        }

        string exe = FormatExecutableToken(executablePath);
        StringBuilder sb = new();
        sb.Append(exe).Append(" devtunnel connect %h --port %p");

        if (connectTimeoutSeconds is { } validTimeout)
        {
            sb.Append(" --connect-timeout ").Append(validTimeout);
        }

        return sb.ToString();
    }

    public string BuildSshCommand(
        string tunnelTarget,
        ushort port = 22,
        string? userName = null,
        string? executablePath = null,
        int? connectTimeoutSeconds = null)
    {
        string target = ValidateNoControlOrWhitespace(tunnelTarget, nameof(tunnelTarget));
        string proxy = BuildProxyCommand(target, port, executablePath, connectTimeoutSeconds);
        string escapedProxy = proxy.Replace("\"", "\\\"", StringComparison.Ordinal);

        string destination = target;
        if (!string.IsNullOrWhiteSpace(userName))
        {
            string cleanUser = ValidateNoControlOrWhitespace(userName, nameof(userName));
            destination = $"{cleanUser}@{target}";
        }

        return $"ssh -o ProxyCommand=\"{escapedProxy}\" {destination}";
    }

    public string BuildSshConfigSnippet(
        string hostAlias,
        string tunnelTarget,
        ushort port = 22,
        string? userName = null,
        string? executablePath = null,
        int? connectTimeoutSeconds = null,
        bool useOpenSshTokens = false,
        string? identityFile = null)
    {
        string alias = ValidateHostAlias(hostAlias);
        string target = ValidateNoControlOrWhitespace(tunnelTarget, nameof(tunnelTarget));
        if (port == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        string proxy = useOpenSshTokens
            ? BuildOpenSshTokenProxyCommand(executablePath, connectTimeoutSeconds)
            : BuildProxyCommand(target, port, executablePath, connectTimeoutSeconds);

        StringBuilder sb = new();
        sb.Append("Host ").AppendLine(alias);
        sb.Append("    HostName ").AppendLine(target);
        if (!string.IsNullOrWhiteSpace(userName))
        {
            string cleanUser = ValidateNoControlOrWhitespace(userName, nameof(userName));
            sb.Append("    User ").AppendLine(cleanUser);
        }

        if (useOpenSshTokens)
        {
            sb.Append("    Port ").Append(port).AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(identityFile))
        {
            string formattedIdentity = FormatPathToken(identityFile, nameof(identityFile));
            sb.Append("    IdentityFile ").AppendLine(formattedIdentity);
        }

        sb.Append("    ProxyCommand ").Append(proxy);
        return sb.ToString();
    }

    public static string ValidateHostAlias(string? hostAlias)
    {
        string trimmed = ValidateNoControlOrWhitespace(hostAlias, nameof(hostAlias));
        if (string.Equals(trimmed, "*", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Host alias cannot be a bare '*' wildcard because it would match every SSH host.",
                nameof(hostAlias));
        }

        foreach (char ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or '*' or '?'))
            {
                throw new ArgumentException(
                    "Host alias may only contain ASCII letters, digits, '.', '_', '-', '*', or '?'.",
                    nameof(hostAlias));
            }
        }

        return trimmed;
    }

    private static string FormatExecutableToken(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return "dtssh";
        }

        return FormatPathToken(executablePath, nameof(executablePath));
    }

    private static string FormatPathToken(string pathValue, string paramName)
    {
        string trimmed = pathValue.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ArgumentException("Path cannot be empty.", paramName);
        }

        if (trimmed.Any(c => char.IsControl(c) || c == '"'))
        {
            throw new ArgumentException("Path contains invalid characters.", paramName);
        }

        return trimmed.Any(char.IsWhiteSpace) ? $"\"{trimmed}\"" : trimmed;
    }

    private static string? SanitizeTokenOrNull(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return ValidateNoControlOrWhitespace(value, nameof(value));
    }

    private static string ValidateNoControlOrWhitespace(string? value, string paramName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Value cannot be empty.", paramName);
        }

        string trimmed = value.Trim();
        foreach (char ch in trimmed)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch is '"' or '\'' or ';' or '&' or '|' or '`' or '$')
            {
                throw new ArgumentException($"Value '{trimmed}' contains disallowed characters.", paramName);
            }
        }

        return trimmed;
    }
}
