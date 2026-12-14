using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Tests.Fakes;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class ManagementServiceTests
{
    [Fact]
    public async Task CreateAndManagePortsAndAccessRules_WorksEndToEnd()
    {
        FakeTunnelManagementClient fake = new();
        fake.SubjectNameToId["alice@contoso.com"] = "oid-alice";
        fake.SubjectIdToName["oid-alice"] = "Alice Example";
        fake.MintedTokens["connect"] = "eyJhbGciOiJub25lIn0.eyJ0dW5uZWxJZCI6InQxIn0.";

        DevTunnelManagementService service = new(new FakeManagementClientFactory(fake), new TraceSourceRingBuffer());

        Tunnel created = await service.CreateTunnelAsync(new CreateTunnelRequest
        {
            Name = "demo-api",
            Description = "Local test",
            ClusterId = "usw2",
            AllowAnonymous = true,
            Labels = ["web", "dev"],
            InitialPorts =
            [
                new UpsertPortRequest { PortNumber = 5000, Protocol = TunnelProtocol.Https, IsInspectionEnabled = true },
            ],
        });

        Assert.Equal("demo-api", created.Name);
        Assert.Single(created.Ports!);
        Assert.Equal(5000, created.Ports![0].PortNumber);
        Assert.True(created.Ports![0].Options?.IsInspectionEnabled);
        Assert.True(fake.Disposed);

        await service.UpsertPortAsync(created, new UpsertPortRequest { PortNumber = 3000, Protocol = TunnelProtocol.Http });
        IReadOnlyList<TunnelPort> ports = await service.ListPortsAsync(created);
        Assert.Equal([3000, 5000], ports.Select(p => p.PortNumber).ToArray());

        Tunnel withUserRule = await service.AddAccessRuleAsync(created, new AccessRuleInput
        {
            EntryType = TunnelAccessControlEntryType.Users,
            Subjects = ["alice@contoso.com"],
            Scopes = [TunnelAccessScopes.Connect, TunnelAccessScopes.Host],
        });

        IReadOnlyList<AccessRuleView> rules = await service.GetAccessRulesAsync(withUserRule);
        Assert.Equal(2, rules.Count);
        Assert.Equal(TunnelAccessControlEntryType.Anonymous, rules[0].EntryType);
        Assert.Contains("Alice Example (oid-alice)", rules[1].SubjectsDisplay);

        Tunnel afterRemove = await service.RemoveAccessRuleAsync(withUserRule, 0);
        IReadOnlyList<AccessRuleView> remaining = await service.GetAccessRulesAsync(afterRemove);
        Assert.Single(remaining);

        IReadOnlyList<MintedAccessToken> minted = await service.MintAccessTokensAsync(created, [TunnelAccessScopes.Connect]);
        Assert.Single(minted);
        Assert.Equal("connect", minted[0].Scope);

        Assert.True(await service.DeletePortAsync(created, 3000));
        Assert.True(await service.DeleteTunnelAsync(created.TunnelId!, created.ClusterId!));
        Assert.Empty(fake.Tunnels);
    }

    [Fact]
    public async Task ListUserLimitsAsync_HandlesNullableLimit()
    {
        FakeTunnelManagementClient fake = new();
        fake.Limits.Add(new NamedRateStatus { Name = "Tunnels", Current = 3, Limit = 10 });
        fake.Limits.Add(new NamedRateStatus { Name = "UnlimitedMetric", Current = 5, Limit = null });

        DevTunnelManagementService service = new(new FakeManagementClientFactory(fake), new TraceSourceRingBuffer());
        IReadOnlyList<QuotaSummary> limits = await service.ListUserLimitsAsync();

        Assert.Equal(2, limits.Count);
        Assert.Equal(30.0, limits[0].PercentUsed, precision: 2);
        Assert.Equal(0.0, limits[1].PercentUsed, precision: 2);
    }
}
