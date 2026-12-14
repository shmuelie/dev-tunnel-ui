using System.Diagnostics;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Contracts;
using Microsoft.DevTunnels.Management;

namespace DevTunnelUi.Core.Management;

public sealed class DevTunnelManagementService : IDevTunnelManagementService
{
    private readonly ITunnelManagementClientFactory clientFactory;
    private readonly TraceSourceRingBuffer traceBuffer;

    public DevTunnelManagementService(
        ITunnelManagementClientFactory clientFactory,
        TraceSourceRingBuffer traceBuffer)
    {
        this.clientFactory = clientFactory;
        this.traceBuffer = traceBuffer;
    }

    public async Task<IReadOnlyList<Tunnel>> ListTunnelsAsync(
        string? clusterId = null,
        bool ownedTunnelsOnly = true,
        string[]? labels = null,
        bool requireAllLabels = false,
        CancellationToken cancellationToken = default)
    {
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        TunnelRequestOptions options = new()
        {
            IncludePorts = true,
            IncludeAccessControl = true,
            Labels = labels is { Length: > 0 } ? labels : null,
            RequireAllLabels = requireAllLabels,
        };

        Tunnel[] tunnels = await client
            .ListTunnelsAsync(clusterId, domain: null, options, ownedTunnelsOnly, cancellationToken)
            .ConfigureAwait(false);

        traceBuffer.Log(TraceEventType.Information, "Management", $"Listed {tunnels.Length} tunnel(s).");
        return tunnels
            .OrderByDescending(t => t.Status?.HostConnectionCount?.Current ?? 0UL)
            .ThenBy(t => t.Name ?? t.TunnelId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<Tunnel?> GetTunnelAsync(
        string tunnelId,
        string? clusterId = null,
        bool includePorts = true,
        bool includeAccessControl = true,
        string[]? tokenScopes = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tunnelId);

        await using ITunnelManagementClient client = clientFactory.CreateClient();
        Tunnel lookup = new()
        {
            TunnelId = tunnelId,
            ClusterId = clusterId,
        };
        TunnelRequestOptions options = new()
        {
            IncludePorts = includePorts,
            IncludeAccessControl = includeAccessControl,
            TokenScopes = tokenScopes,
        };

        return await client.GetTunnelAsync(lookup, options, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CheckNameAvailabilityAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        return await client.CheckNameAvailabilityAsync(name.Trim(), cancellationToken).ConfigureAwait(false);
    }

    public async Task<Tunnel> CreateTunnelAsync(CreateTunnelRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using ITunnelManagementClient client = clientFactory.CreateClient();
        TunnelAccessControl? accessControl = null;
        if (request.AllowAnonymous)
        {
            accessControl = new TunnelAccessControl();
            accessControl.AllowAnonymous(TunnelAccessScopes.Connect);
        }

        TunnelOptions? tunnelOptions = request.EnableInspection
            ? new TunnelOptions { IsInspectionEnabled = true }
            : null;

        Tunnel tunnel = new()
        {
            TunnelId = IdGeneration.GenerateTunnelId(),
            Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            ClusterId = string.IsNullOrWhiteSpace(request.ClusterId) ? null : request.ClusterId.Trim(),
            Domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim(),
            Labels = request.Labels.Count > 0 ? request.Labels.ToArray() : null,
            CustomExpiration = request.CustomExpirationSeconds,
            AccessControl = accessControl,
            Options = tunnelOptions,
            Ports = request.InitialPorts.Count > 0
                ? request.InitialPorts.Select(BuildTunnelPort).ToArray()
                : null,
        };

        TunnelRequestOptions options = new()
        {
            IncludePorts = true,
            IncludeAccessControl = true,
            TokenScopes = [TunnelAccessScopes.Host, TunnelAccessScopes.Connect],
        };

        Tunnel created = await client.CreateTunnelAsync(tunnel, options, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Created tunnel {created.TunnelId}.{created.ClusterId} (name={created.Name ?? "<none>"}).");
        return created;
    }

    public async Task<Tunnel> UpdateTunnelAsync(Tunnel tunnel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        TunnelRequestOptions options = new()
        {
            IncludePorts = true,
            IncludeAccessControl = true,
        };
        Tunnel updated = await client.UpdateTunnelAsync(tunnel, options, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Updated tunnel {updated.TunnelId}.{updated.ClusterId}.");
        return updated;
    }

    public async Task<bool> DeleteTunnelAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tunnelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(clusterId);

        await using ITunnelManagementClient client = clientFactory.CreateClient();
        bool deleted = await client.DeleteTunnelAsync(
            new Tunnel { TunnelId = tunnelId, ClusterId = clusterId },
            options: null,
            cancellationToken).ConfigureAwait(false);

        traceBuffer.Log(TraceEventType.Information, "Management", $"Deleted tunnel {tunnelId}.{clusterId}: {deleted}.");
        return deleted;
    }

    public async Task<IReadOnlyList<TunnelPort>> ListPortsAsync(Tunnel tunnel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        TunnelPort[] ports = await client.ListTunnelPortsAsync(tunnel, options: null, cancellationToken).ConfigureAwait(false);
        return ports.OrderBy(p => p.PortNumber).ToArray();
    }

    public async Task<TunnelPort> UpsertPortAsync(Tunnel tunnel, UpsertPortRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        ArgumentNullException.ThrowIfNull(request);

        await using ITunnelManagementClient client = clientFactory.CreateClient();
        TunnelPort port = BuildTunnelPort(request);
        TunnelPort saved = await client.CreateOrUpdateTunnelPortAsync(tunnel, port, options: null, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Saved port {saved.PortNumber} ({saved.Protocol}) on {tunnel.TunnelId}.");
        return saved;
    }

    public async Task<bool> DeletePortAsync(Tunnel tunnel, ushort portNumber, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        bool deleted = await client.DeleteTunnelPortAsync(tunnel, portNumber, options: null, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Deleted port {portNumber} on {tunnel.TunnelId}: {deleted}.");
        return deleted;
    }

    public async Task<IReadOnlyList<AccessRuleView>> GetAccessRulesAsync(Tunnel tunnel, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);

        TunnelAccessControlEntry[] entries = tunnel.AccessControl?.Entries ?? [];
        if (entries.Length == 0)
        {
            return [];
        }

        // Attempt to format raw subject IDs into display names when supported by the service.
        Dictionary<string, string> formattedSubjects = new(StringComparer.OrdinalIgnoreCase);
        TunnelAccessSubject[] toFormat = entries
            .Where(e => e.Type is TunnelAccessControlEntryType.Users or TunnelAccessControlEntryType.Groups)
            .SelectMany(e => (e.Subjects ?? []).Select(id => new TunnelAccessSubject
            {
                Id = id,
                Type = e.Type,
                OrganizationId = e.Organization,
            }))
            .ToArray();

        if (toFormat.Length > 0)
        {
            try
            {
                await using ITunnelManagementClient client = clientFactory.CreateClient();
                TunnelAccessSubject[] formatted = await client.FormatSubjectsAsync(toFormat, options: null, cancellationToken).ConfigureAwait(false);
                foreach (TunnelAccessSubject subj in formatted)
                {
                    if (!string.IsNullOrWhiteSpace(subj.Id) && !string.IsNullOrWhiteSpace(subj.Name))
                    {
                        formattedSubjects[subj.Id] = subj.Name;
                    }
                }
            }
            catch (Exception ex)
            {
                traceBuffer.Log(TraceEventType.Verbose, "Management", $"Subject formatting skipped: {ex.Message}");
            }
        }

        List<AccessRuleView> result = new(entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            TunnelAccessControlEntry entry = entries[i];
            string subjectsDisplay = entry.Type switch
            {
                TunnelAccessControlEntryType.Anonymous => "Anyone (Anonymous)",
                TunnelAccessControlEntryType.Organizations => string.IsNullOrWhiteSpace(entry.Organization)
                    ? string.Join(", ", entry.Subjects ?? ["Organization"])
                    : entry.Organization,
                _ => string.Join(
                    ", ",
                    (entry.Subjects ?? []).Select(s => formattedSubjects.TryGetValue(s, out string? name) ? $"{name} ({s})" : s)),
            };

            string scopesDisplay = string.Join(", ", entry.Scopes ?? []);
            result.Add(new AccessRuleView(
                i,
                entry.Type,
                string.IsNullOrWhiteSpace(subjectsDisplay) ? entry.Type.ToString() : subjectsDisplay,
                scopesDisplay,
                entry.Provider,
                entry.Organization,
                entry.IsDeny,
                entry.IsInherited,
                entry));
        }

        return result;
    }

    public async Task<Tunnel> AddAccessRuleAsync(Tunnel tunnel, AccessRuleInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        ArgumentNullException.ThrowIfNull(input);

        string[] subjects = input.Subjects
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .ToArray();

        if (input.EntryType is TunnelAccessControlEntryType.Users or TunnelAccessControlEntryType.Groups
            && subjects.Length > 0)
        {
            await using ITunnelManagementClient resolveClient = clientFactory.CreateClient();
            TunnelAccessSubject[] lookup = subjects
                .Select(s => new TunnelAccessSubject
                {
                    Name = s,
                    Type = input.EntryType,
                    OrganizationId = input.Organization,
                })
                .ToArray();

            TunnelAccessSubject[] resolved = await resolveClient
                .ResolveSubjectsAsync(lookup, options: null, cancellationToken)
                .ConfigureAwait(false);

            List<string> resolvedIds = [];
            for (int i = 0; i < resolved.Length; i++)
            {
                string? id = resolved[i].Id;
                resolvedIds.Add(!string.IsNullOrWhiteSpace(id) ? id : subjects[i]);
            }

            subjects = resolvedIds.ToArray();
        }

        TunnelAccessControlEntry newEntry = new()
        {
            Type = input.EntryType,
            Subjects = subjects,
            Scopes = input.Scopes.Count > 0 ? input.Scopes.ToArray() : [TunnelAccessScopes.Connect],
            Provider = string.IsNullOrWhiteSpace(input.Provider) ? null : input.Provider.Trim(),
            Organization = string.IsNullOrWhiteSpace(input.Organization) ? null : input.Organization.Trim(),
            IsDeny = input.IsDeny,
        };

        List<TunnelAccessControlEntry> updatedEntries = [.. tunnel.AccessControl?.Entries ?? [], newEntry];
        Tunnel patch = new()
        {
            TunnelId = tunnel.TunnelId,
            ClusterId = tunnel.ClusterId,
            Domain = tunnel.Domain,
            AccessControl = new TunnelAccessControl(updatedEntries),
        };

        Tunnel updated = await UpdateTunnelAsync(patch, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Added {input.EntryType} access rule on {tunnel.TunnelId}.");
        return updated;
    }

    public async Task<Tunnel> RemoveAccessRuleAsync(Tunnel tunnel, int ruleIndex, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);

        List<TunnelAccessControlEntry> entries = [.. tunnel.AccessControl?.Entries ?? []];
        if (ruleIndex < 0 || ruleIndex >= entries.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(ruleIndex));
        }

        entries.RemoveAt(ruleIndex);
        Tunnel patch = new()
        {
            TunnelId = tunnel.TunnelId,
            ClusterId = tunnel.ClusterId,
            Domain = tunnel.Domain,
            AccessControl = new TunnelAccessControl(entries),
        };

        Tunnel updated = await UpdateTunnelAsync(patch, cancellationToken).ConfigureAwait(false);
        traceBuffer.Log(TraceEventType.Information, "Management", $"Removed access rule #{ruleIndex} on {tunnel.TunnelId}.");
        return updated;
    }

    public async Task<IReadOnlyList<MintedAccessToken>> MintAccessTokensAsync(
        Tunnel tunnel,
        string[] scopes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        if (scopes is null || scopes.Length == 0)
        {
            throw new ArgumentException("At least one scope must be specified.", nameof(scopes));
        }

        Tunnel? fetched = await GetTunnelAsync(
            tunnel.TunnelId!,
            tunnel.ClusterId,
            includePorts: false,
            includeAccessControl: false,
            tokenScopes: scopes,
            cancellationToken).ConfigureAwait(false);

        if (fetched?.AccessTokens is null || fetched.AccessTokens.Count == 0)
        {
            return [];
        }

        List<MintedAccessToken> results = [];
        foreach (KeyValuePair<string, string> kvp in fetched.AccessTokens)
        {
            DateTimeOffset? exp = TunnelAccessTokenProperties.TryParse(kvp.Value)?.Expiration is { } dt
                ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc))
                : null;
            results.Add(new MintedAccessToken(
                fetched.TunnelId ?? tunnel.TunnelId ?? string.Empty,
                fetched.ClusterId ?? tunnel.ClusterId ?? string.Empty,
                kvp.Key,
                kvp.Value,
                exp));
        }

        traceBuffer.Log(TraceEventType.Information, "Management", $"Minted {results.Count} access token(s) for {tunnel.TunnelId}.");
        return results;
    }

    public async Task<IReadOnlyList<ClusterDetails>> ListClustersAsync(CancellationToken cancellationToken = default)
    {
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        ClusterDetails[] clusters = await client.ListClustersAsync(cancellationToken).ConfigureAwait(false);
        return clusters.OrderBy(c => c.ClusterId, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<ClusterRecommendationResponse?> GetClusterRecommendationsAsync(
        string? preferredClusterId = null,
        CancellationToken cancellationToken = default)
    {
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        return await client.GetClusterRecommendationsAsync(preferredClusterId, requiredGeo: null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<QuotaSummary>> ListUserLimitsAsync(CancellationToken cancellationToken = default)
    {
        await using ITunnelManagementClient client = clientFactory.CreateClient();
        NamedRateStatus[] limits = await client.ListUserLimitsAsync(cancellationToken).ConfigureAwait(false);
        return limits
            .Select(l => new QuotaSummary(
                l.Name ?? "Unknown",
                l.Current,
                l.Limit ?? 0,
                l.LimitSource,
                l.PeriodSeconds,
                l.ResetTime))
            .OrderBy(q => q.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static TunnelPort BuildTunnelPort(UpsertPortRequest request)
    {
        TunnelOptions? options = null;
        if (request.IsInspectionEnabled.HasValue
            || !string.IsNullOrWhiteSpace(request.HostHeader)
            || !string.IsNullOrWhiteSpace(request.OriginHeader))
        {
            options = new TunnelOptions
            {
                IsInspectionEnabled = request.IsInspectionEnabled ?? false,
                HostHeader = string.IsNullOrWhiteSpace(request.HostHeader) ? null : request.HostHeader.Trim(),
                OriginHeader = string.IsNullOrWhiteSpace(request.OriginHeader) ? null : request.OriginHeader.Trim(),
            };
        }

        return new TunnelPort
        {
            PortNumber = request.PortNumber,
            Protocol = string.IsNullOrWhiteSpace(request.Protocol) ? TunnelProtocol.Auto : request.Protocol.Trim().ToLowerInvariant(),
            Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Labels = request.Labels.Count > 0 ? request.Labels.ToArray() : null,
            Options = options,
        };
    }
}
