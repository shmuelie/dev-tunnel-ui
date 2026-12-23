using System.Text;
using DevTunnelUi.Dsc.Models;
using DevTunnelUi.Dsc.Storage;
using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;

namespace DevTunnelUi.Dsc.Handlers;

internal sealed class SshHostEntryResourceHandler : DscSchemaResourceHandlerBase<SshHostEntryProperties>
{
    public const string CanonicalResourceType = "Shmuelie.DevTunnelUi/SshHostEntry";
    private const string BeginPrefix = "# BEGIN DevTunnel UI: ";
    private const string EndPrefix = "# END DevTunnel UI: ";
    private const string DefaultProxyExecutable = "devtunnelui-ssh.exe";

    public SshHostEntryResourceHandler()
        : base(DevTunnelUiDscJsonContext.Default.SshHostEntryProperties)
    {
    }

    public override string ResourceType => CanonicalResourceType;
    public override string CommandName => "ssh-host";
    public override string Description => "Manage a DevTunnel UI-managed OpenSSH Host entry in ~/.ssh/config.";
    public override IReadOnlyList<string> Tags => ["devtunnel", "ssh", "openssh"];
    public override bool HandlesExist => true;

    public override DscResourceCapabilities Capabilities =>
        DscResourceCapabilities.Get
        | DscResourceCapabilities.Test
        | DscResourceCapabilities.Set
        | DscResourceCapabilities.WhatIf
        | DscResourceCapabilities.Delete
        | DscResourceCapabilities.Export;

    public static string GetDefaultSshConfigPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".ssh",
            "config");

    protected override Task<SshHostEntryProperties> GetCoreAsync(
        SshHostEntryProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string alias = ValidateHostAlias(desired.HostAlias);
        string path = ResolveSshConfigPath(desired.ConfigPath);
        string? explicitPath = IsDefaultSshConfigPath(desired.ConfigPath) ? null : desired.ConfigPath;
        return Task.FromResult(ReadManagedEntry(path, alias, explicitPath));
    }

    protected override Task<DscResourceTestResult<SshHostEntryProperties>> TestCoreAsync(
        SshHostEntryProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string alias = ValidateHostAlias(desired.HostAlias);
        string path = ResolveSshConfigPath(desired.ConfigPath);
        string? explicitPath = IsDefaultSshConfigPath(desired.ConfigPath) ? null : desired.ConfigPath;
        SshHostEntryProperties actual = ReadManagedEntry(path, alias, explicitPath);
        List<string> diff = ComputeDiff(actual, desired);
        return Task.FromResult(new DscResourceTestResult<SshHostEntryProperties>(
            actual,
            diff.Count == 0,
            diff));
    }

    protected override async Task<DscResourceSetResult<SshHostEntryProperties>> SetCoreAsync(
        SshHostEntryProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string alias = ValidateHostAlias(desired.HostAlias);
        string path = ResolveSshConfigPath(desired.ConfigPath);
        string? explicitPath = IsDefaultSshConfigPath(desired.ConfigPath) ? null : desired.ConfigPath;

        SshHostEntryProperties before = ReadManagedEntry(path, alias, explicitPath);
        List<string> diff = ComputeDiff(before, desired);
        if (diff.Count == 0)
        {
            return new DscResourceSetResult<SshHostEntryProperties>(before, before, []);
        }

        bool wantExist = desired.Exist ?? true;
        await context.TraceAsync(
            DscMessageLevel.Information,
            wantExist
                ? $"Upserting managed SSH Host '{alias}' in '{path}'."
                : $"Removing managed SSH Host '{alias}' from '{path}'.",
            cancellationToken).ConfigureAwait(false);

        string existingContent = File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false) : string.Empty;
        string updatedContent = wantExist
            ? UpsertManagedBlock(existingContent, alias, BuildSnippet(alias, desired))
            : RemoveManagedBlock(existingContent, alias);

        if (context.ExecutionType == DscExecutionKind.Actual)
        {
            SettingsFilePatcher.WriteTextAtomic(path, updatedContent);
            SshHostEntryProperties after = ReadManagedEntry(path, alias, explicitPath);
            return new DscResourceSetResult<SshHostEntryProperties>(before, after, diff);
        }

        SshHostEntryProperties simulatedAfter = ReadManagedEntryFromContent(updatedContent, alias, explicitPath);
        return new DscResourceSetResult<SshHostEntryProperties>(before, simulatedAfter, diff);
    }

    protected override async Task DeleteCoreAsync(
        SshHostEntryProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string alias = ValidateHostAlias(desired.HostAlias);
        string path = ResolveSshConfigPath(desired.ConfigPath);
        await context.TraceAsync(DscMessageLevel.Information, $"Deleting managed SSH Host '{alias}' from '{path}'.", cancellationToken)
            .ConfigureAwait(false);

        if (context.ExecutionType == DscExecutionKind.Actual && File.Exists(path))
        {
            string existing = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            string updated = RemoveManagedBlock(existing, alias);
            SettingsFilePatcher.WriteTextAtomic(path, updated);
        }
    }

    protected override Task<DscConfigurationDocument> ExportCoreAsync(
        SshHostEntryProperties? filter,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string path = ResolveSshConfigPath(filter?.ConfigPath);
        string? explicitPath = filter is not null && !IsDefaultSshConfigPath(filter.ConfigPath) ? filter.ConfigPath : null;
        string content = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;

        List<DscConfigurationResource> resources = [];
        foreach (SshHostEntryProperties entry in ParseAllManagedEntries(content, explicitPath))
        {
            resources.Add(new DscConfigurationResource
            {
                Name = $"SSH Host {entry.HostAlias}",
                Type = ResourceType,
            }.WithProperties(entry, DevTunnelUiDscJsonContext.Default.SshHostEntryProperties));
        }

        return Task.FromResult(new DscConfigurationDocument
        {
            Schema = DscConfigurationDocumentBuilder.DefaultSchemaUri,
            Resources = resources,
        });
    }

    private static string ResolveSshConfigPath(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return GetDefaultSshConfigPath();
        }

        if (configuredPath.IndexOf('\0') >= 0)
        {
            throw new DscResourceInputException("Property 'configPath' contains an invalid NUL character.");
        }

        return Path.GetFullPath(configuredPath.Trim());
    }

    private static bool IsDefaultSshConfigPath(string? configuredPath) =>
        string.IsNullOrWhiteSpace(configuredPath)
        || string.Equals(
            Path.GetFullPath(configuredPath.Trim()),
            Path.GetFullPath(GetDefaultSshConfigPath()),
            StringComparison.OrdinalIgnoreCase);

    private static string ValidateHostAlias(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            throw new DscResourceInputException("Property 'hostAlias' must be non-empty.");
        }

        string trimmed = alias.Trim();
        if (trimmed == "*")
        {
            throw new DscResourceInputException("Property 'hostAlias' cannot be a bare '*' wildcard.");
        }

        foreach (char ch in trimmed)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or '*' or '?'))
            {
                throw new DscResourceInputException($"Property 'hostAlias' contains disallowed character '{ch}'.");
            }
        }

        return trimmed;
    }

    private static void ValidateDesired(SshHostEntryProperties desired)
    {
        _ = ValidateHostAlias(desired.HostAlias);
        bool wantExist = desired.Exist ?? true;
        if (wantExist && string.IsNullOrWhiteSpace(desired.HostName))
        {
            throw new DscResourceInputException("Property 'hostName' is required when '_exist' is true.");
        }

        if (desired.HostName is not null)
        {
            ValidateToken(desired.HostName, "hostName");
        }

        if (!string.IsNullOrWhiteSpace(desired.User))
        {
            ValidateToken(desired.User, "user");
        }

        if (desired.Port is { } port && (port < 1 || port > 65535))
        {
            throw new DscResourceInputException("Property 'port' must be between 1 and 65535.");
        }

        if (desired.ConnectTimeoutSeconds is { } timeout && (timeout < 1 || timeout > 86400))
        {
            throw new DscResourceInputException("Property 'connectTimeoutSeconds' must be between 1 and 86400.");
        }
    }

    private static void ValidateToken(string value, string paramName)
    {
        string trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            throw new DscResourceInputException($"Property '{paramName}' cannot be empty.");
        }

        foreach (char ch in trimmed)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch) || ch is '"' or '\'' or ';' or '&' or '|' or '`' or '$')
            {
                throw new DscResourceInputException($"Property '{paramName}' contains disallowed character '{ch}'.");
            }
        }
    }

    private static string BuildSnippet(string alias, SshHostEntryProperties desired)
    {
        string target = desired.HostName!.Trim();
        int port = desired.Port ?? 22;
        bool useTokens = desired.UseOpenSshTokens ?? true;
        string exeRaw = string.IsNullOrWhiteSpace(desired.ProxyExecutable) ? DefaultProxyExecutable : desired.ProxyExecutable.Trim().Trim('"');
        string exe = exeRaw.Any(char.IsWhiteSpace) ? $"\"{exeRaw}\"" : exeRaw;

        StringBuilder proxy = new();
        proxy.Append(exe).Append(" devtunnel connect ");
        if (useTokens)
        {
            proxy.Append("%h --port %p");
        }
        else
        {
            proxy.Append(target).Append(" -p ").Append(port);
        }

        if (desired.ConnectTimeoutSeconds is { } timeout)
        {
            proxy.Append(" --connect-timeout ").Append(timeout);
        }

        StringBuilder sb = new();
        sb.Append("Host ").AppendLine(alias);
        sb.Append("    HostName ").AppendLine(target);
        if (!string.IsNullOrWhiteSpace(desired.User))
        {
            sb.Append("    User ").AppendLine(desired.User.Trim());
        }

        if (useTokens)
        {
            sb.Append("    Port ").Append(port).AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(desired.IdentityFile))
        {
            string id = desired.IdentityFile.Trim().Trim('"');
            sb.Append("    IdentityFile ").AppendLine(id.Any(char.IsWhiteSpace) ? $"\"{id}\"" : id);
        }

        sb.Append("    ProxyCommand ").Append(proxy);
        return sb.ToString();
    }

    private static SshHostEntryProperties ReadManagedEntry(string path, string alias, string? explicitPath)
    {
        if (!File.Exists(path))
        {
            return new SshHostEntryProperties { ConfigPath = explicitPath, HostAlias = alias, Exist = false };
        }

        string content = File.ReadAllText(path, Encoding.UTF8);
        return ReadManagedEntryFromContent(content, alias, explicitPath);
    }

    private static SshHostEntryProperties ReadManagedEntryFromContent(string content, string alias, string? explicitPath)
    {
        foreach (SshHostEntryProperties entry in ParseAllManagedEntries(content, explicitPath))
        {
            if (string.Equals(entry.HostAlias, alias, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }
        }

        return new SshHostEntryProperties { ConfigPath = explicitPath, HostAlias = alias, Exist = false };
    }

    private static List<SshHostEntryProperties> ParseAllManagedEntries(string content, string? explicitPath)
    {
        List<SshHostEntryProperties> list = [];
        if (string.IsNullOrWhiteSpace(content))
        {
            return list;
        }

        string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int i = 0;
        while (i < lines.Length)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith(BeginPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string alias = trimmed[BeginPrefix.Length..].Trim();
                string endMarker = $"{EndPrefix}{alias}";
                int end = i + 1;
                List<string> block = [];
                while (end < lines.Length && !string.Equals(lines[end].Trim(), endMarker, StringComparison.OrdinalIgnoreCase))
                {
                    block.Add(lines[end]);
                    end++;
                }

                if (end < lines.Length)
                {
                    list.Add(ParseBlock(alias, block, explicitPath));
                    i = end + 1;
                    continue;
                }
            }

            i++;
        }

        return list;
    }

    private static SshHostEntryProperties ParseBlock(string alias, List<string> blockLines, string? explicitPath)
    {
        string? hostName = null;
        string? user = null;
        int? port = null;
        string? identityFile = null;
        string? proxyCommand = null;

        foreach (string raw in blockLines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int sep = line.IndexOfAny([' ', '\t', '=']);
            if (sep <= 0) continue;
            string key = line[..sep].Trim();
            string val = line[(sep + 1)..].TrimStart(' ', '\t', '=').Trim();
            if (string.Equals(key, "HostName", StringComparison.OrdinalIgnoreCase)) hostName = val;
            else if (string.Equals(key, "User", StringComparison.OrdinalIgnoreCase)) user = val;
            else if (string.Equals(key, "Port", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out int p)) port = p;
            else if (string.Equals(key, "IdentityFile", StringComparison.OrdinalIgnoreCase)) identityFile = val.Trim('"');
            else if (string.Equals(key, "ProxyCommand", StringComparison.OrdinalIgnoreCase)) proxyCommand = val;
        }

        bool useTokens = proxyCommand?.Contains("%h", StringComparison.Ordinal) == true
            || proxyCommand?.Contains("%p", StringComparison.Ordinal) == true;
        string? proxyExe = ExtractExecutable(proxyCommand);
        int? timeout = ExtractFlagInt(proxyCommand, "--connect-timeout");
        port ??= ExtractFlagInt(proxyCommand, "-p") ?? ExtractFlagInt(proxyCommand, "--port") ?? 22;

        return new SshHostEntryProperties
        {
            ConfigPath = explicitPath,
            HostAlias = alias,
            HostName = hostName,
            User = user,
            Port = port,
            IdentityFile = identityFile,
            UseOpenSshTokens = useTokens,
            ProxyExecutable = proxyExe,
            ConnectTimeoutSeconds = timeout,
            Exist = true,
        };
    }

    private static string? ExtractExecutable(string? proxyCommand)
    {
        if (string.IsNullOrWhiteSpace(proxyCommand)) return null;
        string trimmed = proxyCommand.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            return endQuote > 1 ? trimmed[1..endQuote] : null;
        }

        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    private static int? ExtractFlagInt(string? proxyCommand, string flag)
    {
        if (string.IsNullOrWhiteSpace(proxyCommand)) return null;
        string[] parts = proxyCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (string.Equals(parts[i], flag, StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[i + 1], out int val))
            {
                return val;
            }
        }

        return null;
    }

    private static List<string> ComputeDiff(SshHostEntryProperties actual, SshHostEntryProperties desired)
    {
        bool wantExist = desired.Exist ?? true;
        bool hasExist = actual.Exist ?? false;

        if (!wantExist) return hasExist ? ["_exist"] : [];
        if (!hasExist) return ["_exist"];

        List<string> diff = [];
        if (!string.Equals(actual.HostName, desired.HostName?.Trim(), StringComparison.OrdinalIgnoreCase)) diff.Add("hostName");
        if (desired.User is not null && !string.Equals(actual.User ?? string.Empty, desired.User.Trim(), StringComparison.Ordinal)) diff.Add("user");
        if (desired.Port.HasValue && actual.Port != desired.Port) diff.Add("port");
        if (desired.IdentityFile is not null && !string.Equals(actual.IdentityFile ?? string.Empty, desired.IdentityFile.Trim().Trim('"'), StringComparison.Ordinal)) diff.Add("identityFile");
        if (desired.UseOpenSshTokens.HasValue && actual.UseOpenSshTokens != desired.UseOpenSshTokens) diff.Add("useOpenSshTokens");
        if (desired.ProxyExecutable is not null && !string.Equals(actual.ProxyExecutable, desired.ProxyExecutable.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase)) diff.Add("proxyExecutable");
        if (desired.ConnectTimeoutSeconds.HasValue && actual.ConnectTimeoutSeconds != desired.ConnectTimeoutSeconds) diff.Add("connectTimeoutSeconds");
        return diff;
    }

    private static string UpsertManagedBlock(string existingContent, string alias, string snippet)
    {
        string cleaned = RemoveManagedBlock(existingContent, alias).TrimEnd();
        string block = $"{BeginPrefix}{alias}{Environment.NewLine}{snippet.TrimEnd()}{Environment.NewLine}{EndPrefix}{alias}";
        return string.IsNullOrEmpty(cleaned)
            ? block + Environment.NewLine
            : cleaned + Environment.NewLine + Environment.NewLine + block + Environment.NewLine;
    }

    private static string RemoveManagedBlock(string existingContent, string alias)
    {
        if (string.IsNullOrWhiteSpace(existingContent)) return string.Empty;
        string begin = $"{BeginPrefix}{alias}";
        string end = $"{EndPrefix}{alias}";
        string[] lines = existingContent.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<string> kept = [];
        bool skipping = false;
        foreach (string line in lines)
        {
            string t = line.Trim();
            if (!skipping && string.Equals(t, begin, StringComparison.OrdinalIgnoreCase))
            {
                skipping = true;
                continue;
            }

            if (skipping)
            {
                if (string.Equals(t, end, StringComparison.OrdinalIgnoreCase)) skipping = false;
                continue;
            }

            kept.Add(line);
        }

        string joined = string.Join(Environment.NewLine, kept).Trim();
        return string.IsNullOrEmpty(joined) ? string.Empty : joined + Environment.NewLine;
    }
}
