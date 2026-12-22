using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Models;

public sealed record CreateTunnelRequest
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? ClusterId { get; init; }
    public string? Domain { get; init; }
    public IReadOnlyList<string> Labels { get; init; } = [];
    public bool AllowAnonymous { get; init; }
    public uint? CustomExpirationSeconds { get; init; }
    public bool EnableInspection { get; init; }
    public IReadOnlyList<UpsertPortRequest> InitialPorts { get; init; } = [];
}

public sealed record UpsertPortRequest
{
    public required ushort PortNumber { get; init; }
    public string Protocol { get; init; } = TunnelProtocol.Auto;
    public string? Name { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Labels { get; init; } = [];
    public bool? IsInspectionEnabled { get; init; }
    public string? HostHeader { get; init; }
    public string? OriginHeader { get; init; }
}

public sealed record AccessRuleInput
{
    public required TunnelAccessControlEntryType EntryType { get; init; }
    public IReadOnlyList<string> Subjects { get; init; } = [];
    public IReadOnlyList<string> Scopes { get; init; } = [TunnelAccessScopes.Connect];
    public string? Provider { get; init; }
    public string? Organization { get; init; }
    public bool IsDeny { get; init; }
}

public sealed record AccessRuleView(
    int Index,
    TunnelAccessControlEntryType EntryType,
    string SubjectsDisplay,
    string ScopesDisplay,
    string? Provider,
    string? Organization,
    bool IsDeny,
    bool IsInherited,
    TunnelAccessControlEntry RawEntry);

public sealed record MintedAccessToken(
    string TunnelId,
    string ClusterId,
    string Scope,
    string Token,
    DateTimeOffset? Expiration);

public sealed record QuotaSummary(
    string Name,
    ulong Current,
    ulong Limit,
    string? LimitSource,
    uint? PeriodSeconds,
    long? ResetTimeUnixSeconds)
{
    public double PercentUsed => Limit == 0 ? 0 : Math.Min(100.0, (double)Current / Limit * 100.0);
}

public sealed record PinnedTunnelEntry
{
    public required string TunnelId { get; set; }
    public required string ClusterId { get; set; }
    public string? DisplayName { get; set; }
    public ushort[] DefaultPorts { get; set; } = [];
    public bool AutoHostOnStartup { get; set; }
}
