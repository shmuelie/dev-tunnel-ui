using System.Security.Cryptography;

namespace DevTunnelUi.Core.Ssh;

public sealed record SshHostKeyFingerprint(
    string KeyType,
    string AlgorithmLabel,
    string Sha256Fingerprint,
    string SourcePath,
    string? Comment = null)
{
    public string DisplayLine => $"{AlgorithmLabel}  {Sha256Fingerprint}";
}

public static class OpenSshHostKeyFingerprintReader
{
    public static readonly string[] DefaultHostPublicKeyFileNames =
    [
        "ssh_host_ed25519_key.pub",
        "ssh_host_ecdsa_key.pub",
        "ssh_host_rsa_key.pub",
    ];

    public static bool TryParsePublicKeyLine(
        string? rawLine,
        string sourcePath,
        out SshHostKeyFingerprint? fingerprint)
    {
        fingerprint = null;
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return false;
        }

        string trimmed = rawLine.Trim();
        if (trimmed.StartsWith('#'))
        {
            return false;
        }

        string[] parts = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        string keyType = parts[0];
        if (!IsSupportedHostKeyType(keyType))
        {
            return false;
        }

        byte[] keyBlob;
        try
        {
            keyBlob = Convert.FromBase64String(parts[1]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (keyBlob.Length < 16)
        {
            return false;
        }

        byte[] digest = SHA256.HashData(keyBlob);
        string sha256 = $"SHA256:{Convert.ToBase64String(digest).TrimEnd('=')}";
        string? comment = parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : null;

        fingerprint = new SshHostKeyFingerprint(
            KeyType: keyType,
            AlgorithmLabel: MapAlgorithmLabel(keyType),
            Sha256Fingerprint: sha256,
            SourcePath: sourcePath,
            Comment: comment);
        return true;
    }

    public static IReadOnlyList<SshHostKeyFingerprint> ReadFromFiles(
        IEnumerable<string> publicKeyPaths,
        Func<string, bool>? fileExists = null,
        Func<string, string>? readAllText = null)
    {
        ArgumentNullException.ThrowIfNull(publicKeyPaths);

        Func<string, bool> exists = fileExists ?? File.Exists;
        Func<string, string> read = readAllText ?? File.ReadAllText;

        List<SshHostKeyFingerprint> results = [];
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenFingerprints = new(StringComparer.Ordinal);

        foreach (string rawPath in publicKeyPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string path = rawPath.Trim();
            if (!seenPaths.Add(path) || !exists(path))
            {
                continue;
            }

            string content;
            try
            {
                content = read(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string line in content.Split(["\r\n", "\n"], StringSplitOptions.None))
            {
                if (TryParsePublicKeyLine(line, path, out SshHostKeyFingerprint? parsed)
                    && parsed is not null
                    && seenFingerprints.Add(parsed.Sha256Fingerprint))
                {
                    results.Add(parsed);
                    break;
                }
            }
        }

        return results;
    }

    public static string FormatDisplayBlock(IReadOnlyList<SshHostKeyFingerprint> fingerprints)
    {
        if (fingerprints is null || fingerprints.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, fingerprints.Select(f => f.DisplayLine));
    }

    private static bool IsSupportedHostKeyType(string keyType) =>
        keyType is "ssh-ed25519"
            or "ssh-rsa"
            or "ecdsa-sha2-nistp256"
            or "ecdsa-sha2-nistp384"
            or "ecdsa-sha2-nistp521"
            or "sk-ssh-ed25519@openssh.com"
            or "sk-ecdsa-sha2-nistp256@openssh.com";

    private static string MapAlgorithmLabel(string keyType) => keyType switch
    {
        "ssh-ed25519" => "ED25519",
        "ssh-rsa" => "RSA",
        "ecdsa-sha2-nistp256" or "ecdsa-sha2-nistp384" or "ecdsa-sha2-nistp521" => "ECDSA",
        "sk-ssh-ed25519@openssh.com" => "ED25519-SK",
        "sk-ecdsa-sha2-nistp256@openssh.com" => "ECDSA-SK",
        _ => keyType.ToUpperInvariant(),
    };
}
