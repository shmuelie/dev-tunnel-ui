using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DevTunnelUi.Core.Ssh;

public sealed record UserSshdConfigOptions(
    ushort Port,
    string HostKeyPath,
    string AuthorizedKeysPath,
    string PidFilePath);

public static class UserSshdConfigGenerator
{
    public const ushort MinUnprivilegedPort = 1024;
    public const ushort DefaultUserModePort = 2222;

    public static string GetDefaultWorkDirectory() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevTunnelUi",
            "ssh");

    public static string GetDefaultAuthorizedKeysPath() =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".ssh",
            "authorized_keys");

    public static string Generate(UserSshdConfigOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Port < MinUnprivilegedPort)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"User-mode sshd port must be between {MinUnprivilegedPort} and 65535.");
        }

        string hostKey = FormatSshdConfigPath(options.HostKeyPath, nameof(options.HostKeyPath));
        string authKeys = FormatSshdConfigPath(options.AuthorizedKeysPath, nameof(options.AuthorizedKeysPath));
        string pidFile = FormatSshdConfigPath(options.PidFilePath, nameof(options.PidFilePath));

        StringBuilder sb = new();
        sb.AppendLine("# Managed by DevTunnel UI — unprivileged loopback-only local SSH host");
        sb.Append("Port ").Append(options.Port).AppendLine();
        sb.AppendLine("ListenAddress 127.0.0.1");
        sb.Append("HostKey ").AppendLine(hostKey);
        sb.Append("AuthorizedKeysFile ").AppendLine(authKeys);
        sb.Append("PidFile ").AppendLine(pidFile);
        sb.AppendLine("PubkeyAuthentication yes");
        sb.AppendLine("PasswordAuthentication no");
        sb.AppendLine("KbdInteractiveAuthentication no");
        sb.AppendLine("PermitRootLogin no");
        sb.AppendLine("StrictModes no");
        sb.AppendLine("UseDNS no");
        sb.AppendLine("Subsystem sftp sftp-server.exe");
        return sb.ToString();
    }

    public static bool IsLoopbackPortAvailable(ushort port)
    {
        if (port < MinUnprivilegedPort)
        {
            return false;
        }

        try
        {
            using TcpListener listener = new(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public static ushort PickAvailableLoopbackPort(ushort preferredPort = DefaultUserModePort)
    {
        if (preferredPort >= MinUnprivilegedPort && IsLoopbackPortAvailable(preferredPort))
        {
            return preferredPort;
        }

        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort assigned = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return assigned;
    }

    internal static string FormatSshdConfigPath(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Path cannot be empty.", paramName);
        }

        string trimmed = path.Trim();
        foreach (char ch in trimmed)
        {
            if (char.IsControl(ch) || ch == '"')
            {
                throw new ArgumentException("Path contains disallowed characters.", paramName);
            }
        }

        string normalized = trimmed.Replace('\\', '/');
        return $"\"{normalized}\"";
    }
}
