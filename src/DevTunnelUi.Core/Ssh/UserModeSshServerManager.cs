using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Settings;

namespace DevTunnelUi.Core.Ssh;

public sealed record UserModeSshStatus(
    bool IsRunning,
    ushort Port,
    int? ProcessId,
    string? SshdExecutablePath,
    string ConfigPath,
    string AuthorizedKeysPath,
    string? LastError,
    IReadOnlyList<string> RecentLogs,
    IReadOnlyList<SshHostKeyFingerprint>? HostKeyFingerprints = null);

public interface IUserModeSshProcessHandle : IAsyncDisposable
{
    int ProcessId { get; }
    bool HasExited { get; }
    int? ExitCode { get; }
    event EventHandler<int?>? Exited;
}

public interface IUserModeSshProcessRunner
{
    string? FindSshdExecutable(string? configuredPath = null);
    string? FindSshKeygenExecutable();
    Task EnsureHostKeyAsync(string hostKeyPath, CancellationToken cancellationToken = default);
    Task<IUserModeSshProcessHandle> StartSshdAsync(
        string sshdExecutablePath,
        string configPath,
        Action<string> onStderrLine,
        CancellationToken cancellationToken = default);
}

public interface IUserModeSshServerManager : IAsyncDisposable
{
    bool IsSupported => true;
    UserModeSshStatus CurrentStatus { get; }
    event EventHandler? StatusChanged;

    string? DetectSshdExecutable(string? configuredPath = null);
    Task<UserModeSshStatus> StartAsync(
        ushort? preferredPort = null,
        string? configuredSshdPath = null,
        string? authorizedKeysPath = null,
        CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}

public sealed class UserModeSshServerManager : IUserModeSshServerManager
{
    private const int MaxLogLines = 30;

    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly IUserModeSshProcessRunner runner;
    private readonly Func<ushort, bool> isPortAvailable;
    private readonly Func<ushort, ushort> pickPort;
    private readonly string workDirectory;
    private readonly string defaultAuthorizedKeysPath;
    private readonly TimeSpan startupGraceDelay;
    private readonly bool isSupported;

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object logSync = new();
    private readonly Queue<string> recentLogs = new();

    private IUserModeSshProcessHandle? activeHandle;
    private ushort activePort;
    private string? activeSshdPath;
    private string activeConfigPath;
    private string activeAuthorizedKeysPath;
    private string? lastError;

    public UserModeSshServerManager(TraceSourceRingBuffer traceBuffer)
        : this(
            traceBuffer,
            CreateDefaultRunner(),
            UserSshdConfigGenerator.IsLoopbackPortAvailable,
            UserSshdConfigGenerator.PickAvailableLoopbackPort,
            UserSshdConfigGenerator.GetDefaultWorkDirectory(),
            UserSshdConfigGenerator.GetDefaultAuthorizedKeysPath(),
            TimeSpan.FromMilliseconds(350),
            isSupported: OperatingSystem.IsWindows())
    {
    }

    internal UserModeSshServerManager(
        TraceSourceRingBuffer traceBuffer,
        IUserModeSshProcessRunner runner,
        Func<ushort, bool> isPortAvailable,
        Func<ushort, ushort> pickPort,
        string workDirectory,
        string defaultAuthorizedKeysPath,
        TimeSpan startupGraceDelay,
        bool isSupported = true)
    {
        this.traceBuffer = traceBuffer;
        this.runner = runner;
        this.isPortAvailable = isPortAvailable;
        this.pickPort = pickPort;
        this.workDirectory = workDirectory;
        this.defaultAuthorizedKeysPath = defaultAuthorizedKeysPath;
        this.startupGraceDelay = startupGraceDelay;
        this.isSupported = isSupported;
        activeConfigPath = Path.Combine(workDirectory, "sshd_config");
        activeAuthorizedKeysPath = defaultAuthorizedKeysPath;
    }

    private static IUserModeSshProcessRunner CreateDefaultRunner() =>
        OperatingSystem.IsWindows()
            ? new WindowsUserModeSshProcessRunner()
            : UnsupportedPlatformUserModeSshProcessRunner.Instance;

    public bool IsSupported => isSupported;

    public event EventHandler? StatusChanged;

    public UserModeSshStatus CurrentStatus
    {
        get
        {
            string hostKeyPublicPath = Path.Combine(workDirectory, "ssh_host_ed25519_key.pub");
            IReadOnlyList<SshHostKeyFingerprint> fingerprints = isSupported
                ? OpenSshHostKeyFingerprintReader.ReadFromFiles([hostKeyPublicPath])
                : [];

            lock (logSync)
            {
                bool running = activeHandle is { HasExited: false };
                return new UserModeSshStatus(
                    IsRunning: running,
                    Port: activePort,
                    ProcessId: running ? activeHandle!.ProcessId : null,
                    SshdExecutablePath: activeSshdPath ?? runner.FindSshdExecutable(),
                    ConfigPath: activeConfigPath,
                    AuthorizedKeysPath: activeAuthorizedKeysPath,
                    LastError: lastError,
                    RecentLogs: recentLogs.ToArray(),
                    HostKeyFingerprints: fingerprints);
            }
        }
    }

    public string? DetectSshdExecutable(string? configuredPath = null) =>
        runner.FindSshdExecutable(configuredPath);

    public async Task<UserModeSshStatus> StartAsync(
        ushort? preferredPort = null,
        string? configuredSshdPath = null,
        string? authorizedKeysPath = null,
        CancellationToken cancellationToken = default)
    {
        if (!isSupported)
        {
            const string unsupported = "User-mode sshd management is only supported on Windows.";
            SetError(unsupported);
            throw new PlatformNotSupportedException(unsupported);
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (activeHandle is { HasExited: false }
                && (preferredPort is null || preferredPort == activePort))
            {
                return CurrentStatus;
            }

            if (activeHandle is not null)
            {
                await StopCoreAsync().ConfigureAwait(false);
            }

            string? sshdPath = runner.FindSshdExecutable(configuredSshdPath);
            if (string.IsNullOrWhiteSpace(sshdPath))
            {
                string msg = string.IsNullOrWhiteSpace(configuredSshdPath)
                    ? "Windows OpenSSH Server (sshd.exe) was not found. Install the OpenSSH Server optional feature or specify a custom sshd.exe path."
                    : $"Configured sshd.exe was not found: {configuredSshdPath}";
                SetError(msg);
                throw new FileNotFoundException(msg);
            }

            ushort chosenPort;
            if (preferredPort is { } explicitPort)
            {
                if (explicitPort < UserSshdConfigGenerator.MinUnprivilegedPort)
                {
                    string msg = $"User-mode sshd requires an unprivileged port ({UserSshdConfigGenerator.MinUnprivilegedPort}–65535).";
                    SetError(msg);
                    throw new ArgumentOutOfRangeException(nameof(preferredPort), msg);
                }

                if (!isPortAvailable(explicitPort))
                {
                    string msg = $"Loopback port 127.0.0.1:{explicitPort} is already in use. Choose another port or stop the conflicting process.";
                    SetError(msg);
                    throw new InvalidOperationException(msg);
                }

                chosenPort = explicitPort;
            }
            else
            {
                chosenPort = pickPort(UserSshdConfigGenerator.DefaultUserModePort);
            }

            Directory.CreateDirectory(workDirectory);
            string hostKeyPath = Path.Combine(workDirectory, "ssh_host_ed25519_key");
            string configPath = Path.Combine(workDirectory, "sshd_config");
            string pidFilePath = Path.Combine(workDirectory, "sshd.pid");
            string effectiveAuthKeys = string.IsNullOrWhiteSpace(authorizedKeysPath)
                ? defaultAuthorizedKeysPath
                : authorizedKeysPath.Trim();

            string? authKeysDir = Path.GetDirectoryName(effectiveAuthKeys);
            if (!string.IsNullOrWhiteSpace(authKeysDir))
            {
                Directory.CreateDirectory(authKeysDir);
            }

            await runner.EnsureHostKeyAsync(hostKeyPath, cancellationToken).ConfigureAwait(false);

            string configContent = UserSshdConfigGenerator.Generate(new UserSshdConfigOptions(
                Port: chosenPort,
                HostKeyPath: hostKeyPath,
                AuthorizedKeysPath: effectiveAuthKeys,
                PidFilePath: pidFilePath));

            await SecureFileIO.WriteAllTextAtomicAsync(
                configPath,
                configContent,
                restrictPermissions: true,
                restrictNewDirectoryPermissions: true,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            lock (logSync)
            {
                recentLogs.Clear();
                lastError = null;
                activePort = chosenPort;
                activeSshdPath = sshdPath;
                activeConfigPath = configPath;
                activeAuthorizedKeysPath = effectiveAuthKeys;
            }

            IUserModeSshProcessHandle handle = await runner.StartSshdAsync(
                sshdPath,
                configPath,
                OnStderrLine,
                cancellationToken).ConfigureAwait(false);

            handle.Exited += OnProcessExited;
            activeHandle = handle;

            if (startupGraceDelay > TimeSpan.Zero)
            {
                await Task.Delay(startupGraceDelay, cancellationToken).ConfigureAwait(false);
            }

            if (handle.HasExited)
            {
                string detail;
                lock (logSync)
                {
                    detail = recentLogs.Count > 0
                        ? string.Join(" | ", recentLogs.TakeLast(3))
                        : $"sshd exited immediately with code {handle.ExitCode}.";
                }

                await StopCoreAsync().ConfigureAwait(false);
                SetError($"User-mode sshd failed to start on 127.0.0.1:{chosenPort}: {detail}");
                throw new InvalidOperationException(lastError);
            }

            traceBuffer.Log(TraceEventType.Information, "UserSshd", $"Started user-mode sshd (PID {handle.ProcessId}) on 127.0.0.1:{chosenPort}.");
            RaiseStatusChanged();
            return CurrentStatus;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private async Task StopCoreAsync()
    {
        IUserModeSshProcessHandle? handle = activeHandle;
        activeHandle = null;
        if (handle is null)
        {
            return;
        }

        handle.Exited -= OnProcessExited;
        int pid = handle.ProcessId;
        try
        {
            await handle.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            traceBuffer.Log(TraceEventType.Warning, "UserSshd", $"Error stopping user-mode sshd (PID {pid}): {ex.Message}");
        }

        traceBuffer.Log(TraceEventType.Information, "UserSshd", $"Stopped user-mode sshd (PID {pid}).");
        RaiseStatusChanged();
    }

    private void OnStderrLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        string trimmed = line.Trim();
        lock (logSync)
        {
            while (recentLogs.Count >= MaxLogLines)
            {
                recentLogs.Dequeue();
            }

            recentLogs.Enqueue(trimmed);
        }

        traceBuffer.Log(TraceEventType.Information, "UserSshd", trimmed);
    }

    private void OnProcessExited(object? sender, int? exitCode)
    {
        if (!ReferenceEquals(sender, activeHandle))
        {
            return;
        }

        lock (logSync)
        {
            lastError = $"User-mode sshd exited unexpectedly (code {exitCode?.ToString() ?? "unknown"}).";
        }

        traceBuffer.Log(TraceEventType.Warning, "UserSshd", lastError);
        RaiseStatusChanged();
    }

    private void SetError(string message)
    {
        lock (logSync)
        {
            lastError = message;
        }

        traceBuffer.Log(TraceEventType.Error, "UserSshd", message);
        RaiseStatusChanged();
    }

    private void RaiseStatusChanged() => StatusChanged?.Invoke(this, EventArgs.Empty);
}

internal sealed class UnsupportedPlatformUserModeSshProcessRunner : IUserModeSshProcessRunner
{
    public static UnsupportedPlatformUserModeSshProcessRunner Instance { get; } = new();

    public string? FindSshdExecutable(string? configuredPath = null) => null;
    public string? FindSshKeygenExecutable() => null;

    public Task EnsureHostKeyAsync(string hostKeyPath, CancellationToken cancellationToken = default) =>
        Task.FromException(new PlatformNotSupportedException("User-mode sshd management is only supported on Windows."));

    public Task<IUserModeSshProcessHandle> StartSshdAsync(
        string sshdExecutablePath,
        string configPath,
        Action<string> onStderrLine,
        CancellationToken cancellationToken = default) =>
        Task.FromException<IUserModeSshProcessHandle>(
            new PlatformNotSupportedException("User-mode sshd management is only supported on Windows."));
}

[SupportedOSPlatform("windows")]
internal sealed partial class WindowsUserModeSshProcessRunner : IUserModeSshProcessRunner
{
    public string? FindSshdExecutable(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string trimmed = configuredPath.Trim().Trim('"');
            return File.Exists(trimmed) ? trimmed : null;
        }

        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(system32))
        {
            string inbox = Path.Combine(system32, "OpenSSH", "sshd.exe");
            if (File.Exists(inbox))
            {
                return inbox;
            }
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            string winGetSshd = Path.Combine(programFiles, "OpenSSH", "sshd.exe");
            if (File.Exists(winGetSshd))
            {
                return winGetSshd;
            }
        }

        return null;
    }

    public string? FindSshKeygenExecutable()
    {
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(system32))
        {
            string inbox = Path.Combine(system32, "OpenSSH", "ssh-keygen.exe");
            if (File.Exists(inbox))
            {
                return inbox;
            }
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            string alt = Path.Combine(programFiles, "OpenSSH", "ssh-keygen.exe");
            if (File.Exists(alt))
            {
                return alt;
            }
        }

        return null;
    }

    public async Task EnsureHostKeyAsync(string hostKeyPath, CancellationToken cancellationToken = default)
    {
        if (File.Exists(hostKeyPath))
        {
            return;
        }

        string? keygen = FindSshKeygenExecutable();
        if (string.IsNullOrWhiteSpace(keygen))
        {
            throw new FileNotFoundException("ssh-keygen.exe was not found; cannot generate a user-mode SSH host key.");
        }

        string? dir = Path.GetDirectoryName(hostKeyPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        ProcessStartInfo psi = new(keygen)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add("ed25519");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(hostKeyPath);
        psi.ArgumentList.Add("-N");
        psi.ArgumentList.Add(string.Empty);
        psi.ArgumentList.Add("-q");

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ssh-keygen.exe.");
        string stderr = await proc.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"ssh-keygen.exe failed ({proc.ExitCode}): {stderr.Trim()}");
        }

        HardenHostKeyPermissions(hostKeyPath);
    }

    public Task<IUserModeSshProcessHandle> StartSshdAsync(
        string sshdExecutablePath,
        string configPath,
        Action<string> onStderrLine,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo psi = new(sshdExecutablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add(configPath);
        psi.ArgumentList.Add("-D");
        psi.ArgumentList.Add("-e");

        Process proc = new()
        {
            StartInfo = psi,
            EnableRaisingEvents = true,
        };

        if (!proc.Start())
        {
            proc.Dispose();
            throw new InvalidOperationException($"Failed to start '{sshdExecutablePath}'.");
        }

        nint jobHandle = CreateKillOnCloseJob();
        if (jobHandle != 0)
        {
            if (!AssignProcessToJobObject(jobHandle, proc.Handle))
            {
                CloseHandle(jobHandle);
                jobHandle = 0;
            }
        }

        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onStderrLine(e.Data);
            }
        };
        proc.BeginErrorReadLine();

        IUserModeSshProcessHandle handle = new WindowsSshdProcessHandle(proc, jobHandle);
        return Task.FromResult(handle);
    }

    private static void HardenHostKeyPermissions(string filePath)
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            if (identity.User is null)
            {
                return;
            }

            FileInfo info = new(filePath);
            FileSecurity security = info.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            foreach (FileSystemAccessRule existing in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                security.RemoveAccessRuleSpecific(existing);
            }

            security.AddAccessRule(new FileSystemAccessRule(
                identity.User,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            info.SetAccessControl(security);
        }
        catch
        {
            // Best-effort owner-only ACL hardening.
        }
    }

    private static unsafe nint CreateKillOnCloseJob()
    {
        const int JobObjectExtendedLimitInformationClass = 9;
        const uint JobObjectLimitKillOnJobClose = 0x00002000;

        nint job = CreateJobObjectW(0, null);
        if (job == 0)
        {
            return 0;
        }

        JobObjectExtendedLimitInformation info = default;
        info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;

        if (!SetInformationJobObject(
            job,
            JobObjectExtendedLimitInformationClass,
            &info,
            (uint)sizeof(JobObjectExtendedLimitInformation)))
        {
            CloseHandle(job);
            return 0;
        }

        return job;
    }

    private sealed class WindowsSshdProcessHandle : IUserModeSshProcessHandle
    {
        private readonly Process process;
        private nint jobHandle;
        private bool disposed;

        public WindowsSshdProcessHandle(Process process, nint jobHandle)
        {
            this.process = process;
            this.jobHandle = jobHandle;
            ProcessId = process.Id;
            process.Exited += (_, _) => Exited?.Invoke(this, TryGetExitCode());
        }

        public int ProcessId { get; }
        public bool HasExited => disposed || process.HasExited;
        public int? ExitCode => TryGetExitCode();
        public event EventHandler<int?>? Exited;

        private int? TryGetExitCode()
        {
            try
            {
                return process.HasExited ? process.ExitCode : null;
            }
            catch
            {
                return null;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using CancellationTokenSource cts = new(TimeSpan.FromSeconds(3));
                    await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Best-effort process termination.
            }
            finally
            {
                process.Dispose();
                if (jobHandle != 0)
                {
                    CloseHandle(jobHandle);
                    jobHandle = 0;
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint lpJobAttributes, string? lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(
        nint hJob,
        int jobObjectInformationClass,
        void* lpJobObjectInformation,
        uint cbJobObjectInformationLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}
