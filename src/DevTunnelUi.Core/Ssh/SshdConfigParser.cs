using System.Text;

namespace DevTunnelUi.Core.Ssh;

public sealed record SshdConfigInfo(
    string ConfigPath,
    bool ConfigExists,
    bool ConfigReadable,
    ushort EffectivePort,
    bool? PubkeyAuthentication,
    bool? PasswordAuthentication,
    bool HasAdminAuthorizedKeysMatch,
    string? ReadError = null,
    IReadOnlyList<string>? HostKeyPaths = null);

public static class SshdConfigParser
{
    public const ushort DefaultPort = 22;

    public static SshdConfigInfo Parse(string content, string configPath)
    {
        ArgumentNullException.ThrowIfNull(content);

        ushort? port = null;
        bool? pubkeyAuth = null;
        bool? passwordAuth = null;
        bool inMatchBlock = false;
        bool inAdminMatch = false;
        bool hasAdminAuthorizedKeysMatch = false;
        List<string> hostKeyPaths = [];

        foreach (string rawLine in content.Split(["\r\n", "\n"], StringSplitOptions.None))
        {
            string line = StripComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (!TrySplitDirective(line, out string key, out string value))
            {
                continue;
            }

            if (string.Equals(key, "Match", StringComparison.OrdinalIgnoreCase))
            {
                inMatchBlock = !string.Equals(value, "all", StringComparison.OrdinalIgnoreCase);
                inAdminMatch = value.Contains("Group", StringComparison.OrdinalIgnoreCase)
                    && value.Contains("administrators", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (inAdminMatch
                && string.Equals(key, "AuthorizedKeysFile", StringComparison.OrdinalIgnoreCase)
                && value.Contains("administrators_authorized_keys", StringComparison.OrdinalIgnoreCase))
            {
                hasAdminAuthorizedKeysMatch = true;
                continue;
            }

            if (inMatchBlock)
            {
                continue;
            }

            if (string.Equals(key, "Port", StringComparison.OrdinalIgnoreCase)
                && port is null
                && ushort.TryParse(value.Trim('"'), out ushort parsedPort)
                && parsedPort > 0)
            {
                port = parsedPort;
            }
            else if (string.Equals(key, "PubkeyAuthentication", StringComparison.OrdinalIgnoreCase)
                     && pubkeyAuth is null
                     && TryParseYesNo(value, out bool parsedPubkey))
            {
                pubkeyAuth = parsedPubkey;
            }
            else if (string.Equals(key, "PasswordAuthentication", StringComparison.OrdinalIgnoreCase)
                     && passwordAuth is null
                     && TryParseYesNo(value, out bool parsedPassword))
            {
                passwordAuth = parsedPassword;
            }
            else if (string.Equals(key, "HostKey", StringComparison.OrdinalIgnoreCase))
            {
                string cleanedPath = value.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(cleanedPath)
                    && !hostKeyPaths.Contains(cleanedPath, StringComparer.OrdinalIgnoreCase))
                {
                    hostKeyPaths.Add(cleanedPath);
                }
            }
        }

        return new SshdConfigInfo(
            ConfigPath: configPath,
            ConfigExists: true,
            ConfigReadable: true,
            EffectivePort: port ?? DefaultPort,
            PubkeyAuthentication: pubkeyAuth,
            PasswordAuthentication: passwordAuth,
            HasAdminAuthorizedKeysMatch: hasAdminAuthorizedKeysMatch,
            HostKeyPaths: hostKeyPaths);
    }

    private static string StripComment(string line)
    {
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '#' && !inQuotes)
            {
                return line[..i];
            }
        }

        return line;
    }

    private static bool TrySplitDirective(string line, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        int sep = -1;
        for (int i = 0; i < line.Length; i++)
        {
            if (char.IsWhiteSpace(line[i]) || line[i] == '=')
            {
                sep = i;
                break;
            }
        }

        if (sep <= 0)
        {
            return false;
        }

        key = line[..sep].Trim();
        value = line[(sep + 1)..].TrimStart(' ', '\t', '=').Trim();
        return key.Length > 0 && value.Length > 0;
    }

    private static bool TryParseYesNo(string value, out bool result)
    {
        string cleaned = value.Trim().Trim('"');
        if (string.Equals(cleaned, "yes", StringComparison.OrdinalIgnoreCase)
            || string.Equals(cleaned, "true", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }

        if (string.Equals(cleaned, "no", StringComparison.OrdinalIgnoreCase)
            || string.Equals(cleaned, "false", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        result = false;
        return false;
    }
}

public static class OpenSshPublicKeyValidator
{
    private static readonly HashSet<string> SupportedKeyTypes = new(StringComparer.Ordinal)
    {
        "ssh-ed25519",
        "ssh-rsa",
        "ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp521",
        "sk-ssh-ed25519@openssh.com",
        "sk-ecdsa-sha2-nistp256@openssh.com",
    };

    public static bool TryValidate(string? rawKey, out string normalizedKey, out string? error)
    {
        normalizedKey = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawKey))
        {
            error = "Paste an OpenSSH public key (for example starting with 'ssh-ed25519' or 'ssh-rsa').";
            return false;
        }

        string trimmed = rawKey.Trim();
        foreach (char ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                error = "Public key must be a single line without line breaks or control characters.";
                return false;
            }
        }

        string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            error = "Public key must include a key type and Base64 key data (e.g., 'ssh-ed25519 AAAA... comment').";
            return false;
        }

        string keyType = parts[0];
        if (!SupportedKeyTypes.Contains(keyType))
        {
            error = $"Unsupported OpenSSH public key type '{keyType}'.";
            return false;
        }

        string keyBlob = parts[1];
        if (keyBlob.Length < 16)
        {
            error = "Public key data is unexpectedly short.";
            return false;
        }

        try
        {
            byte[] decoded = Convert.FromBase64String(keyBlob);
            if (decoded.Length < 16)
            {
                error = "Public key Base64 payload is too short to be valid.";
                return false;
            }
        }
        catch (FormatException)
        {
            error = "Public key data is not valid Base64.";
            return false;
        }

        string comment = parts.Length > 2 ? " " + string.Join(' ', parts.Skip(2)) : string.Empty;
        normalizedKey = $"{keyType} {keyBlob}{comment}";
        return true;
    }
}

public static class LocalSshSetupCommandBuilder
{
    public const string OpenSshServerCapabilityName = "OpenSSH.Server~~~~0.0.1.0";

    public static string BuildInstallOpenSshServerCommand() =>
        $"Add-WindowsCapability -Online -Name {OpenSshServerCapabilityName}";

    public static string BuildEnableAndStartSshdCommand() =>
        "Set-Service -Name sshd -StartupType Automatic; Start-Service -Name sshd";

    public static string BuildHardenAdminAuthorizedKeysAclCommand() =>
        "$p = Join-Path $env:ProgramData 'ssh\\administrators_authorized_keys'; "
        + "New-Item -ItemType Directory -Path (Split-Path $p -Parent) -Force | Out-Null; "
        + "if (-not (Test-Path -LiteralPath $p)) { New-Item -ItemType File -Path $p -Force | Out-Null }; "
        + "icacls.exe $p /inheritance:r /grant \"Administrators:F\" /grant \"SYSTEM:F\"";

    public static string BuildAppendAdminAuthorizedKeyCommand(string publicKey)
    {
        if (!OpenSshPublicKeyValidator.TryValidate(publicKey, out string normalized, out string? error))
        {
            throw new ArgumentException(error ?? "Invalid OpenSSH public key.", nameof(publicKey));
        }

        // Encode as UTF-8 Base64 so no shell metacharacters from comments can ever be interpreted.
        string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalized));
        return "$p = Join-Path $env:ProgramData 'ssh\\administrators_authorized_keys'; "
            + "New-Item -ItemType Directory -Path (Split-Path $p -Parent) -Force | Out-Null; "
            + $"$k = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{b64}')); "
            + "$existing = if (Test-Path -LiteralPath $p) { @(Get-Content -LiteralPath $p) } else { @() }; "
            + "if ($existing -notcontains $k) { Add-Content -LiteralPath $p -Value $k -Encoding utf8 }; "
            + "icacls.exe $p /inheritance:r /grant \"Administrators:F\" /grant \"SYSTEM:F\"";
    }
}
