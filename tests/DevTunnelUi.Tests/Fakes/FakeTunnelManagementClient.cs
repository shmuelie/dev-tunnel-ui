using DevTunnelUi.Core.Management;
using Microsoft.DevTunnels.Contracts;
using Microsoft.DevTunnels.Management;

namespace DevTunnelUi.Tests.Fakes;

internal sealed class FakeTunnelManagementClient : ITunnelManagementClient
{
    public List<Tunnel> Tunnels { get; } = [];
    public List<ClusterDetails> Clusters { get; } = [];
    public List<NamedRateStatus> Limits { get; } = [];
    public Dictionary<string, string> SubjectNameToId { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SubjectIdToName { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> MintedTokens { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ClusterRecommendationResponse? Recommendations { get; set; }
    public bool NextNameAvailable { get; set; } = true;
    public TunnelRequestOptions? LastListOptions { get; private set; }
    public int ListTunnelsCalls { get; private set; }
    public int ListClustersCalls { get; private set; }
    public Func<CancellationToken, Task>? OnListTunnels { get; set; }
    public bool Disposed { get; private set; }

    public event EventHandler<TunnelReportProgressEventArgs>? ReportProgress
    {
        add { }
        remove { }
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    public async Task<Tunnel[]> ListTunnelsAsync(
        string? clusterId,
        string? domain,
        TunnelRequestOptions? options,
        bool? ownedTunnelsOnly,
        CancellationToken cancellation)
    {
        ListTunnelsCalls++;
        LastListOptions = options;
        if (OnListTunnels is not null)
        {
            await OnListTunnels(cancellation);
        }

        IEnumerable<Tunnel> query = Tunnels;
        if (!string.IsNullOrWhiteSpace(clusterId))
        {
            query = query.Where(t => string.Equals(t.ClusterId, clusterId, StringComparison.OrdinalIgnoreCase));
        }

        if (options?.Labels is { Length: > 0 } labels)
        {
            query = options.RequireAllLabels
                ? query.Where(t => labels.All(l => t.Labels?.Contains(l, StringComparer.OrdinalIgnoreCase) == true))
                : query.Where(t => labels.Any(l => t.Labels?.Contains(l, StringComparer.OrdinalIgnoreCase) == true));
        }

        return query.ToArray();
    }

    public Task<Tunnel[]> SearchTunnelsAsync(
        string[] labels,
        bool requireAllLabels,
        string? clusterId,
        string? domain,
        TunnelRequestOptions? options,
        CancellationToken cancellation) =>
        ListTunnelsAsync(clusterId, domain, options, ownedTunnelsOnly: null, cancellation);

    public Task<Tunnel?> GetTunnelAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        Tunnel? match = Tunnels.FirstOrDefault(t =>
            string.Equals(t.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(tunnel.ClusterId) || string.Equals(t.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase)));

        if (match is not null && options?.TokenScopes is { Length: > 0 })
        {
            match.AccessTokens = new Dictionary<string, string>(MintedTokens);
        }

        return Task.FromResult(match);
    }

    public Task<bool> CheckNameAvailabilityAsync(string name, CancellationToken cancellation) =>
        Task.FromResult(NextNameAvailable);

    public Task<Tunnel> CreateTunnelAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        tunnel.ClusterId ??= "usw2";
        tunnel.TunnelId ??= "generated-id";
        Tunnels.Add(tunnel);
        return Task.FromResult(tunnel);
    }

    public Task<Tunnel> CreateOrUpdateTunnelAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation) =>
        UpdateTunnelAsync(tunnel, options, cancellation);

    public Task<Tunnel> UpdateTunnelAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        int idx = Tunnels.FindIndex(t => string.Equals(t.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            Tunnel existing = Tunnels[idx];
            if (tunnel.AccessControl is not null)
            {
                existing.AccessControl = tunnel.AccessControl;
            }

            if (tunnel.Description is not null)
            {
                existing.Description = tunnel.Description;
            }

            return Task.FromResult(existing);
        }

        Tunnels.Add(tunnel);
        return Task.FromResult(tunnel);
    }

    public Task<bool> DeleteTunnelAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        int removed = Tunnels.RemoveAll(t =>
            string.Equals(t.TunnelId, tunnel.TunnelId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(t.ClusterId, tunnel.ClusterId, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(removed > 0);
    }

    public Task<TunnelEndpoint> UpdateTunnelEndpointAsync(Tunnel tunnel, TunnelEndpoint endpoint, TunnelRequestOptions? options, CancellationToken cancellation) =>
        Task.FromResult(endpoint);

    public Task<bool> DeleteTunnelEndpointsAsync(Tunnel tunnel, string id, TunnelRequestOptions? options, CancellationToken cancellation) =>
        Task.FromResult(true);

    public Task<TunnelPort[]> ListTunnelPortsAsync(Tunnel tunnel, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        Tunnel? match = Tunnels.FirstOrDefault(t => t.TunnelId == tunnel.TunnelId);
        return Task.FromResult(match?.Ports ?? []);
    }

    public Task<TunnelPort?> GetTunnelPortAsync(Tunnel tunnel, ushort portNumber, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        Tunnel? match = Tunnels.FirstOrDefault(t => t.TunnelId == tunnel.TunnelId);
        return Task.FromResult(match?.Ports?.FirstOrDefault(p => p.PortNumber == portNumber));
    }

    public Task<TunnelPort> CreateTunnelPortAsync(Tunnel tunnel, TunnelPort tunnelPort, TunnelRequestOptions? options, CancellationToken cancellation) =>
        CreateOrUpdateTunnelPortAsync(tunnel, tunnelPort, options, cancellation);

    public Task<TunnelPort> CreateOrUpdateTunnelPortAsync(Tunnel tunnel, TunnelPort tunnelPort, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        Tunnel? match = Tunnels.FirstOrDefault(t => t.TunnelId == tunnel.TunnelId);
        if (match is not null)
        {
            List<TunnelPort> ports = [.. match.Ports ?? []];
            ports.RemoveAll(p => p.PortNumber == tunnelPort.PortNumber);
            ports.Add(tunnelPort);
            match.Ports = ports.ToArray();
        }

        return Task.FromResult(tunnelPort);
    }

    public Task<TunnelPort> UpdateTunnelPortAsync(Tunnel tunnel, TunnelPort tunnelPort, TunnelRequestOptions? options, CancellationToken cancellation) =>
        CreateOrUpdateTunnelPortAsync(tunnel, tunnelPort, options, cancellation);

    public Task<bool> DeleteTunnelPortAsync(Tunnel tunnel, ushort portNumber, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        Tunnel? match = Tunnels.FirstOrDefault(t => t.TunnelId == tunnel.TunnelId);
        if (match?.Ports is null)
        {
            return Task.FromResult(false);
        }

        List<TunnelPort> ports = [.. match.Ports];
        int removed = ports.RemoveAll(p => p.PortNumber == portNumber);
        match.Ports = ports.ToArray();
        return Task.FromResult(removed > 0);
    }

    public Task<ClusterDetails[]> ListClustersAsync(CancellationToken cancellation)
    {
        ListClustersCalls++;
        return Task.FromResult(Clusters.ToArray());
    }

    public Task<ClusterRecommendationResponse> GetClusterRecommendationsAsync(string? preferredClusterId, string? requiredGeo, CancellationToken cancellation) =>
        Task.FromResult(Recommendations ?? new ClusterRecommendationResponse());

    public Task<NamedRateStatus[]> ListUserLimitsAsync(CancellationToken cancellation) =>
        Task.FromResult(Limits.ToArray());

    public Task<TunnelAccessSubject[]> FormatSubjectsAsync(TunnelAccessSubject[] subjects, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        foreach (TunnelAccessSubject subj in subjects)
        {
            if (!string.IsNullOrWhiteSpace(subj.Id) && SubjectIdToName.TryGetValue(subj.Id, out string? name))
            {
                subj.Name = name;
            }
        }

        return Task.FromResult(subjects);
    }

    public Task<TunnelAccessSubject[]> ResolveSubjectsAsync(TunnelAccessSubject[] subjects, TunnelRequestOptions? options, CancellationToken cancellation)
    {
        foreach (TunnelAccessSubject subj in subjects)
        {
            if (!string.IsNullOrWhiteSpace(subj.Name) && SubjectNameToId.TryGetValue(subj.Name, out string? id))
            {
                subj.Id = id;
            }
        }

        return Task.FromResult(subjects);
    }

    public void ReportEvent(Tunnel tunnel, TunnelEvent tunnelEvent, TunnelRequestOptions? options)
    {
    }
}

internal sealed class FakeManagementClientFactory(FakeTunnelManagementClient client) : ITunnelManagementClientFactory
{
    public ITunnelManagementClient CreateClient() => client;
}
