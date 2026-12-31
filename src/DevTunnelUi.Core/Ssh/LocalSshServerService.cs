using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using DevTunnelUi.Core.Settings;

namespace DevTunnelUi.Core.Ssh;

public enum SshdServiceState
{
    NotInstalled,
    Stopped,
    StartPending,
    StopPending,
    Running,
    Paused,
    Unknown,
}

public enum SshdServiceStartType
{
    Unknown,
    Automatic,
    Manual,
    Disabled,
}

public sealed record SshdServiceProbeResult(
    bool Exists,
    SshdServiceState State,
    SshdServiceStartType StartType,
    string? Error = null);

public sealed record LocalUserIdentityInfo(
    string UserName,
    string? DomainQualifiedUserName,
    bool IsLocalAdministrator);

public sealed record LocalSshServerStatus(
    bool IsOpenSshServerInstalled,
    string? SshdExecutablePath,
    SshdServiceState ServiceState,
    SshdServiceStartType ServiceStartType,
    SshdConfigInfo Config,
    bool IsCurrentUserAdministrator,
    string ActiveAuthorizedKeysPath,
    bool ActiveAuthorizedKeysExists,
    IReadOnlyList<string> SuggestedUsernames,
    string SummaryText,
    IReadOnlyList<SshHostKeyFingerprint>? HostKeyFingerprints = null)
{
    public bool IsReadyForSystemHosting =>
        IsOpenSshServerInstalled && ServiceState == SshdServiceState.Running;

    public bool RequiresAdminAuthorizedKeysAcl =>
        IsCurrentUserAdministrator
        && (Config.HasAdminAuthorizedKeysMatch || !Config.ConfigReadable || !Config.ConfigExists);
}

public interface ILocalSshServerService
{
    bool IsSupported => true;
    LocalSshServerStatus Inspect();
    Task<string> AppendStandardUserAuthorizedKeyAsync(string publicKey, CancellationToken cancellationToken = default);
}

public sealed partial class LocalSshServerService : ILocalSshServerService
{
    private const string SshdServiceName = "sshd";

    private readonly Func<string, bool> fileExists;
    private readonly Func<string, string> readAllText;
    private readonly Func<string, SshdServiceProbeResult> queryService;
    private readonly Func<LocalUserIdentityInfo> getIdentity;
    private readonly string programDataPath;
    private readonly string userProfilePath;
    private readonly string[] sshdCandidatePaths;
    private readonly bool isSupported;

    public LocalSshServerService()
        : this(
            File.Exists,
            File.ReadAllText,
            QueryPlatformService,
            DetectCurrentUserIdentity,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            BuildDefaultSshdCandidatePaths(),
            isSupported: OperatingSystem.IsWindows())
    {
    }

    public LocalSshServerService(
        Func<string, bool> fileExists,
        Func<string, string> readAllText,
        Func<string, SshdServiceProbeResult> queryService,
        Func<LocalUserIdentityInfo> getIdentity,
        string programDataPath,
        string userProfilePath,
        string[]? sshdCandidatePaths = null,
        bool isSupported = true)
    {
        this.fileExists = fileExists;
        this.readAllText = readAllText;
        this.queryService = queryService;
        this.getIdentity = getIdentity;
        this.programDataPath = programDataPath;
        this.userProfilePath = userProfilePath;
        this.sshdCandidatePaths = sshdCandidatePaths ?? BuildDefaultSshdCandidatePaths();
        this.isSupported = isSupported;
    }

    public bool IsSupported => isSupported;

    public LocalSshServerStatus Inspect()
    {
        LocalUserIdentityInfo identity = getIdentity();
        List<string> usernames = [];
        if (!string.IsNullOrWhiteSpace(identity.UserName))
        {
            usernames.Add(identity.UserName);
        }

        if (!string.IsNullOrWhiteSpace(identity.DomainQualifiedUserName)
            && !usernames.Contains(identity.DomainQualifiedUserName, StringComparer.OrdinalIgnoreCase))
        {
            usernames.Add(identity.DomainQualifiedUserName);
        }

        if (!isSupported)
        {
            string userKeysPath = Path.Combine(userProfilePath, ".ssh", "authorized_keys");
            SshdConfigInfo defaultConfig = new(
                ConfigPath: "/etc/ssh/sshd_config",
                ConfigExists: false,
                ConfigReadable: false,
                EffectivePort: SshdConfigParser.DefaultPort,
                PubkeyAuthentication: null,
                PasswordAuthentication: null,
                HasAdminAuthorizedKeysMatch: false);

            List<string> unixKeyCandidates = [];
            foreach (string fileName in OpenSshHostKeyFingerprintReader.DefaultHostPublicKeyFileNames)
            {
                unixKeyCandidates.Add(Path.Combine(programDataPath, "ssh", fileName));
                unixKeyCandidates.Add($"/etc/ssh/{fileName}");
            }

            IReadOnlyList<SshHostKeyFingerprint> unixFingerprints = OpenSshHostKeyFingerprintReader.ReadFromFiles(
                unixKeyCandidates,
                fileExists,
                readAllText);

            return new LocalSshServerStatus(
                IsOpenSshServerInstalled: false,
                SshdExecutablePath: null,
                ServiceState: SshdServiceState.Unknown,
                ServiceStartType: SshdServiceStartType.Unknown,
                Config: defaultConfig,
                IsCurrentUserAdministrator: false,
                ActiveAuthorizedKeysPath: userKeysPath,
                ActiveAuthorizedKeysExists: fileExists(userKeysPath),
                SuggestedUsernames: usernames,
                SummaryText: "Local OpenSSH Server management is Windows-only; configure your system sshd directly and host its port via Dev Tunnel.",
                HostKeyFingerprints: unixFingerprints);
        }

        string? sshdPath = sshdCandidatePaths.FirstOrDefault(fileExists);
        SshdServiceProbeResult service = queryService(SshdServiceName);
        bool isInstalled = !string.IsNullOrWhiteSpace(sshdPath) || service.Exists;

        string configPath = Path.Combine(programDataPath, "ssh", "sshd_config");
        SshdConfigInfo config = InspectSshdConfig(configPath);
        IReadOnlyList<SshHostKeyFingerprint> hostKeyFingerprints = InspectHostKeyFingerprints(config);

        bool useAdminKeys = identity.IsLocalAdministrator
            && (config.HasAdminAuthorizedKeysMatch || !config.ConfigReadable || !config.ConfigExists);

        string authorizedKeysPath = useAdminKeys
            ? Path.Combine(programDataPath, "ssh", "administrators_authorized_keys")
            : Path.Combine(userProfilePath, ".ssh", "authorized_keys");
        bool authorizedKeysExists = fileExists(authorizedKeysPath);

        string summary = !isInstalled
            ? "Windows OpenSSH Server (sshd) is not installed."
            : service.State == SshdServiceState.Running
                ? $"Windows OpenSSH Server is running on port {config.EffectivePort} ({service.StartType})."
                : $"Windows OpenSSH Server is installed but {service.State} (Startup: {service.StartType}).";

        return new LocalSshServerStatus(
            IsOpenSshServerInstalled: isInstalled,
            SshdExecutablePath: sshdPath,
            ServiceState: service.Exists ? service.State : SshdServiceState.NotInstalled,
            ServiceStartType: service.Exists ? service.StartType : SshdServiceStartType.Unknown,
            Config: config,
            IsCurrentUserAdministrator: identity.IsLocalAdministrator,
            ActiveAuthorizedKeysPath: authorizedKeysPath,
            ActiveAuthorizedKeysExists: authorizedKeysExists,
            SuggestedUsernames: usernames,
            SummaryText: summary,
            HostKeyFingerprints: hostKeyFingerprints);
    }

    private IReadOnlyList<SshHostKeyFingerprint> InspectHostKeyFingerprints(SshdConfigInfo config)
    {
        List<string> candidatePublicKeyPaths = [];

        if (config.HostKeyPaths is { Count: > 0 })
        {
            foreach (string rawHostKey in config.HostKeyPaths)
            {
                string expanded = rawHostKey
                    .Replace("__PROGRAMDATA__", programDataPath, StringComparison.OrdinalIgnoreCase)
                    .Replace('/', Path.DirectorySeparatorChar);
                string pubPath = expanded.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)
                    ? expanded
                    : $"{expanded}.pub";
                candidatePublicKeyPaths.Add(pubPath);
            }
        }
        else
        {
            string sshDir = Path.Combine(programDataPath, "ssh");
            foreach (string fileName in OpenSshHostKeyFingerprintReader.DefaultHostPublicKeyFileNames)
            {
                candidatePublicKeyPaths.Add(Path.Combine(sshDir, fileName));
            }
        }

        return OpenSshHostKeyFingerprintReader.ReadFromFiles(candidatePublicKeyPaths, fileExists, readAllText);
    }

    public async Task<string> AppendStandardUserAuthorizedKeyAsync(
        string publicKey,
        CancellationToken cancellationToken = default)
    {
        if (!OpenSshPublicKeyValidator.TryValidate(publicKey, out string normalized, out string? error))
        {
            throw new ArgumentException(error ?? "Invalid OpenSSH public key.", nameof(publicKey));
        }

        string sshDir = Path.Combine(userProfilePath, ".ssh");
        SecureFileIO.EnsureDirectory(sshDir, restrictPermissions: true);
        string targetPath = Path.Combine(sshDir, "authorized_keys");

        List<string> lines = [];
        if (File.Exists(targetPath))
        {
            string existing = await File.ReadAllTextAsync(targetPath, cancellationToken).ConfigureAwait(false);
            foreach (string line in existing.Split(["\r\n", "\n"], StringSplitOptions.None))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    lines.Add(line.TrimEnd());
                }
            }
        }

        if (!lines.Contains(normalized, StringComparer.Ordinal))
        {
            lines.Add(normalized);
        }

        string payload = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        await SecureFileIO.WriteAllTextAtomicAsync(
            targetPath,
            payload,
            restrictPermissions: true,
            restrictNewDirectoryPermissions: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return targetPath;
    }

    private SshdConfigInfo InspectSshdConfig(string configPath)
    {
        if (!fileExists(configPath))
        {
            return new SshdConfigInfo(
                ConfigPath: configPath,
                ConfigExists: false,
                ConfigReadable: false,
                EffectivePort: SshdConfigParser.DefaultPort,
                PubkeyAuthentication: null,
                PasswordAuthentication: null,
                HasAdminAuthorizedKeysMatch: false);
        }

        try
        {
            string content = readAllText(configPath);
            return SshdConfigParser.Parse(content, configPath);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return new SshdConfigInfo(
                ConfigPath: configPath,
                ConfigExists: true,
                ConfigReadable: false,
                EffectivePort: SshdConfigParser.DefaultPort,
                PubkeyAuthentication: null,
                PasswordAuthentication: null,
                HasAdminAuthorizedKeysMatch: false,
                ReadError: ex.Message);
        }
    }

    private static string[] BuildDefaultSshdCandidatePaths()
    {
        if (!OperatingSystem.IsWindows())
        {
            return [];
        }

        List<string> paths = [];
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!string.IsNullOrWhiteSpace(system32))
        {
            paths.Add(Path.Combine(system32, "OpenSSH", "sshd.exe"));
        }

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            paths.Add(Path.Combine(programFiles, "OpenSSH", "sshd.exe"));
        }

        return paths.ToArray();
    }

    private static LocalUserIdentityInfo DetectCurrentUserIdentity()
    {
        if (OperatingSystem.IsWindows())
        {
            return DetectWindowsUserIdentity();
        }

        return new LocalUserIdentityInfo(Environment.UserName, null, IsLocalAdministrator: false);
    }

    [SupportedOSPlatform("windows")]
    private static LocalUserIdentityInfo DetectWindowsUserIdentity()
    {
        string userName = Environment.UserName;
        string? domainQualified = null;
        bool isAdmin = false;

        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            domainQualified = identity.Name;
            WindowsPrincipal principal = new(identity);
            isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator)
                || IsSplitTokenAdministrator(identity.Token);
        }
        catch
        {
            // Best-effort identity inspection.
        }

        return new LocalUserIdentityInfo(userName, domainQualified, isAdmin);
    }

    [SupportedOSPlatform("windows")]
    private static unsafe bool IsSplitTokenAdministrator(nint tokenHandle)
    {
        const uint TokenElevationType = 18;
        const uint ElevationTypeFull = 2;
        const uint ElevationTypeLimited = 3;

        uint elevationType = 0;
        uint returnLength = 0;
        if (GetTokenInformation(tokenHandle, TokenElevationType, &elevationType, sizeof(uint), out returnLength))
        {
            return elevationType is ElevationTypeFull or ElevationTypeLimited;
        }

        return false;
    }

    private static SshdServiceProbeResult QueryPlatformService(string serviceName) =>
        OperatingSystem.IsWindows()
            ? QueryWindowsService(serviceName)
            : new SshdServiceProbeResult(false, SshdServiceState.Unknown, SshdServiceStartType.Unknown);

    [SupportedOSPlatform("windows")]
    private static unsafe SshdServiceProbeResult QueryWindowsService(string serviceName)
    {
        const uint ScManagerConnect = 0x0001;
        const uint ServiceQueryConfig = 0x0001;
        const uint ServiceQueryStatus = 0x0004;
        const uint ScStatusProcessInfo = 0;
        const int ErrorServiceDoesNotExist = 1060;

        nint scm = OpenSCManagerW(null, null, ScManagerConnect);
        if (scm == 0)
        {
            return new SshdServiceProbeResult(false, SshdServiceState.Unknown, SshdServiceStartType.Unknown, $"OpenSCManager failed ({Marshal.GetLastPInvokeError()}).");
        }

        try
        {
            nint svc = OpenServiceW(scm, serviceName, ServiceQueryStatus | ServiceQueryConfig);
            if (svc == 0)
            {
                int err = Marshal.GetLastPInvokeError();
                if (err == ErrorServiceDoesNotExist)
                {
                    return new SshdServiceProbeResult(false, SshdServiceState.NotInstalled, SshdServiceStartType.Unknown);
                }

                return new SshdServiceProbeResult(false, SshdServiceState.Unknown, SshdServiceStartType.Unknown, $"OpenService failed ({err}).");
            }

            try
            {
                ServiceStatusProcess statusProcess = default;
                SshdServiceState state = SshdServiceState.Unknown;
                if (QueryServiceStatusEx(
                    svc,
                    ScStatusProcessInfo,
                    &statusProcess,
                    (uint)sizeof(ServiceStatusProcess),
                    out _))
                {
                    state = MapServiceState(statusProcess.CurrentState);
                }

                SshdServiceStartType startType = QueryStartType(svc);
                return new SshdServiceProbeResult(true, state, startType);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static unsafe SshdServiceStartType QueryStartType(nint svc)
    {
        QueryServiceConfigW(svc, null, 0, out uint needed);
        if (needed == 0 || needed > 64 * 1024)
        {
            return SshdServiceStartType.Unknown;
        }

        byte[] buffer = new byte[needed];
        fixed (byte* ptr = buffer)
        {
            if (!QueryServiceConfigW(svc, ptr, needed, out _))
            {
                return SshdServiceStartType.Unknown;
            }

            QueryServiceConfigHeader* header = (QueryServiceConfigHeader*)ptr;
            return header->StartType switch
            {
                2 => SshdServiceStartType.Automatic, // SERVICE_AUTO_START
                3 => SshdServiceStartType.Manual,    // SERVICE_DEMAND_START
                4 => SshdServiceStartType.Disabled,  // SERVICE_DISABLED
                _ => SshdServiceStartType.Unknown,
            };
        }
    }

    private static SshdServiceState MapServiceState(uint currentState) => currentState switch
    {
        1 => SshdServiceState.Stopped,
        2 => SshdServiceState.StartPending,
        3 => SshdServiceState.StopPending,
        4 => SshdServiceState.Running,
        5 or 6 or 7 => SshdServiceState.Paused,
        _ => SshdServiceState.Unknown,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryServiceConfigHeader
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
    }

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenServiceW(nint hSCManager, string lpServiceName, uint dwDesiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryServiceStatusEx(
        nint hService,
        uint infoLevel,
        ServiceStatusProcess* lpBuffer,
        uint cbBufSize,
        out uint pcbBytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryServiceConfigW(
        nint hService,
        void* lpServiceConfig,
        uint cbBufSize,
        out uint pcbBytesNeeded);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint hSCObject);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetTokenInformation(
        nint tokenHandle,
        uint tokenInformationClass,
        void* tokenInformation,
        uint tokenInformationLength,
        out uint returnLength);
}
