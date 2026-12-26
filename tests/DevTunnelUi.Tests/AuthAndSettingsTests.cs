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
        if (OperatingSystem.IsWindows())
        {
            Assert.EndsWith(Path.Combine("AppData", "Local", "DevTunnels"), sharedDir, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.EndsWith("DevTunnels", sharedDir, StringComparison.OrdinalIgnoreCase);
        }

        Assert.EndsWith(Path.Combine("DevTunnelUi", "tokens"), isolatedDir, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TokenCachePathResolver_ResolvesPlatformPathsForWindowsMacOsAndLinux()
    {
        // Windows
        TokenCachePathResolver win = new(
            customRootDirectory: null,
            System.Runtime.InteropServices.OSPlatform.Windows,
            _ => null,
            folder => folder == Environment.SpecialFolder.UserProfile ? @"C:\Users\dev" : @"C:\Users\dev\AppData\Local");
        Assert.Equal(Path.Combine(@"C:\Users\dev", "AppData", "Local", "DevTunnels"), win.GetCacheDirectory(true));
        Assert.Equal(Path.Combine(@"C:\Users\dev\AppData\Local", "DevTunnelUi", "tokens"), win.GetCacheDirectory(false));
        Assert.EndsWith(".dpapi", win.GetGitHubTokenFilePath(DevTunnelEnvironment.Production), StringComparison.Ordinal);

        // macOS
        TokenCachePathResolver mac = new(
            customRootDirectory: null,
            System.Runtime.InteropServices.OSPlatform.OSX,
            name => name == "HOME" ? "/Users/dev" : null,
            _ => "/Users/dev");
        Assert.Equal(Path.Combine("/Users/dev", "Library", "Application Support", "DevTunnels"), mac.GetCacheDirectory(true));
        Assert.Equal(Path.Combine("/Users/dev", "Library", "Application Support", "DevTunnelUi", "tokens"), mac.GetCacheDirectory(false));
        Assert.EndsWith(".token", mac.GetGitHubTokenFilePath(DevTunnelEnvironment.Production), StringComparison.Ordinal);

        // Linux with explicit XDG_DATA_HOME
        TokenCachePathResolver linuxXdg = new(
            customRootDirectory: null,
            System.Runtime.InteropServices.OSPlatform.Linux,
            name => name switch
            {
                "XDG_DATA_HOME" => "/var/data/xdg",
                "HOME" => "/home/dev",
                _ => null,
            },
            _ => "/home/dev");
        Assert.Equal(Path.Combine("/var/data/xdg", "DevTunnels"), linuxXdg.GetCacheDirectory(true));
        Assert.Equal(Path.Combine("/var/data/xdg", "DevTunnelUi", "tokens"), linuxXdg.GetCacheDirectory(false));

        // Linux default (~/.local/share)
        TokenCachePathResolver linuxDefault = new(
            customRootDirectory: null,
            System.Runtime.InteropServices.OSPlatform.Linux,
            name => name == "HOME" ? "/home/dev" : null,
            _ => "/home/dev");
        Assert.Equal(Path.Combine("/home/dev", ".local", "share", "DevTunnels"), linuxDefault.GetCacheDirectory(true));
        Assert.Equal(Path.Combine("/home/dev", ".local", "share", "DevTunnelUi", "tokens"), linuxDefault.GetCacheDirectory(false));
        Assert.EndsWith(".token", linuxDefault.GetGitHubTokenFilePath(DevTunnelEnvironment.Staging), StringComparison.Ordinal);
    }

    [Fact]
    public void HeadlessEnvironmentDetector_DetectsSshAndDisplaylessLinux()
    {
        // Local desktops
        Assert.False(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(_ => null, System.Runtime.InteropServices.OSPlatform.Windows));
        Assert.False(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(_ => null, System.Runtime.InteropServices.OSPlatform.OSX));
        Assert.False(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(
            k => k == "DISPLAY" ? ":0" : null,
            System.Runtime.InteropServices.OSPlatform.Linux));
        Assert.False(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(
            k => k == "WAYLAND_DISPLAY" ? "wayland-0" : null,
            System.Runtime.InteropServices.OSPlatform.Linux));

        // Headless Linux without DISPLAY/WAYLAND_DISPLAY
        Assert.True(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(_ => null, System.Runtime.InteropServices.OSPlatform.Linux));

        // SSH session on any OS
        Assert.True(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(
            k => k == "SSH_CONNECTION" ? "1.2.3.4 12345 5.6.7.8 22" : null,
            System.Runtime.InteropServices.OSPlatform.Windows));
        Assert.True(HeadlessEnvironmentDetector.IsHeadlessOrSshSession(
            k => k == "SSH_TTY" ? "/dev/pts/0" : null,
            System.Runtime.InteropServices.OSPlatform.OSX));
    }

    [Fact]
    public void PlatformTokenSecretStore_FailsClosedOnHeadlessLinuxAndSupportsOptInAndKeyring()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"devtunnelui-secret-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string tokenPath = Path.Combine(tempDir, "devtunnelui-github-prod.token");
        byte[] secret = "gho_secret_payload"u8.ToArray();

        try
        {
            // 1. Keyring available: uses OS store and does not write plaintext to disk.
            FakeKeyringBackend keyring = new(isAvailable: true);
            PlatformTokenSecretStore keyringStore = new(System.Runtime.InteropServices.OSPlatform.Linux, keyring);
            keyringStore.Write(tokenPath, secret, allowPlaintextFallback: false);
            Assert.Equal(TokenPersistenceMode.ProtectedOsStore, keyringStore.PersistenceMode);
            Assert.Null(keyringStore.StatusNotice);
            Assert.False(File.Exists(tokenPath));
            Assert.Equal(secret, keyringStore.TryRead(tokenPath, allowPlaintextFallback: false));
            keyringStore.Delete(tokenPath);
            Assert.Null(keyringStore.TryRead(tokenPath, allowPlaintextFallback: false));

            // 2. Headless Linux (no keyring), fail-closed default: in-memory only, no file on disk.
            PlatformTokenSecretStore headlessStore = new(System.Runtime.InteropServices.OSPlatform.Linux, new FakeKeyringBackend(isAvailable: false));
            headlessStore.Write(tokenPath, secret, allowPlaintextFallback: false);
            Assert.Equal(TokenPersistenceMode.InMemoryOnly, headlessStore.PersistenceMode);
            Assert.NotNull(headlessStore.StatusNotice);
            Assert.False(File.Exists(tokenPath));
            Assert.Equal(secret, headlessStore.TryRead(tokenPath, allowPlaintextFallback: false));

            // Fresh instance without opt-in sees nothing.
            PlatformTokenSecretStore freshHeadless = new(System.Runtime.InteropServices.OSPlatform.Linux, new FakeKeyringBackend(isAvailable: false));
            Assert.Null(freshHeadless.TryRead(tokenPath, allowPlaintextFallback: false));

            // 3. Headless Linux explicit opt-in: writes file (0600 on Unix) and persists across instances.
            headlessStore.Write(tokenPath, secret, allowPlaintextFallback: true);
            Assert.Equal(TokenPersistenceMode.PlaintextFileOptIn, headlessStore.PersistenceMode);
            Assert.True(File.Exists(tokenPath));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(tokenPath));
            }

            // Fresh instance ignores plaintext file unless opt-in is enabled.
            Assert.Null(freshHeadless.TryRead(tokenPath, allowPlaintextFallback: false));
            Assert.Equal(secret, freshHeadless.TryRead(tokenPath, allowPlaintextFallback: true));

            headlessStore.Delete(tokenPath);
            Assert.False(File.Exists(tokenPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DevTunnelAuthService_HeadlessSession_PrefersDeviceCodeWithoutBrowserLaunch()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"devtunnelui-headless-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            TraceSourceRingBuffer trace = new();
            DevTunnelAuthService auth = new(
                new NullWindowHandleProvider(),
                new TokenCachePathResolver(tempDir),
                trace,
                isHeadlessSession: () => true);

            // When headless and deviceCodeCallback is null, skips WAM/browser and goes directly to device-code validation.
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                auth.SignInMicrosoftAsync(deviceCodeCallback: null, preferDeviceCode: false));
            Assert.Contains("Device code sign-in requires a callback handler", ex.Message);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class FakeKeyringBackend(bool isAvailable) : IOsKeyringBackend
    {
        private readonly Dictionary<string, byte[]> items = new(StringComparer.Ordinal);
        public bool IsAvailable { get; } = isAvailable;
        public byte[]? TryRead(string key) => items.TryGetValue(key, out byte[]? val) ? val : null;
        public bool TryWrite(string key, byte[] plaintext)
        {
            if (!IsAvailable) return false;
            items[key] = [.. plaintext];
            return true;
        }
        public void Delete(string key) => items.Remove(key);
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
                Theme = AppThemePreference.Dark,
                ShareCliTokenCache = false,
                StartMinimizedToTray = true,
                WindowBounds = new WindowBoundsState(120, 80, 1280, 820, IsMaximized: true),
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
            Assert.Contains("\"theme\": \"Dark\"", rawJson);

            JsonAppSettingsStore reloadedStore = new(tempFile);
            AppSettings reloaded = await reloadedStore.LoadAsync();
            Assert.Equal(DevTunnelEnvironment.Staging, reloaded.Environment);
            Assert.Equal(AppThemePreference.Dark, reloaded.Theme);
            Assert.Equal(new WindowBoundsState(120, 80, 1280, 820, IsMaximized: true), reloaded.WindowBounds);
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

    [Fact]
    public void WindowBoundsCalculator_PreservesVisibleBoundsAndRecoversOffScreenWindows()
    {
        DisplayWorkArea primary = new(0, 0, 1920, 1040);
        DisplayWorkArea secondary = new(1920, 0, 1920, 1040);

        // Null or invalid bounds return null (use default sizing)
        Assert.Null(WindowBoundsCalculator.ResolveRestoredBounds(null, [primary]));
        Assert.Null(WindowBoundsCalculator.ResolveRestoredBounds(new WindowBoundsState(0, 0, 0, 800, false), [primary]));
        Assert.Null(WindowBoundsCalculator.ResolveRestoredBounds(new WindowBoundsState(100, 100, 1000, 700, false), []));

        // Visible on secondary display: preserved exactly
        WindowBoundsState onSecondary = new(2100, 120, 1200, 760, IsMaximized: false);
        WindowBoundsState? restoredSecondary = WindowBoundsCalculator.ResolveRestoredBounds(onSecondary, [primary, secondary]);
        Assert.Equal(onSecondary, restoredSecondary);

        // Secondary monitor disconnected: off-screen bounds are clamped and centered on primary
        WindowBoundsState? recovered = WindowBoundsCalculator.ResolveRestoredBounds(onSecondary, [primary]);
        Assert.NotNull(recovered);
        Assert.Equal(360, recovered.X);
        Assert.Equal(140, recovered.Y);
        Assert.Equal(1200, recovered.Width);
        Assert.Equal(760, recovered.Height);

        // Oversized window with title bar above work area: clamped to display size and visible top
        WindowBoundsState oversized = new(50, -200, 2600, 1400, IsMaximized: true);
        WindowBoundsState? clamped = WindowBoundsCalculator.ResolveRestoredBounds(oversized, [primary]);
        Assert.NotNull(clamped);
        Assert.Equal(0, clamped.Y);
        Assert.Equal(1920, clamped.Width);
        Assert.Equal(1040, clamped.Height);
        Assert.True(clamped.IsMaximized);
    }
}
