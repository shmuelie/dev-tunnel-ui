using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using DevTunnelUi.Core.Settings;

namespace DevTunnelUi.Core.Auth;

public enum TokenPersistenceMode
{
    ProtectedOsStore,
    InMemoryOnly,
    PlaintextFileOptIn,
}

public interface ITokenSecretStore
{
    TokenPersistenceMode PersistenceMode { get; }
    string? StatusNotice { get; }

    byte[]? TryRead(string filePath, bool allowPlaintextFallback = false);
    void Write(string filePath, byte[] plaintext, bool allowPlaintextFallback = false);
    void Delete(string filePath);
}

internal interface IOsKeyringBackend
{
    bool IsAvailable { get; }
    byte[]? TryRead(string key);
    bool TryWrite(string key, byte[] plaintext);
    void Delete(string key);
}

/// <summary>
/// Cross-platform token secret store:
/// - Windows: DPAPI (<see cref="ProtectedData"/>) encrypted file at <c>filePath</c>.
/// - macOS: macOS Keychain via <c>/usr/bin/security -i</c> (secrets passed on stdin, never argv).
/// - Linux: Secret Service via <c>secret-tool</c> when a D-Bus session bus is present.
/// - Unavailable OS keyring (e.g., headless Linux/containers/WSL): fail-closed in-memory session
///   storage by default, with explicit opt-in to a <c>0600</c>-permissioned file when
///   <c>allowPlaintextFallback</c> is enabled.
/// </summary>
public sealed class PlatformTokenSecretStore : ITokenSecretStore
{
    public const string InMemoryFallbackNotice =
        "OS keyring unavailable; tokens are kept in memory for this session only. Enable AllowPlaintextTokenCache (or --allow-plaintext-token-cache) to persist tokens in a 0600 file.";

    private readonly OSPlatform platform;
    private readonly IOsKeyringBackend? keyringBackend;
    private readonly ConcurrentDictionary<string, byte[]> inMemoryStore = new(StringComparer.Ordinal);

    public static PlatformTokenSecretStore Shared { get; } = new();

    public PlatformTokenSecretStore()
        : this(HeadlessEnvironmentDetector.GetCurrentPlatform(), CreateDefaultKeyringBackend())
    {
    }

    internal PlatformTokenSecretStore(OSPlatform platform, IOsKeyringBackend? keyringBackend)
    {
        this.platform = platform;
        this.keyringBackend = keyringBackend;

        if (platform == OSPlatform.Windows || keyringBackend is { IsAvailable: true })
        {
            PersistenceMode = TokenPersistenceMode.ProtectedOsStore;
        }
        else
        {
            PersistenceMode = TokenPersistenceMode.InMemoryOnly;
            StatusNotice = InMemoryFallbackNotice;
        }
    }

    public TokenPersistenceMode PersistenceMode { get; private set; }
    public string? StatusNotice { get; private set; }

    public byte[]? TryRead(string filePath, bool allowPlaintextFallback = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (platform == OSPlatform.Windows && OperatingSystem.IsWindows())
        {
            return TryReadWindowsDpapi(filePath);
        }

        string key = BuildKeyringAccountKey(filePath);
        if (keyringBackend is { IsAvailable: true })
        {
            byte[]? fromKeyring = keyringBackend.TryRead(key);
            if (fromKeyring is not null)
            {
                PersistenceMode = TokenPersistenceMode.ProtectedOsStore;
                StatusNotice = null;
                return fromKeyring;
            }
        }

        if (inMemoryStore.TryGetValue(filePath, out byte[]? inMemory))
        {
            return inMemory;
        }

        if (allowPlaintextFallback && File.Exists(filePath))
        {
            try
            {
                byte[] data = File.ReadAllBytes(filePath);
                PersistenceMode = TokenPersistenceMode.PlaintextFileOptIn;
                StatusNotice = $"OS keyring unavailable; using opted-in 0600 token file at {filePath}.";
                return data;
            }
            catch
            {
                return null;
            }
        }

        if (keyringBackend is not { IsAvailable: true })
        {
            PersistenceMode = allowPlaintextFallback
                ? TokenPersistenceMode.PlaintextFileOptIn
                : TokenPersistenceMode.InMemoryOnly;
            StatusNotice = allowPlaintextFallback
                ? $"OS keyring unavailable; opted-in 0600 token file persistence enabled ({filePath})."
                : InMemoryFallbackNotice;
        }

        return null;
    }

    public void Write(string filePath, byte[] plaintext, bool allowPlaintextFallback = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(plaintext);

        if (platform == OSPlatform.Windows && OperatingSystem.IsWindows())
        {
            WriteWindowsDpapi(filePath, plaintext);
            PersistenceMode = TokenPersistenceMode.ProtectedOsStore;
            StatusNotice = null;
            return;
        }

        string key = BuildKeyringAccountKey(filePath);
        if (keyringBackend is { IsAvailable: true } && keyringBackend.TryWrite(key, plaintext))
        {
            inMemoryStore[filePath] = [.. plaintext];
            PersistenceMode = TokenPersistenceMode.ProtectedOsStore;
            StatusNotice = null;
            return;
        }

        inMemoryStore[filePath] = [.. plaintext];

        if (allowPlaintextFallback)
        {
            SecureFileIO.WriteAllBytesAtomic(
                filePath,
                plaintext,
                restrictPermissions: true,
                restrictNewDirectoryPermissions: true);
            PersistenceMode = TokenPersistenceMode.PlaintextFileOptIn;
            StatusNotice = $"OS keyring unavailable; persisted token in a 0600 file at {filePath} (explicitly enabled).";
            return;
        }

        PersistenceMode = TokenPersistenceMode.InMemoryOnly;
        StatusNotice = InMemoryFallbackNotice;
    }

    public void Delete(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        inMemoryStore.TryRemove(filePath, out _);

        if (platform != OSPlatform.Windows && keyringBackend is { IsAvailable: true })
        {
            try
            {
                keyringBackend.Delete(BuildKeyringAccountKey(filePath));
            }
            catch
            {
                // Best-effort keyring cleanup.
            }
        }

        if (File.Exists(filePath))
        {
            File.Delete(filePath);
        }
    }

    [SupportedOSPlatform("windows")]
    private static byte[]? TryReadWindowsDpapi(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        try
        {
            byte[] encrypted = File.ReadAllBytes(filePath);
            return ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
        }
        catch
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void WriteWindowsDpapi(string filePath, byte[] plaintext)
    {
        byte[] encrypted = ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser);
        SecureFileIO.WriteAllBytesAtomic(filePath, encrypted, restrictPermissions: false);
    }

    private static string BuildKeyringAccountKey(string filePath) =>
        Path.GetFileName(filePath);

    private static IOsKeyringBackend? CreateDefaultKeyringBackend()
    {
        if (OperatingSystem.IsMacOS())
        {
            return new MacOsKeychainBackend();
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxSecretToolBackend();
        }

        return null;
    }
}

internal sealed class MacOsKeychainBackend : IOsKeyringBackend
{
    private const string ServiceName = "DevTunnelUi";
    private const string SecurityPath = "/usr/bin/security";

    public bool IsAvailable => OperatingSystem.IsMacOS() && File.Exists(SecurityPath);

    public byte[]? TryRead(string key)
    {
        if (!IsAvailable)
        {
            return null;
        }

        try
        {
            ProcessStartInfo psi = new(SecurityPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("find-generic-password");
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add(key);
            psi.ArgumentList.Add("-w");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            string output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(5000);
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            return Convert.FromBase64String(output);
        }
        catch
        {
            return null;
        }
    }

    public bool TryWrite(string key, byte[] plaintext)
    {
        if (!IsAvailable)
        {
            return false;
        }

        try
        {
            // Pass the secret over stdin via `security -i` so it never appears in process arguments.
            string b64 = Convert.ToBase64String(plaintext);
            string safeKey = key.Replace("\"", string.Empty, StringComparison.Ordinal);

            ProcessStartInfo psi = new(SecurityPath)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("-i");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            proc.StandardInput.WriteLine($"add-generic-password -U -s \"{ServiceName}\" -a \"{safeKey}\" -w \"{b64}\"");
            proc.StandardInput.Close();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public void Delete(string key)
    {
        if (!IsAvailable)
        {
            return;
        }

        try
        {
            ProcessStartInfo psi = new(SecurityPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("delete-generic-password");
            psi.ArgumentList.Add("-s");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("-a");
            psi.ArgumentList.Add(key);

            using Process? proc = Process.Start(psi);
            proc?.WaitForExit(5000);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}

internal sealed class LinuxSecretToolBackend : IOsKeyringBackend
{
    private const string ServiceName = "devtunnel-ui";
    private readonly string? secretToolPath;

    public LinuxSecretToolBackend()
    {
        secretToolPath = FindExecutableOnPath("secret-tool");
    }

    public bool IsAvailable =>
        OperatingSystem.IsLinux()
        && !string.IsNullOrWhiteSpace(secretToolPath)
        && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"));

    public byte[]? TryRead(string key)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(secretToolPath))
        {
            return null;
        }

        try
        {
            ProcessStartInfo psi = new(secretToolPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("lookup");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("account");
            psi.ArgumentList.Add(key);

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            string output = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(5000);
            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
            {
                return null;
            }

            return Convert.FromBase64String(output);
        }
        catch
        {
            return null;
        }
    }

    public bool TryWrite(string key, byte[] plaintext)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(secretToolPath))
        {
            return false;
        }

        try
        {
            ProcessStartInfo psi = new(secretToolPath)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("store");
            psi.ArgumentList.Add("--label=DevTunnel UI Token");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("account");
            psi.ArgumentList.Add(key);

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            proc.StandardInput.Write(Convert.ToBase64String(plaintext));
            proc.StandardInput.Close();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public void Delete(string key)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(secretToolPath))
        {
            return;
        }

        try
        {
            ProcessStartInfo psi = new(secretToolPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("clear");
            psi.ArgumentList.Add("service");
            psi.ArgumentList.Add(ServiceName);
            psi.ArgumentList.Add("account");
            psi.ArgumentList.Add(key);

            using Process? proc = Process.Start(psi);
            proc?.WaitForExit(5000);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static string? FindExecutableOnPath(string name)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string dir = rawDir.Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            try
            {
                string candidate = Path.Combine(dir, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                continue;
            }
        }

        return null;
    }
}
