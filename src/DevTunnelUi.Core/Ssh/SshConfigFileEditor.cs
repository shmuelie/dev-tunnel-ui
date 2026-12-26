using System.Text;
using DevTunnelUi.Core.Settings;

namespace DevTunnelUi.Core.Ssh;

public sealed record SshConfigEntry(
    string HostAlias,
    string HostName,
    string? User,
    ushort Port,
    string? IdentityFile,
    string ProxyCommand,
    bool IsManaged,
    bool UsesOpenSshTokens,
    string RawBlock);

public interface ISshConfigFileEditor
{
    string DefaultConfigPath { get; }
    IReadOnlyList<SshConfigEntry> ParseDtsshEntries(string content);
    Task<IReadOnlyList<SshConfigEntry>> ReadEntriesAsync(
        string? configPath = null,
        CancellationToken cancellationToken = default);
    string UpsertManagedBlock(string existingContent, string hostAlias, string snippet);
    string RemoveManagedBlock(string existingContent, string hostAlias);
    Task<string> SaveManagedEntryAsync(
        string hostAlias,
        string snippet,
        string? configPath = null,
        string? previousHostAlias = null,
        CancellationToken cancellationToken = default);
    Task<string> RemoveManagedEntryAsync(
        string hostAlias,
        string? configPath = null,
        CancellationToken cancellationToken = default);
}

public sealed class SshConfigFileEditor : ISshConfigFileEditor
{
    private const string BeginPrefix = "# BEGIN DevTunnel UI:";
    private const string EndPrefix = "# END DevTunnel UI:";

    public string DefaultConfigPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".ssh",
            "config");

    public IReadOnlyList<SshConfigEntry> ParseDtsshEntries(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        string[] lines = content
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n');

        List<SshConfigEntry> results = [];
        int index = 0;

        while (index < lines.Length)
        {
            string trimmed = lines[index].Trim();

            if (trimmed.StartsWith(BeginPrefix, StringComparison.Ordinal))
            {
                string markerAlias = trimmed[BeginPrefix.Length..].Trim();
                string expectedEnd = $"{EndPrefix} {markerAlias}";
                int endIdx = index + 1;
                List<string> blockLines = [];
                while (endIdx < lines.Length)
                {
                    if (string.Equals(lines[endIdx].Trim(), expectedEnd, StringComparison.Ordinal))
                    {
                        break;
                    }

                    blockLines.Add(lines[endIdx]);
                    endIdx++;
                }

                if (endIdx < lines.Length)
                {
                    SshConfigEntry? parsed = TryParseHostBlock(blockLines, isManaged: true, fallbackAlias: markerAlias);
                    if (parsed is not null)
                    {
                        results.Add(parsed);
                    }

                    index = endIdx + 1;
                    continue;
                }
            }

            if (TryParseDirective(trimmed, out string key, out string value)
                && string.Equals(key, "Host", StringComparison.OrdinalIgnoreCase))
            {
                List<string> blockLines = [lines[index]];
                int nextIdx = index + 1;
                while (nextIdx < lines.Length)
                {
                    string nextTrimmed = lines[nextIdx].Trim();
                    if (nextTrimmed.StartsWith(BeginPrefix, StringComparison.Ordinal))
                    {
                        break;
                    }

                    if (TryParseDirective(nextTrimmed, out string nextKey, out _)
                        && (string.Equals(nextKey, "Host", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(nextKey, "Match", StringComparison.OrdinalIgnoreCase)))
                    {
                        break;
                    }

                    blockLines.Add(lines[nextIdx]);
                    nextIdx++;
                }

                SshConfigEntry? parsed = TryParseHostBlock(blockLines, isManaged: false, fallbackAlias: value);
                if (parsed is not null && IsDtsshProxyCommand(parsed.ProxyCommand))
                {
                    results.Add(parsed);
                }

                index = nextIdx;
                continue;
            }

            index++;
        }

        return results;
    }

    public async Task<IReadOnlyList<SshConfigEntry>> ReadEntriesAsync(
        string? configPath = null,
        CancellationToken cancellationToken = default)
    {
        string targetPath = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigPath : configPath;
        if (!File.Exists(targetPath))
        {
            return [];
        }

        string existing = await File.ReadAllTextAsync(targetPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return ParseDtsshEntries(existing);
    }

    public string UpsertManagedBlock(string existingContent, string hostAlias, string snippet)
    {
        string alias = DtsshService.ValidateHostAlias(hostAlias);
        ArgumentException.ThrowIfNullOrWhiteSpace(snippet);

        string newline = existingContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string beginMarker = $"{BeginPrefix} {alias}";
        string endMarker = $"{EndPrefix} {alias}";

        string normalizedSnippet = snippet
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .TrimEnd('\n')
            .Replace("\n", newline, StringComparison.Ordinal);

        string managedBlock = $"{beginMarker}{newline}{normalizedSnippet}{newline}{endMarker}";

        if (string.IsNullOrWhiteSpace(existingContent))
        {
            return managedBlock + newline;
        }

        string[] lines = existingContent
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n');

        int startIdx = -1;
        int endIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (startIdx < 0 && string.Equals(lines[i].Trim(), beginMarker, StringComparison.Ordinal))
            {
                startIdx = i;
            }
            else if (startIdx >= 0 && string.Equals(lines[i].Trim(), endMarker, StringComparison.Ordinal))
            {
                endIdx = i;
                break;
            }
        }

        if (startIdx >= 0 && endIdx >= startIdx)
        {
            List<string> updated = new(lines.Length);
            for (int i = 0; i < startIdx; i++)
            {
                updated.Add(lines[i]);
            }

            updated.Add(beginMarker);
            updated.AddRange(normalizedSnippet.Split(newline));
            updated.Add(endMarker);

            for (int i = endIdx + 1; i < lines.Length; i++)
            {
                updated.Add(lines[i]);
            }

            string joined = string.Join(newline, updated).TrimEnd('\r', '\n');
            return joined + newline;
        }

        string trimmedExisting = existingContent.TrimEnd('\r', '\n');
        return $"{trimmedExisting}{newline}{newline}{managedBlock}{newline}";
    }

    public string RemoveManagedBlock(string existingContent, string hostAlias)
    {
        string alias = DtsshService.ValidateHostAlias(hostAlias);
        if (string.IsNullOrWhiteSpace(existingContent))
        {
            return string.Empty;
        }

        string newline = existingContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string beginMarker = $"{BeginPrefix} {alias}";
        string endMarker = $"{EndPrefix} {alias}";

        string[] lines = existingContent
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n');

        int startIdx = -1;
        int endIdx = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (startIdx < 0 && string.Equals(lines[i].Trim(), beginMarker, StringComparison.Ordinal))
            {
                startIdx = i;
            }
            else if (startIdx >= 0 && string.Equals(lines[i].Trim(), endMarker, StringComparison.Ordinal))
            {
                endIdx = i;
                break;
            }
        }

        if (startIdx < 0 || endIdx < startIdx)
        {
            return existingContent;
        }

        // Trim one adjacent blank separator line so repeated add/remove cycles stay tidy.
        if (startIdx > 0 && string.IsNullOrWhiteSpace(lines[startIdx - 1]))
        {
            startIdx--;
        }
        else if (endIdx + 1 < lines.Length && string.IsNullOrWhiteSpace(lines[endIdx + 1]))
        {
            endIdx++;
        }

        List<string> remaining = new(lines.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            if (i < startIdx || i > endIdx)
            {
                remaining.Add(lines[i]);
            }
        }

        string joined = string.Join(newline, remaining).Trim('\r', '\n');
        return string.IsNullOrWhiteSpace(joined) ? string.Empty : joined + newline;
    }

    public async Task<string> SaveManagedEntryAsync(
        string hostAlias,
        string snippet,
        string? configPath = null,
        string? previousHostAlias = null,
        CancellationToken cancellationToken = default)
    {
        string targetPath = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigPath : configPath;
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string existing = File.Exists(targetPath)
            ? await File.ReadAllTextAsync(targetPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false)
            : string.Empty;

        if (!string.IsNullOrWhiteSpace(previousHostAlias)
            && !string.Equals(previousHostAlias.Trim(), hostAlias.Trim(), StringComparison.Ordinal))
        {
            existing = RemoveManagedBlock(existing, previousHostAlias);
        }

        string nextContent = UpsertManagedBlock(existing, hostAlias, snippet);
        await WriteAtomicallyAsync(targetPath, nextContent, cancellationToken).ConfigureAwait(false);
        return targetPath;
    }

    public async Task<string> RemoveManagedEntryAsync(
        string hostAlias,
        string? configPath = null,
        CancellationToken cancellationToken = default)
    {
        string targetPath = string.IsNullOrWhiteSpace(configPath) ? DefaultConfigPath : configPath;
        if (!File.Exists(targetPath))
        {
            return targetPath;
        }

        string existing = await File.ReadAllTextAsync(targetPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        string nextContent = RemoveManagedBlock(existing, hostAlias);
        await WriteAtomicallyAsync(targetPath, nextContent, cancellationToken).ConfigureAwait(false);
        return targetPath;
    }

    private static Task WriteAtomicallyAsync(string targetPath, string content, CancellationToken cancellationToken) =>
        SecureFileIO.WriteAllTextAtomicAsync(
            targetPath,
            content,
            restrictPermissions: true,
            restrictNewDirectoryPermissions: true,
            cancellationToken: cancellationToken);

    private static SshConfigEntry? TryParseHostBlock(
        IReadOnlyList<string> blockLines,
        bool isManaged,
        string fallbackAlias)
    {
        string? hostAlias = null;
        string? hostName = null;
        string? user = null;
        ushort? port = null;
        string? identityFile = null;
        string? proxyCommand = null;

        foreach (string line in blockLines)
        {
            if (!TryParseDirective(line.Trim(), out string key, out string value))
            {
                continue;
            }

            if (string.Equals(key, "Host", StringComparison.OrdinalIgnoreCase))
            {
                hostAlias ??= value;
            }
            else if (string.Equals(key, "HostName", StringComparison.OrdinalIgnoreCase))
            {
                hostName ??= value;
            }
            else if (string.Equals(key, "User", StringComparison.OrdinalIgnoreCase))
            {
                user ??= value;
            }
            else if (string.Equals(key, "Port", StringComparison.OrdinalIgnoreCase) && ushort.TryParse(value, out ushort parsedPort) && parsedPort > 0)
            {
                port ??= parsedPort;
            }
            else if (string.Equals(key, "IdentityFile", StringComparison.OrdinalIgnoreCase))
            {
                identityFile ??= value.Trim('"');
            }
            else if (string.Equals(key, "ProxyCommand", StringComparison.OrdinalIgnoreCase))
            {
                proxyCommand ??= value;
            }
        }

        string effectiveAlias = !string.IsNullOrWhiteSpace(hostAlias) ? hostAlias : fallbackAlias;
        if (string.IsNullOrWhiteSpace(effectiveAlias))
        {
            return null;
        }

        string effectiveProxy = proxyCommand ?? string.Empty;
        ushort effectivePort = port ?? TryExtractPortFromProxyCommand(effectiveProxy) ?? 22;
        bool usesTokens = effectiveProxy.Contains("%h", StringComparison.Ordinal)
            || effectiveProxy.Contains("%p", StringComparison.Ordinal);

        string rawBlock = string.Join(Environment.NewLine, blockLines).TrimEnd();
        return new SshConfigEntry(
            effectiveAlias,
            hostName ?? effectiveAlias,
            user,
            effectivePort,
            identityFile,
            effectiveProxy,
            isManaged,
            usesTokens,
            rawBlock);
    }

    private static bool TryParseDirective(string trimmedLine, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedLine) || trimmedLine.StartsWith('#'))
        {
            return false;
        }

        int sepIdx = -1;
        for (int i = 0; i < trimmedLine.Length; i++)
        {
            if (char.IsWhiteSpace(trimmedLine[i]) || trimmedLine[i] == '=')
            {
                sepIdx = i;
                break;
            }
        }

        if (sepIdx <= 0)
        {
            return false;
        }

        key = trimmedLine[..sepIdx].Trim();
        value = trimmedLine[(sepIdx + 1)..].TrimStart(' ', '\t', '=').Trim();
        return key.Length > 0 && value.Length > 0;
    }

    private static bool IsDtsshProxyCommand(string proxyCommand)
    {
        if (string.IsNullOrWhiteSpace(proxyCommand))
        {
            return false;
        }

        return proxyCommand.Contains("dtssh", StringComparison.OrdinalIgnoreCase)
            || proxyCommand.Contains("devtunnelui-ssh", StringComparison.OrdinalIgnoreCase)
            || proxyCommand.Contains("DevTunnelUi.Proxy", StringComparison.OrdinalIgnoreCase)
            || proxyCommand.Contains("devtunnel-ui ssh-proxy", StringComparison.OrdinalIgnoreCase);
    }

    private static ushort? TryExtractPortFromProxyCommand(string proxyCommand)
    {
        if (string.IsNullOrWhiteSpace(proxyCommand))
        {
            return null;
        }

        string[] parts = proxyCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if ((string.Equals(parts[i], "-p", StringComparison.Ordinal)
                 || string.Equals(parts[i], "--port", StringComparison.Ordinal))
                && ushort.TryParse(parts[i + 1], out ushort p)
                && p > 0)
            {
                return p;
            }
        }

        return null;
    }
}
