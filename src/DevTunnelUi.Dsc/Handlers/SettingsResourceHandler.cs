using System.Text.Json.Nodes;
using DevTunnelUi.Dsc.Models;
using DevTunnelUi.Dsc.Storage;
using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;

namespace DevTunnelUi.Dsc.Handlers;

internal sealed class SettingsResourceHandler : DscSchemaResourceHandlerBase<DevTunnelUiSettingsProperties>
{
    public const string CanonicalResourceType = "Shmuelie.DevTunnelUi/Settings";

    private static readonly HashSet<string> AllowedEnvironments = new(StringComparer.OrdinalIgnoreCase)
    {
        "production",
        "staging",
        "development",
    };

    private static readonly HashSet<string> AllowedThemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "system",
        "light",
        "dark",
    };

    private static readonly HashSet<string> AllowedProtocols = new(StringComparer.OrdinalIgnoreCase)
    {
        "auto",
        "http",
        "https",
        "ssh",
    };

    private static readonly HashSet<string> AllowedHostModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "userMode",
        "systemService",
    };

    public SettingsResourceHandler()
        : base(DevTunnelUiDscJsonContext.Default.DevTunnelUiSettingsProperties)
    {
    }

    public override string ResourceType => CanonicalResourceType;
    public override string CommandName => "settings";
    public override string Description => "Manage DevTunnel UI scalar application settings without modifying pinned tunnels or window bounds.";
    public override IReadOnlyList<string> Tags => ["devtunnel", "settings", "windows"];

    public override DscResourceCapabilities Capabilities =>
        DscResourceCapabilities.Get
        | DscResourceCapabilities.Test
        | DscResourceCapabilities.Set
        | DscResourceCapabilities.WhatIf
        | DscResourceCapabilities.Export;

    protected override Task<DevTunnelUiSettingsProperties> GetCoreAsync(
        DevTunnelUiSettingsProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        return Task.FromResult(ReadProperties(root, includeConfigPath: !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null));
    }

    protected override Task<DscResourceTestResult<DevTunnelUiSettingsProperties>> TestCoreAsync(
        DevTunnelUiSettingsProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        DevTunnelUiSettingsProperties actual = ReadProperties(
            root,
            includeConfigPath: !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null);

        List<string> diff = ComputeDiff(actual, desired);
        return Task.FromResult(new DscResourceTestResult<DevTunnelUiSettingsProperties>(
            actual,
            diff.Count == 0,
            diff));
    }

    protected override async Task<DscResourceSetResult<DevTunnelUiSettingsProperties>> SetCoreAsync(
        DevTunnelUiSettingsProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        string? explicitConfigPath = !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null;

        JsonObject beforeRoot = SettingsFilePatcher.ReadRootObject(path);
        DevTunnelUiSettingsProperties before = ReadProperties(beforeRoot, explicitConfigPath);
        List<string> diff = ComputeDiff(before, desired);

        if (diff.Count == 0)
        {
            return new DscResourceSetResult<DevTunnelUiSettingsProperties>(before, before, []);
        }

        await context.TraceAsync(DscMessageLevel.Information, $"Updating DevTunnel UI settings at '{path}' ({string.Join(", ", diff)}).", cancellationToken)
            .ConfigureAwait(false);

        if (context.ExecutionType == DscExecutionKind.Actual)
        {
            SettingsFilePatcher.PatchAtomic(path, root => ApplyDesired(root, desired));
            JsonObject afterRoot = SettingsFilePatcher.ReadRootObject(path);
            DevTunnelUiSettingsProperties after = ReadProperties(afterRoot, explicitConfigPath);
            return new DscResourceSetResult<DevTunnelUiSettingsProperties>(before, after, diff);
        }

        // WhatIf simulation in memory.
        JsonObject simulated = (JsonObject)beforeRoot.DeepClone();
        ApplyDesired(simulated, desired);
        DevTunnelUiSettingsProperties simulatedAfter = ReadProperties(simulated, explicitConfigPath);
        return new DscResourceSetResult<DevTunnelUiSettingsProperties>(before, simulatedAfter, diff);
    }

    protected override Task<DscConfigurationDocument> ExportCoreAsync(
        DevTunnelUiSettingsProperties? filter,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string path = SettingsFilePatcher.ResolveSettingsPath(filter?.ConfigPath);
        string? explicitConfigPath = filter is not null && !SettingsFilePatcher.IsDefaultSettingsPath(filter.ConfigPath)
            ? filter.ConfigPath
            : null;
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        DevTunnelUiSettingsProperties actual = ReadProperties(root, explicitConfigPath);

        DscConfigurationResource resource = new DscConfigurationResource
        {
            Name = "DevTunnel UI Settings",
            Type = ResourceType,
        }.WithProperties(actual, DevTunnelUiDscJsonContext.Default.DevTunnelUiSettingsProperties);

        return Task.FromResult(new DscConfigurationDocument
        {
            Schema = DscConfigurationDocumentBuilder.DefaultSchemaUri,
            Resources = [resource],
        });
    }

    private static void ValidateDesired(DevTunnelUiSettingsProperties desired)
    {
        if (desired.Environment is not null && !AllowedEnvironments.Contains(desired.Environment))
        {
            throw new DscResourceInputException($"Invalid 'environment' value '{desired.Environment}'. Allowed: production, staging, development.");
        }

        if (desired.Theme is not null && !AllowedThemes.Contains(desired.Theme))
        {
            throw new DscResourceInputException($"Invalid 'theme' value '{desired.Theme}'. Allowed: system, light, dark.");
        }

        if (desired.DefaultPortProtocol is not null && !AllowedProtocols.Contains(desired.DefaultPortProtocol))
        {
            throw new DscResourceInputException($"Invalid 'defaultPortProtocol' value '{desired.DefaultPortProtocol}'. Allowed: auto, http, https, ssh.");
        }

        if (desired.DtsshConnectTimeoutSeconds is { } timeout && (timeout < 1 || timeout > 86400))
        {
            throw new DscResourceInputException("Property 'dtsshConnectTimeoutSeconds' must be between 1 and 86400.");
        }

        if (desired.MachineSshHostMode is not null && !AllowedHostModes.Contains(desired.MachineSshHostMode))
        {
            throw new DscResourceInputException($"Invalid 'machineSshHostMode' value '{desired.MachineSshHostMode}'. Allowed: userMode, systemService.");
        }

        if (desired.UserModeSshPort is { } port && (port < 1024 || port > 65535))
        {
            throw new DscResourceInputException("Property 'userModeSshPort' must be between 1024 and 65535.");
        }
    }

    private static DevTunnelUiSettingsProperties ReadProperties(JsonObject root, string? includeConfigPath) => new()
    {
        ConfigPath = includeConfigPath,
        Environment = ReadString(root, "environment") ?? "production",
        Theme = ReadString(root, "theme") ?? "system",
        ShareCliTokenCache = ReadBool(root, "shareCliTokenCache") ?? true,
        StartWithWindows = ReadBool(root, "startWithWindows") ?? false,
        StartMinimizedToTray = ReadBool(root, "startMinimizedToTray") ?? false,
        MinimizeToTrayOnClose = ReadBool(root, "minimizeToTrayOnClose") ?? true,
        EnableToastNotifications = ReadBool(root, "enableToastNotifications") ?? true,
        AutoReconnect = ReadBool(root, "autoReconnect") ?? true,
        DefaultPortProtocol = ReadString(root, "defaultPortProtocol") ?? "auto",
        DtsshExecutablePath = ReadString(root, "dtsshExecutablePath"),
        DtsshConnectTimeoutSeconds = ReadInt(root, "dtsshConnectTimeoutSeconds"),
        MachineSshHostMode = ReadString(root, "machineSshHostMode") ?? "userMode",
        UserModeSshPort = ReadInt(root, "userModeSshPort") ?? 2222,
        UserModeSshdExecutablePath = ReadString(root, "userModeSshdExecutablePath"),
        MachineSshTunnelId = ReadString(root, "machineSshTunnelId"),
        MachineSshClusterId = ReadString(root, "machineSshClusterId"),
    };

    private static List<string> ComputeDiff(DevTunnelUiSettingsProperties actual, DevTunnelUiSettingsProperties desired)
    {
        List<string> diff = [];
        CompareString(diff, "environment", actual.Environment, desired.Environment, ignoreCase: true);
        CompareString(diff, "theme", actual.Theme, desired.Theme, ignoreCase: true);
        CompareBool(diff, "shareCliTokenCache", actual.ShareCliTokenCache, desired.ShareCliTokenCache);
        CompareBool(diff, "startWithWindows", actual.StartWithWindows, desired.StartWithWindows);
        CompareBool(diff, "startMinimizedToTray", actual.StartMinimizedToTray, desired.StartMinimizedToTray);
        CompareBool(diff, "minimizeToTrayOnClose", actual.MinimizeToTrayOnClose, desired.MinimizeToTrayOnClose);
        CompareBool(diff, "enableToastNotifications", actual.EnableToastNotifications, desired.EnableToastNotifications);
        CompareBool(diff, "autoReconnect", actual.AutoReconnect, desired.AutoReconnect);
        CompareString(diff, "defaultPortProtocol", actual.DefaultPortProtocol, desired.DefaultPortProtocol, ignoreCase: true);
        CompareNullableString(diff, "dtsshExecutablePath", actual.DtsshExecutablePath, desired.DtsshExecutablePath);
        CompareInt(diff, "dtsshConnectTimeoutSeconds", actual.DtsshConnectTimeoutSeconds, desired.DtsshConnectTimeoutSeconds);
        CompareString(diff, "machineSshHostMode", actual.MachineSshHostMode, desired.MachineSshHostMode, ignoreCase: true);
        CompareInt(diff, "userModeSshPort", actual.UserModeSshPort, desired.UserModeSshPort);
        CompareNullableString(diff, "userModeSshdExecutablePath", actual.UserModeSshdExecutablePath, desired.UserModeSshdExecutablePath);
        CompareNullableString(diff, "machineSshTunnelId", actual.MachineSshTunnelId, desired.MachineSshTunnelId);
        CompareNullableString(diff, "machineSshClusterId", actual.MachineSshClusterId, desired.MachineSshClusterId);
        return diff;
    }

    private static void ApplyDesired(JsonObject root, DevTunnelUiSettingsProperties desired)
    {
        if (desired.Environment is not null) root["environment"] = NormalizeEnumToken(desired.Environment, "production", "staging", "development");
        if (desired.Theme is not null) root["theme"] = NormalizeEnumToken(desired.Theme, "system", "light", "dark");
        if (desired.ShareCliTokenCache is { } share) root["shareCliTokenCache"] = share;
        if (desired.StartWithWindows is { } start) root["startWithWindows"] = start;
        if (desired.StartMinimizedToTray is { } min) root["startMinimizedToTray"] = min;
        if (desired.MinimizeToTrayOnClose is { } hide) root["minimizeToTrayOnClose"] = hide;
        if (desired.EnableToastNotifications is { } toast) root["enableToastNotifications"] = toast;
        if (desired.AutoReconnect is { } reconn) root["autoReconnect"] = reconn;
        if (desired.DefaultPortProtocol is not null) root["defaultPortProtocol"] = desired.DefaultPortProtocol.Trim().ToLowerInvariant();
        if (desired.DtsshExecutablePath is not null) root["dtsshExecutablePath"] = string.IsNullOrWhiteSpace(desired.DtsshExecutablePath) ? null : desired.DtsshExecutablePath.Trim();
        if (desired.DtsshConnectTimeoutSeconds is { } timeout) root["dtsshConnectTimeoutSeconds"] = timeout;
        if (desired.MachineSshHostMode is not null) root["machineSshHostMode"] = NormalizeEnumToken(desired.MachineSshHostMode, "userMode", "systemService");
        if (desired.UserModeSshPort is { } port) root["userModeSshPort"] = port;
        if (desired.UserModeSshdExecutablePath is not null) root["userModeSshdExecutablePath"] = string.IsNullOrWhiteSpace(desired.UserModeSshdExecutablePath) ? null : desired.UserModeSshdExecutablePath.Trim();
        if (desired.MachineSshTunnelId is not null) root["machineSshTunnelId"] = string.IsNullOrWhiteSpace(desired.MachineSshTunnelId) ? null : desired.MachineSshTunnelId.Trim();
        if (desired.MachineSshClusterId is not null) root["machineSshClusterId"] = string.IsNullOrWhiteSpace(desired.MachineSshClusterId) ? null : desired.MachineSshClusterId.Trim();
    }

    private static string NormalizeEnumToken(string input, params string[] canonicalValues)
    {
        foreach (string c in canonicalValues)
        {
            if (string.Equals(input.Trim(), c, StringComparison.OrdinalIgnoreCase))
            {
                return c;
            }
        }

        return input.Trim();
    }

    private static void CompareString(List<string> diff, string name, string? actual, string? desired, bool ignoreCase)
    {
        if (desired is null) return;
        StringComparison cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(actual, desired.Trim(), cmp))
        {
            diff.Add(name);
        }
    }

    private static void CompareNullableString(List<string> diff, string name, string? actual, string? desired)
    {
        if (desired is null) return;
        string? normalizedDesired = string.IsNullOrWhiteSpace(desired) ? null : desired.Trim();
        if (!string.Equals(actual, normalizedDesired, StringComparison.Ordinal))
        {
            diff.Add(name);
        }
    }

    private static void CompareBool(List<string> diff, string name, bool? actual, bool? desired)
    {
        if (desired.HasValue && actual != desired)
        {
            diff.Add(name);
        }
    }

    private static void CompareInt(List<string> diff, string name, int? actual, int? desired)
    {
        if (desired.HasValue && actual != desired)
        {
            diff.Add(name);
        }
    }

    private static string? ReadString(JsonObject root, string key) =>
        root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool? ReadBool(JsonObject root, string key) =>
        root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue v && v.TryGetValue(out bool b) ? b : null;

    private static int? ReadInt(JsonObject root, string key) =>
        root.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue v && v.TryGetValue(out int i) ? i : null;
}
