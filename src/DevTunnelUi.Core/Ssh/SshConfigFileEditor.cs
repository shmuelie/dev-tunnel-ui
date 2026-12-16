using System.Text;

namespace DevTunnelUi.Core.Ssh;

public interface ISshConfigFileEditor
{
    string DefaultConfigPath { get; }
    string UpsertManagedBlock(string existingContent, string hostAlias, string snippet);
    Task<string> SaveManagedEntryAsync(
        string hostAlias,
        string snippet,
        string? configPath = null,
        CancellationToken cancellationToken = default);
}

public sealed class SshConfigFileEditor : ISshConfigFileEditor
{
    public string DefaultConfigPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".ssh",
            "config");

    public string UpsertManagedBlock(string existingContent, string hostAlias, string snippet)
    {
        string alias = DtsshService.ValidateHostAlias(hostAlias);
        ArgumentException.ThrowIfNullOrWhiteSpace(snippet);

        string newline = existingContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string beginMarker = $"# BEGIN DevTunnel UI: {alias}";
        string endMarker = $"# END DevTunnel UI: {alias}";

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

    public async Task<string> SaveManagedEntryAsync(
        string hostAlias,
        string snippet,
        string? configPath = null,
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

        string nextContent = UpsertManagedBlock(existing, hostAlias, snippet);
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllTextAsync(tempPath, nextContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken)
            .ConfigureAwait(false);
        File.Move(tempPath, targetPath, overwrite: true);
        return targetPath;
    }
}
