using System.Diagnostics;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.Messaging;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Sessions;
using DevTunnelUi.Core.Settings;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.ViewModels.Messages;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels;

public sealed record StartupAutoHostResult(
    int StartedCount,
    int SkippedAlreadyRunningCount,
    bool SkippedNotSignedIn,
    IReadOnlyList<string> Failures);

public sealed class StartupAutoHostCoordinator : IRecipient<NetworkReconnectedMessage>, IDisposable
{
    private readonly IAppSettingsStore settingsStore;
    private readonly IDevTunnelAuthService authService;
    private readonly IDevTunnelManagementService managementService;
    private readonly ITunnelSessionManager sessionManager;
    private readonly IUserModeSshServerManager? userModeSshManager;
    private readonly TraceSourceRingBuffer traceBuffer;
    private readonly IMessenger messenger;

    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HashSet<string> pendingOfflineRetries = new(StringComparer.OrdinalIgnoreCase);
    private bool disposed;

    public StartupAutoHostCoordinator(
        IAppSettingsStore settingsStore,
        IDevTunnelAuthService authService,
        IDevTunnelManagementService managementService,
        ITunnelSessionManager sessionManager,
        TraceSourceRingBuffer traceBuffer,
        IMessenger messenger,
        IUserModeSshServerManager? userModeSshManager = null)
    {
        this.settingsStore = settingsStore;
        this.authService = authService;
        this.managementService = managementService;
        this.sessionManager = sessionManager;
        this.traceBuffer = traceBuffer;
        this.messenger = messenger;
        this.userModeSshManager = userModeSshManager;

        messenger.Register<NetworkReconnectedMessage>(this);
    }

    public int PendingOfflineRetryCount
    {
        get
        {
            lock (pendingOfflineRetries)
            {
                return pendingOfflineRetries.Count;
            }
        }
    }

    public Task<StartupAutoHostResult> RunStartupAutoHostAsync(CancellationToken cancellationToken = default) =>
        RunCoreAsync(onlyKeys: null, cancellationToken);

    public void Receive(NetworkReconnectedMessage message)
    {
        HashSet<string>? keysToRetry = null;
        lock (pendingOfflineRetries)
        {
            if (pendingOfflineRetries.Count > 0)
            {
                keysToRetry = new HashSet<string>(pendingOfflineRetries, StringComparer.OrdinalIgnoreCase);
                pendingOfflineRetries.Clear();
            }
        }

        if (keysToRetry is { Count: > 0 } && !disposed)
        {
            _ = Task.Run(() => RunCoreAsync(keysToRetry, CancellationToken.None));
        }
    }

    private async Task<StartupAutoHostResult> RunCoreAsync(
        HashSet<string>? onlyKeys,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            AppSettings settings = settingsStore.Current;
            PinnedTunnelEntry[] targets = settings.PinnedTunnels
                .Where(p => p.AutoHostOnStartup
                    && !string.IsNullOrWhiteSpace(p.TunnelId)
                    && !string.IsNullOrWhiteSpace(p.ClusterId)
                    && (onlyKeys is null || onlyKeys.Contains(BuildEntryKey(p.TunnelId, p.ClusterId))))
                .ToArray();

            if (targets.Length == 0)
            {
                return new StartupAutoHostResult(0, 0, SkippedNotSignedIn: false, []);
            }

            if (!authService.CurrentAccount.IsSignedIn)
            {
                try
                {
                    await authService.RefreshCurrentAccountAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    traceBuffer.Log(TraceEventType.Warning, "AutoHost", $"Silent sign-in check failed before auto-host: {ex.Message}");
                    if (IsTransientNetworkError(ex))
                    {
                        QueuePendingRetries(targets);
                        return new StartupAutoHostResult(0, 0, SkippedNotSignedIn: false, [$"Offline during startup: {ex.Message}"]);
                    }
                }
            }

            if (!authService.CurrentAccount.IsSignedIn)
            {
                string msg = $"Sign in on the Account page to auto-host {targets.Length} designated tunnel(s).";
                traceBuffer.Log(TraceEventType.Warning, "AutoHost", msg);
                messenger.Send(new BannerMessage(
                    "Auto-host requires sign-in",
                    msg,
                    BannerSeverity.Warning,
                    ShowAccountAction: true));
                return new StartupAutoHostResult(0, 0, SkippedNotSignedIn: true, []);
            }

            int started = 0;
            int skippedRunning = 0;
            List<string> failures = [];

            foreach (PinnedTunnelEntry entry in targets)
            {
                string label = entry.DisplayName ?? $"{entry.TunnelId}.{entry.ClusterId}";
                bool alreadyActive = sessionManager.Sessions.Any(s =>
                    s.Kind == TunnelSessionKind.Host
                    && s.IsActive
                    && string.Equals(s.TunnelId, entry.TunnelId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(s.ClusterId, entry.ClusterId, StringComparison.OrdinalIgnoreCase));

                if (alreadyActive)
                {
                    skippedRunning++;
                    continue;
                }

                try
                {
                    Tunnel? tunnel = await managementService.GetTunnelAsync(
                        entry.TunnelId,
                        entry.ClusterId,
                        includePorts: true,
                        includeAccessControl: true,
                        cancellationToken: cancellationToken).ConfigureAwait(false);

                    if (tunnel is null)
                    {
                        string notFound = $"{label}: tunnel not found or no longer accessible.";
                        traceBuffer.Log(TraceEventType.Warning, "AutoHost", notFound);
                        failures.Add(notFound);
                        continue;
                    }

                    if (IsMachineSshTunnel(settings, entry))
                    {
                        // In UserMode we know the exact loopback port userModeSshManager will bind;
                        // in SystemService mode fail closed across all forwarded ports on the tunnel
                        // so stale pinned DefaultPorts metadata can never bypass an anonymous port ACL.
                        ushort? sshPort = settings.MachineSshHostMode == MachineSshHostMode.UserMode
                            ? settings.UserModeSshPort
                            : null;
                        SshTunnelAccessAssessment assessment = SshTunnelAccessEvaluator.Evaluate(
                            tunnel,
                            activeSshPort: sshPort,
                            isSystemServiceMode: settings.MachineSshHostMode == MachineSshHostMode.SystemService);
                        if (assessment.BlocksSshHosting)
                        {
                            string blocked = $"{label}: skipped SSH auto-host because anonymous access is enabled on this tunnel.";
                            traceBuffer.Log(TraceEventType.Warning, "AutoHost", blocked);
                            failures.Add(blocked);
                            continue;
                        }
                    }

                    if (IsMachineUserModeSshTunnel(settings, entry) && userModeSshManager is { IsSupported: true })
                    {
                        await userModeSshManager.StartAsync(
                            preferredPort: settings.UserModeSshPort,
                            configuredSshdPath: settings.UserModeSshdExecutablePath,
                            cancellationToken: cancellationToken).ConfigureAwait(false);
                    }

                    await sessionManager.StartHostingAsync(tunnel, settings.AutoReconnect, cancellationToken).ConfigureAwait(false);
                    started++;
                    traceBuffer.Log(TraceEventType.Information, "AutoHost", $"Auto-hosted {label}.");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    string failure = $"{label}: {ex.Message}";
                    traceBuffer.Log(TraceEventType.Warning, "AutoHost", $"Auto-host failed for {failure}");
                    failures.Add(failure);

                    if (onlyKeys is null && IsTransientNetworkError(ex))
                    {
                        lock (pendingOfflineRetries)
                        {
                            pendingOfflineRetries.Add(BuildEntryKey(entry.TunnelId, entry.ClusterId));
                        }
                    }
                }
            }

            if (failures.Count > 0)
            {
                string summary = failures.Count == 1
                    ? failures[0]
                    : $"{failures.Count} auto-host tunnel(s) failed: {string.Join("; ", failures.Take(2))}";
                messenger.Send(new BannerMessage("Auto-host warning", summary, BannerSeverity.Warning));
            }

            return new StartupAutoHostResult(started, skippedRunning, SkippedNotSignedIn: false, failures);
        }
        finally
        {
            gate.Release();
        }
    }

    private void QueuePendingRetries(IEnumerable<PinnedTunnelEntry> entries)
    {
        lock (pendingOfflineRetries)
        {
            foreach (PinnedTunnelEntry entry in entries)
            {
                pendingOfflineRetries.Add(BuildEntryKey(entry.TunnelId, entry.ClusterId));
            }
        }
    }

    private static bool IsMachineSshTunnel(AppSettings settings, PinnedTunnelEntry entry) =>
        !string.IsNullOrWhiteSpace(settings.MachineSshTunnelId)
        && string.Equals(settings.MachineSshTunnelId, entry.TunnelId, StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrWhiteSpace(settings.MachineSshClusterId)
            || string.Equals(settings.MachineSshClusterId, entry.ClusterId, StringComparison.OrdinalIgnoreCase));

    private static bool IsMachineUserModeSshTunnel(AppSettings settings, PinnedTunnelEntry entry) =>
        settings.MachineSshHostMode == MachineSshHostMode.UserMode
        && IsMachineSshTunnel(settings, entry);

    private static bool IsTransientNetworkError(Exception ex)
    {
        if (ex is HttpRequestException or SocketException or TimeoutException or IOException)
        {
            return true;
        }

        return ex.InnerException is not null && IsTransientNetworkError(ex.InnerException);
    }

    private static string BuildEntryKey(string tunnelId, string clusterId) =>
        $"{clusterId}:{tunnelId}";

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        messenger.UnregisterAll(this);
        gate.Dispose();
    }
}
