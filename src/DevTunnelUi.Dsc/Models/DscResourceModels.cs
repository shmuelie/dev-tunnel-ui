using System.Text.Json.Serialization;
using Shmuelie.Dsc.Json;

namespace DevTunnelUi.Dsc.Models;

[DscResourceSchema(Title = "DevTunnelUiSettings")]
public sealed partial record DevTunnelUiSettingsProperties
{
    /// <summary>Optional path to settings.json; defaults to %LOCALAPPDATA%\DevTunnelUi\settings.json.</summary>
    [JsonPropertyName("configPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigPath { get; init; }

    /// <summary>Target Dev Tunnels service environment: production, staging, or development.</summary>
    [JsonPropertyName("environment")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Environment { get; init; }

    /// <summary>Application theme: system, light, or dark.</summary>
    [JsonPropertyName("theme")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Theme { get; init; }

    /// <summary>Share DPAPI token cache with devtunnel.exe CLI.</summary>
    [JsonPropertyName("shareCliTokenCache")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ShareCliTokenCache { get; init; }

    /// <summary>Launch DevTunnel UI when signing in to Windows.</summary>
    [JsonPropertyName("startWithWindows")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StartWithWindows { get; init; }

    /// <summary>Start minimized to the Windows system tray.</summary>
    [JsonPropertyName("startMinimizedToTray")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StartMinimizedToTray { get; init; }

    /// <summary>Hide to the system tray when closing the main window.</summary>
    [JsonPropertyName("minimizeToTrayOnClose")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? MinimizeToTrayOnClose { get; init; }

    /// <summary>Show Windows toast notifications for tunnel lifecycle events.</summary>
    [JsonPropertyName("enableToastNotifications")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? EnableToastNotifications { get; init; }

    /// <summary>Automatically reconnect hosted and client tunnel sessions after network drops.</summary>
    [JsonPropertyName("autoReconnect")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoReconnect { get; init; }

    /// <summary>Default port protocol: auto, http, https, or ssh.</summary>
    [JsonPropertyName("defaultPortProtocol")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DefaultPortProtocol { get; init; }

    /// <summary>Optional custom dtssh executable path override (empty string clears override).</summary>
    [JsonPropertyName("dtsshExecutablePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DtsshExecutablePath { get; init; }

    /// <summary>Optional dtssh --connect-timeout value in seconds (1-86400).</summary>
    [JsonPropertyName("dtsshConnectTimeoutSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DtsshConnectTimeoutSeconds { get; init; }

    /// <summary>Local SSH hosting mode: userMode or systemService.</summary>
    [JsonPropertyName("machineSshHostMode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MachineSshHostMode { get; init; }

    /// <summary>Loopback port for elevation-free user-mode sshd (1024-65535).</summary>
    [JsonPropertyName("userModeSshPort")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? UserModeSshPort { get; init; }

    /// <summary>Optional custom sshd.exe path for user-mode SSH hosting.</summary>
    [JsonPropertyName("userModeSshdExecutablePath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UserModeSshdExecutablePath { get; init; }

    /// <summary>Optional Dev Tunnel ID associated with this machine's SSH host setup.</summary>
    [JsonPropertyName("machineSshTunnelId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MachineSshTunnelId { get; init; }

    /// <summary>Optional Dev Tunnel cluster ID associated with this machine's SSH host setup.</summary>
    [JsonPropertyName("machineSshClusterId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MachineSshClusterId { get; init; }
}

[DscResourceSchema(Title = "DevTunnelUiPinnedTunnel")]
public sealed partial record PinnedTunnelProperties
{
    /// <summary>Optional path to settings.json; defaults to %LOCALAPPDATA%\DevTunnelUi\settings.json.</summary>
    [JsonPropertyName("configPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigPath { get; init; }

    /// <summary>Dev Tunnel ID to pin or remove.</summary>
    [JsonPropertyName("tunnelId")]
    [DscSchemaProperty(MinLength = 1)]
    public required string TunnelId { get; init; }

    /// <summary>Dev Tunnel cluster ID (for example, usw2 or eus).</summary>
    [JsonPropertyName("clusterId")]
    [DscSchemaProperty(MinLength = 1)]
    public required string ClusterId { get; init; }

    /// <summary>Optional friendly display name shown in tray and settings.</summary>
    [JsonPropertyName("displayName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DisplayName { get; init; }

    /// <summary>Optional default forwarded port numbers.</summary>
    [JsonPropertyName("defaultPorts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int[]? DefaultPorts { get; init; }

    /// <summary>Automatically start hosting this tunnel when DevTunnel UI launches.</summary>
    [JsonPropertyName("autoHostOnStartup")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoHostOnStartup { get; init; }

    /// <summary>Whether the pinned tunnel entry should exist (default true).</summary>
    [JsonPropertyName("_exist")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Exist { get; init; }
}

[DscResourceSchema(Title = "DevTunnelUiSshHostEntry")]
public sealed partial record SshHostEntryProperties
{
    /// <summary>Optional path to OpenSSH config file; defaults to %USERPROFILE%\.ssh\config.</summary>
    [JsonPropertyName("configPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ConfigPath { get; init; }

    /// <summary>OpenSSH Host alias (used with 'ssh &lt;alias&gt;').</summary>
    [JsonPropertyName("hostAlias")]
    [DscSchemaProperty(MinLength = 1)]
    public required string HostAlias { get; init; }

    /// <summary>Dev Tunnel target (&lt;tunnelId&gt;.&lt;clusterId&gt; or global tunnel name).</summary>
    [JsonPropertyName("hostName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HostName { get; init; }

    /// <summary>Optional SSH login username.</summary>
    [JsonPropertyName("user")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? User { get; init; }

    /// <summary>Remote SSH port on the tunnel (default 22).</summary>
    [JsonPropertyName("port")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Port { get; init; }

    /// <summary>Optional path to SSH private key IdentityFile.</summary>
    [JsonPropertyName("identityFile")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdentityFile { get; init; }

    /// <summary>Use OpenSSH %h and %p tokens in ProxyCommand (default true).</summary>
    [JsonPropertyName("useOpenSshTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? UseOpenSshTokens { get; init; }

    /// <summary>Optional ProxyCommand executable token (defaults to devtunnelui-ssh.exe).</summary>
    [JsonPropertyName("proxyExecutable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProxyExecutable { get; init; }

    /// <summary>Optional --connect-timeout in seconds (1-86400).</summary>
    [JsonPropertyName("connectTimeoutSeconds")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ConnectTimeoutSeconds { get; init; }

    /// <summary>Whether the managed SSH Host entry should exist (default true).</summary>
    [JsonPropertyName("_exist")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Exist { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DevTunnelUiSettingsProperties))]
[JsonSerializable(typeof(PinnedTunnelProperties))]
[JsonSerializable(typeof(SshHostEntryProperties))]
internal sealed partial class DevTunnelUiDscJsonContext : JsonSerializerContext;
