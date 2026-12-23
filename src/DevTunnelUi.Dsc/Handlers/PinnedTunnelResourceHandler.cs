using System.Text.Json.Nodes;
using DevTunnelUi.Dsc.Models;
using DevTunnelUi.Dsc.Storage;
using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;

namespace DevTunnelUi.Dsc.Handlers;

internal sealed class PinnedTunnelResourceHandler : DscSchemaResourceHandlerBase<PinnedTunnelProperties>
{
    public const string CanonicalResourceType = "Shmuelie.DevTunnelUi/PinnedTunnel";

    public PinnedTunnelResourceHandler()
        : base(DevTunnelUiDscJsonContext.Default.PinnedTunnelProperties)
    {
    }

    public override string ResourceType => CanonicalResourceType;
    public override string CommandName => "pinned-tunnel";
    public override string Description => "Manage an individual DevTunnel UI pinned/auto-host tunnel entry in settings.json.";
    public override IReadOnlyList<string> Tags => ["devtunnel", "tunnels", "autohost"];
    public override bool HandlesExist => true;

    public override DscResourceCapabilities Capabilities =>
        DscResourceCapabilities.Get
        | DscResourceCapabilities.Test
        | DscResourceCapabilities.Set
        | DscResourceCapabilities.WhatIf
        | DscResourceCapabilities.Delete
        | DscResourceCapabilities.Export;

    protected override Task<PinnedTunnelProperties> GetCoreAsync(
        PinnedTunnelProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateKeys(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        string? explicitConfigPath = !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null;
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        return Task.FromResult(ReadEntry(root, desired.TunnelId, desired.ClusterId, explicitConfigPath));
    }

    protected override Task<DscResourceTestResult<PinnedTunnelProperties>> TestCoreAsync(
        PinnedTunnelProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        string? explicitConfigPath = !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null;
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        PinnedTunnelProperties actual = ReadEntry(root, desired.TunnelId, desired.ClusterId, explicitConfigPath);
        List<string> diff = ComputeDiff(actual, desired);
        return Task.FromResult(new DscResourceTestResult<PinnedTunnelProperties>(
            actual,
            diff.Count == 0,
            diff));
    }

    protected override async Task<DscResourceSetResult<PinnedTunnelProperties>> SetCoreAsync(
        PinnedTunnelProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateDesired(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        string? explicitConfigPath = !SettingsFilePatcher.IsDefaultSettingsPath(desired.ConfigPath) ? desired.ConfigPath : null;
        JsonObject beforeRoot = SettingsFilePatcher.ReadRootObject(path);
        PinnedTunnelProperties before = ReadEntry(beforeRoot, desired.TunnelId, desired.ClusterId, explicitConfigPath);
        List<string> diff = ComputeDiff(before, desired);

        if (diff.Count == 0)
        {
            return new DscResourceSetResult<PinnedTunnelProperties>(before, before, []);
        }

        bool wantExist = desired.Exist ?? true;
        await context.TraceAsync(
            DscMessageLevel.Information,
            wantExist
                ? $"Upserting pinned tunnel '{desired.TunnelId}.{desired.ClusterId}' in '{path}'."
                : $"Removing pinned tunnel '{desired.TunnelId}.{desired.ClusterId}' from '{path}'.",
            cancellationToken).ConfigureAwait(false);

        if (context.ExecutionType == DscExecutionKind.Actual)
        {
            SettingsFilePatcher.PatchAtomic(path, root => ApplyEntry(root, desired, wantExist));
            JsonObject afterRoot = SettingsFilePatcher.ReadRootObject(path);
            PinnedTunnelProperties after = ReadEntry(afterRoot, desired.TunnelId, desired.ClusterId, explicitConfigPath);
            return new DscResourceSetResult<PinnedTunnelProperties>(before, after, diff);
        }

        JsonObject simulated = (JsonObject)beforeRoot.DeepClone();
        ApplyEntry(simulated, desired, wantExist);
        PinnedTunnelProperties simulatedAfter = ReadEntry(simulated, desired.TunnelId, desired.ClusterId, explicitConfigPath);
        return new DscResourceSetResult<PinnedTunnelProperties>(before, simulatedAfter, diff);
    }

    protected override async Task DeleteCoreAsync(
        PinnedTunnelProperties desired,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        ValidateKeys(desired);
        string path = SettingsFilePatcher.ResolveSettingsPath(desired.ConfigPath);
        await context.TraceAsync(
            DscMessageLevel.Information,
            $"Deleting pinned tunnel '{desired.TunnelId}.{desired.ClusterId}' from '{path}'.",
            cancellationToken).ConfigureAwait(false);

        if (context.ExecutionType == DscExecutionKind.Actual)
        {
            SettingsFilePatcher.PatchAtomic(path, root => ApplyEntry(root, desired, wantExist: false));
        }
    }

    protected override Task<DscConfigurationDocument> ExportCoreAsync(
        PinnedTunnelProperties? filter,
        DscResourceContext context,
        CancellationToken cancellationToken)
    {
        string path = SettingsFilePatcher.ResolveSettingsPath(filter?.ConfigPath);
        string? explicitConfigPath = filter is not null && !SettingsFilePatcher.IsDefaultSettingsPath(filter.ConfigPath)
            ? filter.ConfigPath
            : null;
        JsonObject root = SettingsFilePatcher.ReadRootObject(path);
        List<DscConfigurationResource> resources = [];

        if (root.TryGetPropertyValue("pinnedTunnels", out JsonNode? node) && node is JsonArray array)
        {
            foreach (JsonNode? item in array)
            {
                if (item is not JsonObject obj)
                {
                    continue;
                }

                string? tid = ReadString(obj, "tunnelId");
                string? cid = ReadString(obj, "clusterId");
                if (string.IsNullOrWhiteSpace(tid) || string.IsNullOrWhiteSpace(cid))
                {
                    continue;
                }

                PinnedTunnelProperties props = ToProperties(obj, tid, cid, explicitConfigPath);
                resources.Add(new DscConfigurationResource
                {
                    Name = $"Pinned Tunnel {tid}.{cid}",
                    Type = ResourceType,
                }.WithProperties(props, DevTunnelUiDscJsonContext.Default.PinnedTunnelProperties));
            }
        }

        return Task.FromResult(new DscConfigurationDocument
        {
            Schema = DscConfigurationDocumentBuilder.DefaultSchemaUri,
            Resources = resources,
        });
    }

    private static void ValidateKeys(PinnedTunnelProperties desired)
    {
        if (string.IsNullOrWhiteSpace(desired.TunnelId))
        {
            throw new DscResourceInputException("Property 'tunnelId' must be non-empty.");
        }

        if (string.IsNullOrWhiteSpace(desired.ClusterId))
        {
            throw new DscResourceInputException("Property 'clusterId' must be non-empty.");
        }
    }

    private static void ValidateDesired(PinnedTunnelProperties desired)
    {
        ValidateKeys(desired);
        if (desired.DefaultPorts is not null)
        {
            foreach (int p in desired.DefaultPorts)
            {
                if (p < 1 || p > 65535)
                {
                    throw new DscResourceInputException($"Port '{p}' in 'defaultPorts' must be between 1 and 65535.");
                }
            }
        }
    }

    private static PinnedTunnelProperties ReadEntry(JsonObject root, string tunnelId, string clusterId, string? explicitConfigPath)
    {
        if (root.TryGetPropertyValue("pinnedTunnels", out JsonNode? node) && node is JsonArray array)
        {
            foreach (JsonNode? item in array)
            {
                if (item is JsonObject obj
                    && string.Equals(ReadString(obj, "tunnelId"), tunnelId.Trim(), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(ReadString(obj, "clusterId"), clusterId.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return ToProperties(obj, tunnelId.Trim(), clusterId.Trim(), explicitConfigPath);
                }
            }
        }

        return new PinnedTunnelProperties
        {
            ConfigPath = explicitConfigPath,
            TunnelId = tunnelId.Trim(),
            ClusterId = clusterId.Trim(),
            Exist = false,
        };
    }

    private static PinnedTunnelProperties ToProperties(JsonObject obj, string tunnelId, string clusterId, string? explicitConfigPath)
    {
        int[] ports = [];
        if (obj.TryGetPropertyValue("defaultPorts", out JsonNode? pNode) && pNode is JsonArray pArr)
        {
            ports = pArr
                .OfType<JsonValue>()
                .Select(v => v.TryGetValue(out int n) ? n : 0)
                .Where(n => n is >= 1 and <= 65535)
                .ToArray();
        }

        return new PinnedTunnelProperties
        {
            ConfigPath = explicitConfigPath,
            TunnelId = tunnelId,
            ClusterId = clusterId,
            DisplayName = ReadString(obj, "displayName"),
            DefaultPorts = ports,
            AutoHostOnStartup = ReadBool(obj, "autoHostOnStartup") ?? false,
            Exist = true,
        };
    }

    private static List<string> ComputeDiff(PinnedTunnelProperties actual, PinnedTunnelProperties desired)
    {
        bool wantExist = desired.Exist ?? true;
        bool hasExist = actual.Exist ?? false;

        if (!wantExist)
        {
            return hasExist ? ["_exist"] : [];
        }

        if (!hasExist)
        {
            return ["_exist"];
        }

        List<string> diff = [];
        if (desired.DisplayName is not null && !string.Equals(actual.DisplayName, desired.DisplayName, StringComparison.Ordinal))
        {
            diff.Add("displayName");
        }

        if (desired.AutoHostOnStartup.HasValue && actual.AutoHostOnStartup != desired.AutoHostOnStartup)
        {
            diff.Add("autoHostOnStartup");
        }

        if (desired.DefaultPorts is not null)
        {
            int[] actualPorts = actual.DefaultPorts ?? [];
            int[] desiredPorts = desired.DefaultPorts.Distinct().Order().ToArray();
            if (!actualPorts.Distinct().Order().SequenceEqual(desiredPorts))
            {
                diff.Add("defaultPorts");
            }
        }

        return diff;
    }

    private static void ApplyEntry(JsonObject root, PinnedTunnelProperties desired, bool wantExist)
    {
        JsonArray array = root["pinnedTunnels"] as JsonArray ?? [];
        root["pinnedTunnels"] = array;

        int existingIdx = -1;
        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is JsonObject obj
                && string.Equals(ReadString(obj, "tunnelId"), desired.TunnelId.Trim(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(ReadString(obj, "clusterId"), desired.ClusterId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                existingIdx = i;
                break;
            }
        }

        if (!wantExist)
        {
            if (existingIdx >= 0)
            {
                array.RemoveAt(existingIdx);
            }

            return;
        }

        JsonObject target = existingIdx >= 0 && array[existingIdx] is JsonObject existing
            ? existing
            : new JsonObject
            {
                ["tunnelId"] = desired.TunnelId.Trim(),
                ["clusterId"] = desired.ClusterId.Trim(),
                ["defaultPorts"] = new JsonArray(),
                ["autoHostOnStartup"] = false,
            };

        if (desired.DisplayName is not null)
        {
            target["displayName"] = desired.DisplayName;
        }

        if (desired.AutoHostOnStartup is { } autoHost)
        {
            target["autoHostOnStartup"] = autoHost;
        }

        if (desired.DefaultPorts is not null)
        {
            JsonArray portsArr = new();
            foreach (int p in desired.DefaultPorts.Distinct().Order())
            {
                portsArr.Add((JsonNode?)JsonValue.Create(p));
            }

            target["defaultPorts"] = portsArr;
        }

        if (existingIdx < 0)
        {
            array.Add((JsonNode?)target);
        }
    }

    private static string? ReadString(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool? ReadBool(JsonObject obj, string key) =>
        obj.TryGetPropertyValue(key, out JsonNode? node) && node is JsonValue v && v.TryGetValue(out bool b) ? b : null;
}
