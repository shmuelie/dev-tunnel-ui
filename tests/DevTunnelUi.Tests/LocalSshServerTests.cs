using DevTunnelUi.Core.Ssh;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class LocalSshServerTests
{
    private const string SampleEd25519Key =
        "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIMockKeyDataForUnitTestingOnly1234567890abcd dev@laptop";

    [Fact]
    public void SshdConfigParser_ParsesCustomPortAuthSettingsCommentsAndAdminMatch()
    {
        const string config = """
            # Commented out port should be ignored
            # Port 2200
            Port 2222 # inline comment
            PubkeyAuthentication yes
            PasswordAuthentication no

            Match Group administrators
                AuthorizedKeysFile __PROGRAMDATA__/ssh/administrators_authorized_keys
                Port 9999
            """;

        SshdConfigInfo info = SshdConfigParser.Parse(config, @"C:\ProgramData\ssh\sshd_config");

        Assert.True(info.ConfigExists);
        Assert.True(info.ConfigReadable);
        Assert.Equal((ushort)2222, info.EffectivePort);
        Assert.True(info.PubkeyAuthentication);
        Assert.False(info.PasswordAuthentication);
        Assert.True(info.HasAdminAuthorizedKeysMatch);
    }

    [Fact]
    public void SshdConfigParser_DefaultsToPort22WhenUnset()
    {
        SshdConfigInfo info = SshdConfigParser.Parse("# empty config\n", @"C:\ProgramData\ssh\sshd_config");
        Assert.Equal((ushort)22, info.EffectivePort);
        Assert.Null(info.PubkeyAuthentication);
        Assert.Null(info.PasswordAuthentication);
        Assert.False(info.HasAdminAuthorizedKeysMatch);
    }

    [Fact]
    public void OpenSshPublicKeyValidator_AcceptsValidKeysAndRejectsInjectionOrMalformedInput()
    {
        Assert.True(OpenSshPublicKeyValidator.TryValidate($"  {SampleEd25519Key}  ", out string normalized, out string? err));
        Assert.Null(err);
        Assert.Equal(SampleEd25519Key, normalized);

        Assert.False(OpenSshPublicKeyValidator.TryValidate("", out _, out _));
        Assert.False(OpenSshPublicKeyValidator.TryValidate($"{SampleEd25519Key}\nsecond-line", out _, out string? multiErr));
        Assert.Contains("single line", multiErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(OpenSshPublicKeyValidator.TryValidate("ssh-dss AAAAC3NzaC1lZDI1NTE5AAAAIMockKeyData1234567890", out _, out string? typeErr));
        Assert.Contains("Unsupported", typeErr, StringComparison.OrdinalIgnoreCase);

        Assert.False(OpenSshPublicKeyValidator.TryValidate("ssh-ed25519 !!!not-base64!!!", out _, out string? b64Err));
        Assert.Contains("Base64", b64Err, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LocalSshSetupCommandBuilder_GeneratesExpectedCommandsAndEncodesAdminKeySafely()
    {
        Assert.Contains("OpenSSH.Server~~~~0.0.1.0", LocalSshSetupCommandBuilder.BuildInstallOpenSshServerCommand());
        Assert.Contains("Set-Service -Name sshd -StartupType Automatic", LocalSshSetupCommandBuilder.BuildEnableAndStartSshdCommand());
        Assert.Contains("Start-Service -Name sshd", LocalSshSetupCommandBuilder.BuildEnableAndStartSshdCommand());
        Assert.Contains("icacls.exe", LocalSshSetupCommandBuilder.BuildHardenAdminAuthorizedKeysAclCommand());

        string keyWithMetachars = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIMockKeyDataForUnitTestingOnly1234567890abcd user;calc.exe";
        string adminCmd = LocalSshSetupCommandBuilder.BuildAppendAdminAuthorizedKeyCommand(keyWithMetachars);
        Assert.Contains("FromBase64String(", adminCmd);
        Assert.DoesNotContain("calc.exe", adminCmd);
        Assert.Contains("icacls.exe", adminCmd);

        Assert.Throws<ArgumentException>(() => LocalSshSetupCommandBuilder.BuildAppendAdminAuthorizedKeyCommand("invalid-key"));
    }

    [Fact]
    public void LocalSshServerService_InspectsAdminAndStandardUserStatesAndHandlesUnreadableConfig()
    {
        string sshdExe = Path.Combine(@"C:\Windows", "System32", "OpenSSH", "sshd.exe");
        string cfgPath = Path.Combine(@"C:\ProgramData", "ssh", "sshd_config");
        string adminKeysPath = Path.Combine(@"C:\ProgramData", "ssh", "administrators_authorized_keys");
        string userKeysPath = Path.Combine(@"C:\Users\alice", ".ssh", "authorized_keys");

        // Admin user with running sshd and Match Group administrators.
        LocalSshServerService adminSvc = new(
            fileExists: p => string.Equals(p, sshdExe, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(p, cfgPath, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(p, adminKeysPath, StringComparison.OrdinalIgnoreCase),
            readAllText: _ => """
                Port 2202
                Match Group administrators
                    AuthorizedKeysFile __PROGRAMDATA__/ssh/administrators_authorized_keys
                """,
            queryService: _ => new SshdServiceProbeResult(true, SshdServiceState.Running, SshdServiceStartType.Automatic),
            getIdentity: () => new LocalUserIdentityInfo("alice", @"CONTOSO\alice", IsLocalAdministrator: true),
            programDataPath: @"C:\ProgramData",
            userProfilePath: @"C:\Users\alice",
            sshdCandidatePaths: [sshdExe]);

        LocalSshServerStatus adminStatus = adminSvc.Inspect();
        Assert.True(adminStatus.IsOpenSshServerInstalled);
        Assert.True(adminStatus.IsReadyForSystemHosting);
        Assert.Equal((ushort)2202, adminStatus.Config.EffectivePort);
        Assert.True(adminStatus.RequiresAdminAuthorizedKeysAcl);
        Assert.Equal(adminKeysPath, adminStatus.ActiveAuthorizedKeysPath);
        Assert.True(adminStatus.ActiveAuthorizedKeysExists);
        Assert.Equal(["alice", @"CONTOSO\alice"], adminStatus.SuggestedUsernames);

        // Standard user with unreadable sshd_config falls back gracefully to port 22 and user authorized_keys.
        LocalSshServerService standardSvc = new(
            fileExists: p => string.Equals(p, sshdExe, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(p, cfgPath, StringComparison.OrdinalIgnoreCase),
            readAllText: _ => throw new UnauthorizedAccessException("Access denied"),
            queryService: _ => new SshdServiceProbeResult(true, SshdServiceState.Stopped, SshdServiceStartType.Manual),
            getIdentity: () => new LocalUserIdentityInfo("alice", null, IsLocalAdministrator: false),
            programDataPath: @"C:\ProgramData",
            userProfilePath: @"C:\Users\alice",
            sshdCandidatePaths: [sshdExe]);

        LocalSshServerStatus stdStatus = standardSvc.Inspect();
        Assert.True(stdStatus.IsOpenSshServerInstalled);
        Assert.False(stdStatus.IsReadyForSystemHosting);
        Assert.False(stdStatus.Config.ConfigReadable);
        Assert.Equal((ushort)22, stdStatus.Config.EffectivePort);
        Assert.False(stdStatus.RequiresAdminAuthorizedKeysAcl);
        Assert.Equal(userKeysPath, stdStatus.ActiveAuthorizedKeysPath);
        Assert.False(stdStatus.ActiveAuthorizedKeysExists);

        // Not installed state.
        LocalSshServerService missingSvc = new(
            fileExists: _ => false,
            readAllText: _ => string.Empty,
            queryService: _ => new SshdServiceProbeResult(false, SshdServiceState.NotInstalled, SshdServiceStartType.Unknown),
            getIdentity: () => new LocalUserIdentityInfo("bob", null, IsLocalAdministrator: false),
            programDataPath: @"C:\ProgramData",
            userProfilePath: @"C:\Users\bob",
            sshdCandidatePaths: [sshdExe]);

        LocalSshServerStatus missingStatus = missingSvc.Inspect();
        Assert.False(missingStatus.IsOpenSshServerInstalled);
        Assert.Equal(SshdServiceState.NotInstalled, missingStatus.ServiceState);
    }

    [Fact]
    public async Task LocalSshServerService_AppendsStandardUserAuthorizedKeyAtomicallyWithoutDuplicates()
    {
        string tempProfile = Path.Combine(Path.GetTempPath(), $"sshd-keys-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempProfile);
        try
        {
            LocalSshServerService svc = new(
                fileExists: File.Exists,
                readAllText: File.ReadAllText,
                queryService: _ => new SshdServiceProbeResult(false, SshdServiceState.NotInstalled, SshdServiceStartType.Unknown),
                getIdentity: () => new LocalUserIdentityInfo("alice", null, IsLocalAdministrator: false),
                programDataPath: tempProfile,
                userProfilePath: tempProfile);

            string path = await svc.AppendStandardUserAuthorizedKeyAsync(SampleEd25519Key);
            await svc.AppendStandardUserAuthorizedKeyAsync(SampleEd25519Key);

            string[] lines = await File.ReadAllLinesAsync(path);
            Assert.Single(lines);
            Assert.Equal(SampleEd25519Key, lines[0]);
        }
        finally
        {
            Directory.Delete(tempProfile, recursive: true);
        }
    }

    [Fact]
    public void LocalSshServerService_LiveInspectionDoesNotThrowWithoutElevation()
    {
        LocalSshServerService live = new();
        LocalSshServerStatus status = live.Inspect();
        Assert.True(status.Config.EffectivePort > 0);
        Assert.NotEmpty(status.ActiveAuthorizedKeysPath);
        Assert.NotEmpty(status.SummaryText);
    }

    [Fact]
    public void LocalSshServerService_NonWindowsPlatform_ReturnsGracefulUnsupportedStatus()
    {
        LocalSshServerService unixSvc = new(
            fileExists: _ => false,
            readAllText: _ => throw new InvalidOperationException("Should not read Windows sshd_config on Unix."),
            queryService: _ => throw new InvalidOperationException("Should not query Windows SCM on Unix."),
            getIdentity: () => new LocalUserIdentityInfo("dev", null, IsLocalAdministrator: false),
            programDataPath: "/etc",
            userProfilePath: "/home/dev",
            sshdCandidatePaths: [],
            isSupported: false);

        Assert.False(unixSvc.IsSupported);
        LocalSshServerStatus status = unixSvc.Inspect();
        Assert.False(status.IsOpenSshServerInstalled);
        Assert.False(status.IsReadyForSystemHosting);
        Assert.Equal(Path.Combine("/home/dev", ".ssh", "authorized_keys"), status.ActiveAuthorizedKeysPath);
        Assert.Contains("Windows-only", status.SummaryText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OpenSshHostKeyFingerprintReader_ComputesExactSha256AndHandlesCustomHostKeyPaths()
    {
        // Known 32-byte key blob -> verify exact OpenSSH SHA256:<unpadded-base64> format.
        byte[] rawBlob = new byte[32];
        for (int i = 0; i < rawBlob.Length; i++)
        {
            rawBlob[i] = (byte)(i + 1);
        }

        string b64Blob = Convert.ToBase64String(rawBlob);
        string expectedFp = $"SHA256:{Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(rawBlob)).TrimEnd('=')}";

        Assert.True(OpenSshHostKeyFingerprintReader.TryParsePublicKeyLine(
            $"ssh-ed25519 {b64Blob} host@pc",
            @"C:\ProgramData\ssh\ssh_host_ed25519_key.pub",
            out SshHostKeyFingerprint? fp));
        Assert.NotNull(fp);
        Assert.Equal("ED25519", fp!.AlgorithmLabel);
        Assert.Equal(expectedFp, fp.Sha256Fingerprint);
        Assert.DoesNotContain("=", fp.Sha256Fingerprint);
        Assert.Equal($"ED25519  {expectedFp}", fp.DisplayLine);

        // Reject comments, malformed base64, and unsupported key types.
        Assert.False(OpenSshHostKeyFingerprintReader.TryParsePublicKeyLine("# comment", "a.pub", out _));
        Assert.False(OpenSshHostKeyFingerprintReader.TryParsePublicKeyLine("ssh-ed25519 !!!invalid!!!", "a.pub", out _));
        Assert.False(OpenSshHostKeyFingerprintReader.TryParsePublicKeyLine($"ssh-dss {b64Blob}", "a.pub", out _));

        // Verify SshdConfigParser extracts HostKey and LocalSshServerService expands __PROGRAMDATA__.
        string customPub = Path.Combine(@"C:\ProgramData", "ssh", "custom_ed25519_key.pub");
        string cfgPath = Path.Combine(@"C:\ProgramData", "ssh", "sshd_config");
        LocalSshServerService svc = new(
            fileExists: p => string.Equals(p, cfgPath, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(p, customPub, StringComparison.OrdinalIgnoreCase),
            readAllText: p => string.Equals(p, cfgPath, StringComparison.OrdinalIgnoreCase)
                ? "HostKey __PROGRAMDATA__/ssh/custom_ed25519_key\n"
                : $"ssh-ed25519 {b64Blob} custom-host\n",
            queryService: _ => new SshdServiceProbeResult(true, SshdServiceState.Running, SshdServiceStartType.Automatic),
            getIdentity: () => new LocalUserIdentityInfo("alice", null, IsLocalAdministrator: false),
            programDataPath: @"C:\ProgramData",
            userProfilePath: @"C:\Users\alice",
            sshdCandidatePaths: []);

        LocalSshServerStatus status = svc.Inspect();
        SshHostKeyFingerprint detected = Assert.Single(status.HostKeyFingerprints!);
        Assert.Equal(expectedFp, detected.Sha256Fingerprint);
        Assert.Equal(customPub, detected.SourcePath);
    }
}
