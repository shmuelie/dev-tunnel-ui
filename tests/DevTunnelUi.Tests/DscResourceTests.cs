using System.Text.Json;
using System.Text.Json.Nodes;
using DevTunnelUi.Dsc.Handlers;
using DevTunnelUi.Dsc.Models;
using Shmuelie.Dsc.Hosting;
using Shmuelie.Dsc.Json;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class DscResourceTests
{
    private static DscResourceContext CreateContext(string resourceType, DscExecutionKind kind = DscExecutionKind.Actual) =>
        new(
            resourceType,
            kind,
            (_, _, _) => Task.CompletedTask,
            (_, _, _) => Task.CompletedTask);

    [Fact]
    public async Task SettingsResource_GetTestWhatIfSetExport_PreservesUnrelatedSettingsAndPinnedTunnels()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"dsc-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await File.WriteAllTextAsync(settingsPath, """
                {
                  "theme": "light",
                  "windowBounds": { "x": 100, "y": 200, "width": 1200, "height": 800, "isMaximized": false },
                  "pinnedTunnels": [
                    { "tunnelId": "keep-me", "clusterId": "usw2", "displayName": "Keep", "autoHostOnStartup": true }
                  ]
                }
                """);

            SettingsResourceHandler handler = new();
            JsonElement desired = JsonSerializer.SerializeToElement(
                new DevTunnelUiSettingsProperties
                {
                    ConfigPath = settingsPath,
                    Theme = "dark",
                    StartMinimizedToTray = true,
                    UserModeSshPort = 2244,
                    MachineSshHostMode = "userMode",
                },
                DevTunnelUiDscJsonContext.Default.DevTunnelUiSettingsProperties);

            // Test detects drift.
            DscTestResponse testBefore = await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.False(testBefore.InDesiredState);
            Assert.Contains("theme", testBefore.DifferingProperties!);
            Assert.Contains("startMinimizedToTray", testBefore.DifferingProperties!);
            Assert.Contains("userModeSshPort", testBefore.DifferingProperties!);

            // WhatIf does not modify settings.json.
            DscSetResponse whatIf = await handler.SetAsync(desired, CreateContext(handler.ResourceType, DscExecutionKind.WhatIf), CancellationToken.None);
            Assert.Contains("theme", whatIf.ChangedProperties!);
            Assert.Contains("\"light\"", await File.ReadAllTextAsync(settingsPath));

            // Actual Set updates scalar keys and preserves windowBounds & pinnedTunnels.
            DscSetResponse setResult = await handler.SetAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.Contains("theme", setResult.ChangedProperties!);

            JsonObject persisted = JsonNode.Parse(await File.ReadAllTextAsync(settingsPath))!.AsObject();
            Assert.Equal("dark", persisted["theme"]!.GetValue<string>());
            Assert.Equal(2244, persisted["userModeSshPort"]!.GetValue<int>());
            Assert.Equal(100, persisted["windowBounds"]!["x"]!.GetValue<int>());
            Assert.Equal("keep-me", persisted["pinnedTunnels"]!.AsArray()[0]!["tunnelId"]!.GetValue<string>());

            // Subsequent Test is compliant.
            DscTestResponse testAfter = await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.True(testAfter.InDesiredState);
            Assert.Empty(testAfter.DifferingProperties!);

            // Export emits valid DSC v3 configuration document.
            JsonElement filter = JsonSerializer.SerializeToElement(
                new DevTunnelUiSettingsProperties { ConfigPath = settingsPath },
                DevTunnelUiDscJsonContext.Default.DevTunnelUiSettingsProperties);
            DscConfigurationDocument exported = await handler.ExportAsync(filter, CreateContext(handler.ResourceType), CancellationToken.None);
            DscConfigurationResource exportedRes = Assert.Single(exported.Resources);
            Assert.Equal(SettingsResourceHandler.CanonicalResourceType, exportedRes.Type);

            // Rejects invalid port (< 1024).
            JsonElement invalidPort = JsonSerializer.SerializeToElement(
                new DevTunnelUiSettingsProperties { ConfigPath = settingsPath, UserModeSshPort = 22 },
                DevTunnelUiDscJsonContext.Default.DevTunnelUiSettingsProperties);
            await Assert.ThrowsAsync<DscResourceInputException>(() =>
                handler.TestAsync(invalidPort, CreateContext(handler.ResourceType), CancellationToken.None));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task PinnedTunnelResource_UpsertsTestsExportsAndDeletesWithoutClobberingSiblings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"dsc-pinned-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await File.WriteAllTextAsync(settingsPath, """
                {
                  "theme": "dark",
                  "pinnedTunnels": [
                    { "tunnelId": "sibling", "clusterId": "eus", "displayName": "Sibling", "defaultPorts": [3000], "autoHostOnStartup": false }
                  ]
                }
                """);

            PinnedTunnelResourceHandler handler = new();
            JsonElement desired = JsonSerializer.SerializeToElement(
                new PinnedTunnelProperties
                {
                    ConfigPath = settingsPath,
                    TunnelId = "my-pc",
                    ClusterId = "usw2",
                    DisplayName = "Workstation SSH",
                    DefaultPorts = [2222],
                    AutoHostOnStartup = true,
                },
                DevTunnelUiDscJsonContext.Default.PinnedTunnelProperties);

            // Initially absent.
            DscTestResponse before = await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.False(before.InDesiredState);

            // Set adds entry without touching sibling or theme.
            await handler.SetAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            DscTestResponse after = await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.True(after.InDesiredState);

            // Export returns both sibling and new entry.
            JsonElement filter = JsonSerializer.SerializeToElement(
                new PinnedTunnelProperties { ConfigPath = settingsPath, TunnelId = "_", ClusterId = "_" },
                DevTunnelUiDscJsonContext.Default.PinnedTunnelProperties);
            DscConfigurationDocument exported = await handler.ExportAsync(filter, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.Equal(2, exported.Resources.Count);

            // Delete removes only target entry, keeping sibling & theme intact.
            await handler.DeleteAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            JsonObject persisted = JsonNode.Parse(await File.ReadAllTextAsync(settingsPath))!.AsObject();
            Assert.Equal("dark", persisted["theme"]!.GetValue<string>());
            JsonArray pinned = persisted["pinnedTunnels"]!.AsArray();
            Assert.Single(pinned);
            Assert.Equal("sibling", pinned[0]!["tunnelId"]!.GetValue<string>());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SshHostEntryResource_ManagesBlocksWithoutTouchingUserEntries()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"dsc-ssh-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string sshConfig = Path.Combine(tempDir, "config");

        try
        {
            await File.WriteAllTextAsync(sshConfig, """
                Host custom-box
                    HostName 10.0.0.9
                    User ops
                """);

            SshHostEntryResourceHandler handler = new();
            JsonElement desired = JsonSerializer.SerializeToElement(
                new SshHostEntryProperties
                {
                    ConfigPath = sshConfig,
                    HostAlias = "dt-devbox",
                    HostName = "abc123.usw2",
                    User = "alice",
                    Port = 2222,
                    UseOpenSshTokens = true,
                    ConnectTimeoutSeconds = 45,
                },
                DevTunnelUiDscJsonContext.Default.SshHostEntryProperties);

            Assert.False((await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None)).InDesiredState);

            await handler.SetAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            Assert.True((await handler.TestAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None)).InDesiredState);

            string content = await File.ReadAllTextAsync(sshConfig);
            Assert.Contains("Host custom-box", content);
            Assert.Contains("# BEGIN DevTunnel UI: dt-devbox", content);
            Assert.Contains("ProxyCommand devtunnelui-ssh.exe devtunnel connect %h --port %p --connect-timeout 45", content);

            // Delete removes managed block while preserving custom-box.
            await handler.DeleteAsync(desired, CreateContext(handler.ResourceType), CancellationToken.None);
            string afterDelete = await File.ReadAllTextAsync(sshConfig);
            Assert.Contains("Host custom-box", afterDelete);
            Assert.DoesNotContain("dt-devbox", afterDelete);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task DscSchemasAndCommittedManifests_AreValidAndInSyncWithHost()
    {
        DscResourceHost host = DevTunnelUi.Dsc.Program.CreateHost();

        // All compile-time schemas parse as Draft 2020-12 object schemas.
        foreach (string schemaJson in new[]
                 {
                     DevTunnelUiSettingsProperties.JsonSchema,
                     PinnedTunnelProperties.JsonSchema,
                     SshHostEntryProperties.JsonSchema,
                 })
        {
            using JsonDocument doc = JsonDocument.Parse(schemaJson);
            Assert.Equal("object", doc.RootElement.GetProperty("type").GetString());
            Assert.True(doc.RootElement.TryGetProperty("properties", out _));
        }

        // Verify committed manifests under src/DevTunnelUi.Dsc/Manifests/ match live host export.
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DevTunnelUi.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        string manifestsDir = Path.Combine(dir!.FullName, "src", "DevTunnelUi.Dsc", "Manifests");
        Assert.True(Directory.Exists(manifestsDir), $"Expected manifests directory at '{manifestsDir}'.");

        string tempExport = Path.Combine(Path.GetTempPath(), $"dsc-manifest-check-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempExport);
        try
        {
            int exit = await host.RunAsync(["manifest", "export", "--dir", tempExport]);
            Assert.Equal(0, exit);

            string[] expectedFiles = Directory.GetFiles(tempExport, "*.dsc.resource.json");
            Assert.Equal(3, expectedFiles.Length);

            foreach (string generatedPath in expectedFiles)
            {
                string fileName = Path.GetFileName(generatedPath);
                string committedPath = Path.Combine(manifestsDir, fileName);
                Assert.True(File.Exists(committedPath), $"Missing committed manifest '{fileName}'.");
                Assert.Equal(
                    (await File.ReadAllTextAsync(generatedPath)).Trim(),
                    (await File.ReadAllTextAsync(committedPath)).Trim());
            }
        }
        finally
        {
            Directory.Delete(tempExport, recursive: true);
        }
    }

    [Theory]
    [InlineData("devtunnelui-ssh.exe", true)]
    [InlineData("devtunnelui-ssh", true)]
    [InlineData(@"C:\Users\dev\AppData\Local\Microsoft\WindowsApps\devtunnelui-ssh.exe", true)]
    [InlineData(@"""C:\Users\dev\AppData\Local\Microsoft\WindowsApps\DEVTUNNELUI-SSH.EXE""", true)]
    [InlineData("devtunnelui-dsc.exe", false)]
    [InlineData(@"C:\Users\dev\AppData\Local\Microsoft\WindowsApps\devtunnelui-dsc.exe", false)]
    [InlineData("DevTunnelUi.Dsc.exe", false)]
    [InlineData("", false)]
    public void IsInvokedAsSshProxy_MatchesExpectedAlias(string argv0, bool expected)
    {
        Assert.Equal(expected, DevTunnelUi.Dsc.Program.IsInvokedAsSshProxy([argv0]));
    }

    [Fact]
    public void IsInvokedAsSshProxy_EmptyArgs_ReturnsFalse()
    {
        Assert.False(DevTunnelUi.Dsc.Program.IsInvokedAsSshProxy([]));
    }

    [Fact]
    public void SettingsFilePatcher_BuildMutexName_IsPlatformSafe()
    {
        string name = DevTunnelUi.Dsc.Storage.SettingsFilePatcher.BuildMutexName("/tmp/devtunnelui/settings.json");
        if (OperatingSystem.IsWindows())
        {
            Assert.StartsWith("Local\\DevTunnelUi.Dsc.", name, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("DevTunnelUi.Dsc.", name, StringComparison.Ordinal);
            Assert.DoesNotContain("\\", name, StringComparison.Ordinal);
        }
    }
}
