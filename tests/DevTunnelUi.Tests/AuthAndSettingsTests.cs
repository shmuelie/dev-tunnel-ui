using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Auth;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Settings;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class AuthAndSettingsTests
{
    [Fact]
    public void TokenCachePathResolver_MatchesDevTunnelCliNaming()
    {
        TokenCachePathResolver resolver = new();

        Assert.Equal("devtunnels-tokens-microsoft", resolver.GetMsalCacheFileName(DevTunnelEnvironment.Production, "microsoft"));
        Assert.Equal("devtunnels-tokens-ppe-microsoft", resolver.GetMsalCacheFileName(DevTunnelEnvironment.Staging, "microsoft"));
        Assert.Equal("devtunnels-tokens-dev-github", resolver.GetMsalCacheFileName(DevTunnelEnvironment.Development, "github"));

        string sharedDir = resolver.GetCacheDirectory(shareCliTokenCache: true);
        string isolatedDir = resolver.GetCacheDirectory(shareCliTokenCache: false);
        Assert.EndsWith(Path.Combine("AppData", "Local", "DevTunnels"), sharedDir, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("DevTunnelUi", "tokens"), isolatedDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DirectAccessToken_InfersGitHubAndEmitsAuthHeader()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"devtunnelui-auth-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            TraceSourceRingBuffer trace = new();
            DevTunnelAuthService auth = new(
                new NullWindowHandleProvider(),
                new TokenCachePathResolver(tempDir),
                trace);

            AccountInfo acct = await auth.SignInWithAccessTokenAsync("gho_exampletoken1234567890");
            Assert.Equal(AuthProviderKind.GitHub, acct.Provider);
            Assert.True(acct.IsSignedIn);

            var header = await auth.GetAuthorizationHeaderAsync();
            Assert.NotNull(header);
            Assert.Equal("github", header.Scheme);
            Assert.Equal("gho_exampletoken1234567890", header.Parameter);

            AccountInfo msAcct = await auth.SignInWithAccessTokenAsync("eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ1c2VyIn0.sig");
            Assert.Equal(AuthProviderKind.Microsoft, msAcct.Provider);
            var msHeader = await auth.GetAuthorizationHeaderAsync();
            Assert.NotNull(msHeader);
            Assert.Equal("Bearer", msHeader.Scheme);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task JsonAppSettingsStore_RoundTripsSettingsAtomically()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"devtunnelui-settings-{Guid.NewGuid():N}", "settings.json");
        try
        {
            JsonAppSettingsStore store = new(tempFile);
            AppSettings initial = await store.LoadAsync();
            Assert.True(initial.ShareCliTokenCache);
            Assert.True(initial.MinimizeToTrayOnClose);

            AppSettings updated = initial with
            {
                Environment = DevTunnelEnvironment.Staging,
                ShareCliTokenCache = false,
                StartMinimizedToTray = true,
                PinnedTunnels =
                [
                    new PinnedTunnelEntry
                    {
                        TunnelId = "abc123",
                        ClusterId = "usw2",
                        DisplayName = "Local API",
                        DefaultPorts = [3000, 5000],
                    },
                ],
            };

            await store.SaveAsync(updated);

            string rawJson = await File.ReadAllTextAsync(tempFile);
            Assert.Contains("\"environment\": \"Staging\"", rawJson);

            JsonAppSettingsStore reloadedStore = new(tempFile);
            AppSettings reloaded = await reloadedStore.LoadAsync();
            Assert.Equal(DevTunnelEnvironment.Staging, reloaded.Environment);
            Assert.False(reloaded.ShareCliTokenCache);
            Assert.True(reloaded.StartMinimizedToTray);
            Assert.Single(reloaded.PinnedTunnels);
            Assert.Equal([3000, 5000], reloaded.PinnedTunnels[0].DefaultPorts);
        }
        finally
        {
            string? dir = Path.GetDirectoryName(tempFile);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void TraceSourceRingBuffer_BoundsCapacityAndFiltersSeverity()
    {
        TraceSourceRingBuffer buffer = new(maxEntries: 3);
        buffer.Log(TraceEventType.Verbose, "S", "v1");
        buffer.Log(TraceEventType.Information, "S", "i1");
        buffer.Log(TraceEventType.Warning, "S", "w1");
        buffer.Log(TraceEventType.Error, "S", "e1");

        IReadOnlyList<TraceLogEntry> all = buffer.GetSnapshot();
        Assert.Equal(3, all.Count);
        Assert.Equal("i1", all[0].Message);
        Assert.Equal("e1", all[2].Message);

        IReadOnlyList<TraceLogEntry> warningsAndUp = buffer.GetSnapshot(TraceEventType.Warning);
        Assert.Equal(2, warningsAndUp.Count);
        Assert.Contains("w1", buffer.ExportText(TraceEventType.Warning));
        Assert.DoesNotContain("i1", buffer.ExportText(TraceEventType.Warning));
    }

    [Fact]
    public void DevTunnelsJsonAotInitializer_ConfiguresSourceGeneratedContractSerialization()
    {
        DevTunnelsJsonAotInitializer.EnsureInitialized();

        JsonSerializerOptions options = TunnelContracts.JsonOptions;
        Assert.DoesNotContain(options.Converters, c => c.GetType() == typeof(JsonStringEnumConverter));
        Assert.Contains(options.Converters, c => c is JsonStringEnumConverter<TunnelAccessControlEntryType>);
        Assert.Contains(options.Converters, c => c is JsonStringEnumConverter<ClusterAvailability>);
        Assert.Contains(options.TypeInfoResolverChain, r => r.GetType().Name == "DevTunnelsContractsJsonContext");

        Tunnel tunnel = new()
        {
            TunnelId = "t123",
            ClusterId = "usw2",
            Name = "aot-test",
            AccessControl = new TunnelAccessControl(
            [
                new TunnelAccessControlEntry
                {
                    Type = TunnelAccessControlEntryType.Anonymous,
                    Scopes = [TunnelAccessScopes.Connect],
                },
            ]),
            Endpoints =
            [
                new TunnelRelayTunnelEndpoint
                {
                    HostId = "host1",
                    HostRelayUri = "wss://usw2.example/relay",
                },
            ],
        };

        string json = JsonSerializer.Serialize(tunnel, options);
        Tunnel? roundTripped = JsonSerializer.Deserialize<Tunnel>(json, options);

        Assert.NotNull(roundTripped);
        Assert.Equal("t123", roundTripped.TunnelId);
        Assert.Equal("aot-test", roundTripped.Name);
        Assert.NotNull(roundTripped.AccessControl);
        Assert.Single(roundTripped.AccessControl.Entries);
        Assert.Equal(TunnelAccessControlEntryType.Anonymous, roundTripped.AccessControl.Entries[0].Type);
        Assert.NotNull(roundTripped.Endpoints);
        Assert.Single(roundTripped.Endpoints);
        Assert.IsType<TunnelRelayTunnelEndpoint>(roundTripped.Endpoints[0]);
    }
}
