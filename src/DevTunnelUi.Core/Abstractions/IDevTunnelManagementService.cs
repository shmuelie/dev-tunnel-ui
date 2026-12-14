using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Abstractions;

public interface IDevTunnelManagementService
{
    Task<IReadOnlyList<Tunnel>> ListTunnelsAsync(
        string? clusterId = null,
        bool ownedTunnelsOnly = true,
        string[]? labels = null,
        bool requireAllLabels = false,
        CancellationToken cancellationToken = default);

    Task<Tunnel?> GetTunnelAsync(
        string tunnelId,
        string? clusterId = null,
        bool includePorts = true,
        bool includeAccessControl = true,
        string[]? tokenScopes = null,
        CancellationToken cancellationToken = default);

    Task<bool> CheckNameAvailabilityAsync(string name, CancellationToken cancellationToken = default);

    Task<Tunnel> CreateTunnelAsync(CreateTunnelRequest request, CancellationToken cancellationToken = default);

    Task<Tunnel> UpdateTunnelAsync(Tunnel tunnel, CancellationToken cancellationToken = default);

    Task<bool> DeleteTunnelAsync(string tunnelId, string clusterId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TunnelPort>> ListPortsAsync(
        Tunnel tunnel,
        CancellationToken cancellationToken = default);

    Task<TunnelPort> UpsertPortAsync(
        Tunnel tunnel,
        UpsertPortRequest request,
        CancellationToken cancellationToken = default);

    Task<bool> DeletePortAsync(
        Tunnel tunnel,
        ushort portNumber,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccessRuleView>> GetAccessRulesAsync(
        Tunnel tunnel,
        CancellationToken cancellationToken = default);

    Task<Tunnel> AddAccessRuleAsync(
        Tunnel tunnel,
        AccessRuleInput input,
        CancellationToken cancellationToken = default);

    Task<Tunnel> RemoveAccessRuleAsync(
        Tunnel tunnel,
        int ruleIndex,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<MintedAccessToken>> MintAccessTokensAsync(
        Tunnel tunnel,
        string[] scopes,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClusterDetails>> ListClustersAsync(CancellationToken cancellationToken = default);

    Task<ClusterRecommendationResponse?> GetClusterRecommendationsAsync(
        string? preferredClusterId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QuotaSummary>> ListUserLimitsAsync(CancellationToken cancellationToken = default);
}
