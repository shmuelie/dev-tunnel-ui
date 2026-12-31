using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class UserModeSshServerTests
{
    [Fact]
    public void UserSshdConfigGenerator_BuildsHardenedLoopbackOnlyConfigAndValidatesInputs()
    {
        string cfg = UserSshdConfigGenerator.Generate(new UserSshdConfigOptions(
            Port: 2222,
            HostKeyPath: @"C:\Users\First Last\AppData\Local\DevTunnelUi\ssh\ssh_host_ed25519_key",
            AuthorizedKeysPath: @"C:\Users\First Last\.ssh\authorized_keys",
            PidFilePath: @"C:\Users\First Last\AppData\Local\DevTunnelUi\ssh\sshd.pid"));

        Assert.Contains("Port 2222", cfg);
        Assert.Contains("ListenAddress 127.0.0.1", cfg);
        Assert.Contains("HostKey \"C:/Users/First Last/AppData/Local/DevTunnelUi/ssh/ssh_host_ed25519_key\"", cfg);
        Assert.Contains("AuthorizedKeysFile \"C:/Users/First Last/.ssh/authorized_keys\"", cfg);
        Assert.Contains("PubkeyAuthentication yes", cfg);
        Assert.Contains("PasswordAuthentication no", cfg);
        Assert.Contains("KbdInteractiveAuthentication no", cfg);
        Assert.Contains("PermitRootLogin no", cfg);

        Assert.Throws<ArgumentOutOfRangeException>(() => UserSshdConfigGenerator.Generate(new UserSshdConfigOptions(
            Port: 22,
            HostKeyPath: @"C:\key",
            AuthorizedKeysPath: @"C:\auth",
            PidFilePath: @"C:\pid")));

        Assert.Throws<ArgumentException>(() => UserSshdConfigGenerator.Generate(new UserSshdConfigOptions(
            Port: 2222,
            HostKeyPath: "C:\\bad\npath",
            AuthorizedKeysPath: @"C:\auth",
            PidFilePath: @"C:\pid")));
    }

    [Fact]
    public async Task UserModeSshServerManager_StartsSupervisesLogsAndStopsCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"user-sshd-test-{Guid.NewGuid():N}");
        string authKeys = Path.Combine(tempDir, ".ssh", "authorized_keys");
        try
        {
            TraceSourceRingBuffer trace = new();
            FakeUserSshRunner runner = new();
            UserModeSshServerManager mgr = new(
                trace,
                runner,
                isPortAvailable: _ => true,
                pickPort: p => p,
                workDirectory: Path.Combine(tempDir, "ssh"),
                defaultAuthorizedKeysPath: authKeys,
                startupGraceDelay: TimeSpan.Zero);

            UserModeSshStatus started = await mgr.StartAsync(preferredPort: 2222);
            Assert.True(started.IsRunning);
            Assert.Equal((ushort)2222, started.Port);
            Assert.Equal(1234, started.ProcessId);
            Assert.Equal(1, runner.HostKeyCalls);
            Assert.True(File.Exists(started.ConfigPath));
            Assert.Contains("Server listening on 127.0.0.1 port 2222.", started.RecentLogs);

            // Second start on same port is idempotent.
            UserModeSshStatus idempotent = await mgr.StartAsync(preferredPort: 2222);
            Assert.Equal(1, runner.StartCalls);
            Assert.True(idempotent.IsRunning);

            await mgr.StopAsync();
            Assert.False(mgr.CurrentStatus.IsRunning);
            Assert.True(runner.LastHandle!.Disposed);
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
    public async Task UserModeSshServerManager_HandlesMissingBinaryPortInUseAndImmediateExit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"user-sshd-err-{Guid.NewGuid():N}");
        try
        {
            TraceSourceRingBuffer trace = new();

            // Missing sshd.exe
            FakeUserSshRunner missingRunner = new() { SshdPath = null };
            UserModeSshServerManager missingMgr = new(
                trace,
                missingRunner,
                isPortAvailable: _ => true,
                pickPort: p => p,
                workDirectory: tempDir,
                defaultAuthorizedKeysPath: Path.Combine(tempDir, "authorized_keys"),
                startupGraceDelay: TimeSpan.Zero);

            await Assert.ThrowsAsync<FileNotFoundException>(() => missingMgr.StartAsync(2222));
            Assert.NotNull(missingMgr.CurrentStatus.LastError);

            // Port in use
            FakeUserSshRunner busyRunner = new();
            UserModeSshServerManager busyMgr = new(
                trace,
                busyRunner,
                isPortAvailable: _ => false,
                pickPort: p => p,
                workDirectory: tempDir,
                defaultAuthorizedKeysPath: Path.Combine(tempDir, "authorized_keys"),
                startupGraceDelay: TimeSpan.Zero);

            await Assert.ThrowsAsync<InvalidOperationException>(() => busyMgr.StartAsync(2222));
            Assert.Contains("already in use", busyMgr.CurrentStatus.LastError);

            // Immediate sshd startup exit
            FakeUserSshRunner crashRunner = new() { ExitImmediatelyWithCode = 255, StartupStderr = "Bind to port 2222 failed." };
            UserModeSshServerManager crashMgr = new(
                trace,
                crashRunner,
                isPortAvailable: _ => true,
                pickPort: p => p,
                workDirectory: tempDir,
                defaultAuthorizedKeysPath: Path.Combine(tempDir, "authorized_keys"),
                startupGraceDelay: TimeSpan.Zero);

            await Assert.ThrowsAsync<InvalidOperationException>(() => crashMgr.StartAsync(2222));
            Assert.False(crashMgr.CurrentStatus.IsRunning);
            Assert.Contains("Bind to port 2222 failed.", crashMgr.CurrentStatus.LastError);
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
    public async Task AppSettings_DefaultsUserModeSshSettingsForLegacyJson()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"settings-legacy-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempFile, """{"environment":"production","autoReconnect":true}""");
            JsonAppSettingsStore store = new(tempFile);
            AppSettings loaded = await store.LoadAsync();

            Assert.Equal(MachineSshHostMode.UserMode, loaded.MachineSshHostMode);
            Assert.Equal((ushort)2222, loaded.UserModeSshPort);
            Assert.Null(loaded.UserModeSshdExecutablePath);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task UserModeSshServerManager_NonWindowsPlatform_ReportsUnsupportedWithoutThrowingOnStatus()
    {
        TraceSourceRingBuffer trace = new();
        UserModeSshServerManager mgr = new(
            trace,
            UnsupportedPlatformUserModeSshProcessRunner.Instance,
            isPortAvailable: _ => true,
            pickPort: p => p,
            workDirectory: Path.GetTempPath(),
            defaultAuthorizedKeysPath: Path.Combine(Path.GetTempPath(), "authorized_keys"),
            startupGraceDelay: TimeSpan.Zero,
            isSupported: false);

        Assert.False(mgr.IsSupported);
        Assert.Null(mgr.DetectSshdExecutable());
        Assert.False(mgr.CurrentStatus.IsRunning);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => mgr.StartAsync(2222));
    }

    [Fact]
    public async Task UserModeSshServerManager_ExposesHostKeyFingerprintFromWorkDirectory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"user-sshd-fp-{Guid.NewGuid():N}");
        string sshDir = Path.Combine(tempDir, "ssh");
        Directory.CreateDirectory(sshDir);
        try
        {
            byte[] keyBlob = new byte[32];
            keyBlob[0] = 42;
            string pubLine = $"ssh-ed25519 {Convert.ToBase64String(keyBlob)} user@host";
            string expectedFp = $"SHA256:{Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(keyBlob)).TrimEnd('=')}";
            await File.WriteAllTextAsync(Path.Combine(sshDir, "ssh_host_ed25519_key.pub"), pubLine + Environment.NewLine);

            UserModeSshServerManager mgr = new(
                new TraceSourceRingBuffer(),
                new FakeUserSshRunner(),
                isPortAvailable: _ => true,
                pickPort: p => p,
                workDirectory: sshDir,
                defaultAuthorizedKeysPath: Path.Combine(tempDir, "authorized_keys"),
                startupGraceDelay: TimeSpan.Zero);

            SshHostKeyFingerprint fp = Assert.Single(mgr.CurrentStatus.HostKeyFingerprints!);
            Assert.Equal("ED25519", fp.AlgorithmLabel);
            Assert.Equal(expectedFp, fp.Sha256Fingerprint);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class FakeUserSshRunner : IUserModeSshProcessRunner
    {
        public string? SshdPath { get; set; } = @"C:\Windows\System32\OpenSSH\sshd.exe";
        public int HostKeyCalls { get; private set; }
        public int StartCalls { get; private set; }
        public int? ExitImmediatelyWithCode { get; set; }
        public string StartupStderr { get; set; } = "Server listening on 127.0.0.1 port 2222.";
        public FakeHandle? LastHandle { get; private set; }

        public string? FindSshdExecutable(string? configuredPath = null) =>
            string.IsNullOrWhiteSpace(configuredPath) ? SshdPath : configuredPath;

        public string? FindSshKeygenExecutable() => @"C:\Windows\System32\OpenSSH\ssh-keygen.exe";

        public Task EnsureHostKeyAsync(string hostKeyPath, CancellationToken cancellationToken = default)
        {
            HostKeyCalls++;
            return Task.CompletedTask;
        }

        public Task<IUserModeSshProcessHandle> StartSshdAsync(
            string sshdExecutablePath,
            string configPath,
            Action<string> onStderrLine,
            CancellationToken cancellationToken = default)
        {
            StartCalls++;
            onStderrLine(StartupStderr);
            FakeHandle handle = new(1234, ExitImmediatelyWithCode);
            LastHandle = handle;
            return Task.FromResult<IUserModeSshProcessHandle>(handle);
        }
    }

    private sealed class FakeHandle(int pid, int? immediateExitCode) : IUserModeSshProcessHandle
    {
        public int ProcessId => pid;
        public bool HasExited { get; private set; } = immediateExitCode.HasValue;
        public int? ExitCode { get; private set; } = immediateExitCode;
        public bool Disposed { get; private set; }
        public event EventHandler<int?>? Exited;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            HasExited = true;
            _ = Exited;
            return ValueTask.CompletedTask;
        }
    }
}
