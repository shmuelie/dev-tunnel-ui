using System.Diagnostics;
using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Sessions;
using Microsoft.DevTunnels.Connections;
using Microsoft.DevTunnels.Contracts;
using Microsoft.DevTunnels.Management;

namespace DevTunnelUi.Core.Ssh;

public sealed record DtsshProxyOptions(
    string TunnelTarget,
    ushort Port,
    TimeSpan ConnectTimeout,
    string? AccessToken,
    bool ShowHelp = false,
    bool ShowVersion = false)
{
    public const int DefaultConnectTimeoutSeconds = 30;

    public static bool TryParse(
        string[] args,
        out DtsshProxyOptions? options,
        out string? error)
    {
        options = null;
        error = null;

        if (args is null || args.Length == 0)
        {
            error = "Missing arguments. Usage: devtunnelui-ssh devtunnel connect <tunnel> [-p|--port <port>] [--connect-timeout <seconds>]";
            return false;
        }

        if (args.Length == 1 && args[0] is "-h" or "--help" or "help")
        {
            options = new DtsshProxyOptions(string.Empty, 22, TimeSpan.FromSeconds(DefaultConnectTimeoutSeconds), null, ShowHelp: true);
            return true;
        }

        if (args.Length == 1 && args[0] is "-v" or "--version")
        {
            options = new DtsshProxyOptions(string.Empty, 22, TimeSpan.FromSeconds(DefaultConnectTimeoutSeconds), null, ShowVersion: true);
            return true;
        }

        int index = 0;
        if (string.Equals(args[index], "devtunnel", StringComparison.OrdinalIgnoreCase))
        {
            index++;
        }

        if (index >= args.Length || !string.Equals(args[index], "connect", StringComparison.OrdinalIgnoreCase))
        {
            error = "Expected 'devtunnel connect <tunnel>'.";
            return false;
        }

        index++;

        string? target = null;
        ushort port = 22;
        int timeoutSeconds = DefaultConnectTimeoutSeconds;
        string? accessToken = null;

        while (index < args.Length)
        {
            string arg = args[index++];
            switch (arg)
            {
                case "-h":
                case "--help":
                    options = new DtsshProxyOptions(string.Empty, 22, TimeSpan.FromSeconds(DefaultConnectTimeoutSeconds), null, ShowHelp: true);
                    return true;

                case "-p":
                case "--port":
                    if (index >= args.Length || !ushort.TryParse(args[index++], out ushort parsedPort) || parsedPort == 0)
                    {
                        error = "Invalid or missing port number (expected 1-65535).";
                        return false;
                    }

                    port = parsedPort;
                    break;

                case "--connect-timeout":
                    if (index >= args.Length
                        || !int.TryParse(args[index++], out int parsedTimeout)
                        || parsedTimeout < DtsshService.MinConnectTimeoutSeconds
                        || parsedTimeout > DtsshService.MaxConnectTimeoutSeconds)
                    {
                        error = $"Invalid --connect-timeout (expected {DtsshService.MinConnectTimeoutSeconds}-{DtsshService.MaxConnectTimeoutSeconds} seconds).";
                        return false;
                    }

                    timeoutSeconds = parsedTimeout;
                    break;

                case "--access-token":
                case "-t":
                    if (index >= args.Length || string.IsNullOrWhiteSpace(args[index]))
                    {
                        error = "Missing value for --access-token.";
                        return false;
                    }

                    accessToken = args[index++].Trim();
                    break;

                default:
                    if (arg.StartsWith("--port=", StringComparison.Ordinal))
                    {
                        string val = arg["--port=".Length..];
                        if (!ushort.TryParse(val, out ushort eqPort) || eqPort == 0)
                        {
                            error = "Invalid port number (expected 1-65535).";
                            return false;
                        }

                        port = eqPort;
                    }
                    else if (arg.StartsWith("--connect-timeout=", StringComparison.Ordinal))
                    {
                        string val = arg["--connect-timeout=".Length..];
                        if (!int.TryParse(val, out int eqTimeout)
                            || eqTimeout < DtsshService.MinConnectTimeoutSeconds
                            || eqTimeout > DtsshService.MaxConnectTimeoutSeconds)
                        {
                            error = $"Invalid --connect-timeout (expected {DtsshService.MinConnectTimeoutSeconds}-{DtsshService.MaxConnectTimeoutSeconds} seconds).";
                            return false;
                        }

                        timeoutSeconds = eqTimeout;
                    }
                    else if (arg.StartsWith('-'))
                    {
                        error = $"Unknown option '{arg}'.";
                        return false;
                    }
                    else if (target is null)
                    {
                        target = arg.Trim();
                    }
                    else
                    {
                        error = $"Unexpected positional argument '{arg}'.";
                        return false;
                    }

                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(target))
        {
            error = "Missing tunnel target (<tunnelId>.<clusterId> or global tunnel name).";
            return false;
        }

        options = new DtsshProxyOptions(target, port, TimeSpan.FromSeconds(timeoutSeconds), accessToken);
        return true;
    }

    public (string TunnelIdOrName, string? ClusterId) SplitTarget()
    {
        int dot = TunnelTarget.LastIndexOf('.');
        if (dot > 0 && dot < TunnelTarget.Length - 1)
        {
            return (TunnelTarget[..dot], TunnelTarget[(dot + 1)..]);
        }

        return (TunnelTarget, null);
    }
}

public sealed class DtsshProxyBridge
{
    private readonly IDevTunnelManagementService managementService;
    private readonly ITunnelManagementClientFactory managementClientFactory;
    private readonly ITunnelConnectionFactory connectionFactory;
    private readonly TraceSourceRingBuffer traceBuffer;

    public DtsshProxyBridge(
        IDevTunnelManagementService managementService,
        ITunnelManagementClientFactory managementClientFactory,
        ITunnelConnectionFactory connectionFactory,
        TraceSourceRingBuffer traceBuffer)
    {
        this.managementService = managementService;
        this.managementClientFactory = managementClientFactory;
        this.connectionFactory = connectionFactory;
        this.traceBuffer = traceBuffer;
    }

    public async Task RunAsync(
        DtsshProxyOptions options,
        Stream standardInput,
        Stream standardOutput,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(standardInput);
        ArgumentNullException.ThrowIfNull(standardOutput);

        using CancellationTokenSource connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(options.ConnectTimeout);

        (string tunnelIdOrName, string? clusterId) = options.SplitTarget();
        string[]? scopes = string.IsNullOrWhiteSpace(options.AccessToken)
            ? [TunnelAccessScopes.Connect]
            : null;

        Tunnel? tunnel = await managementService.GetTunnelAsync(
            tunnelIdOrName,
            clusterId,
            includePorts: true,
            includeAccessControl: false,
            tokenScopes: scopes,
            cancellationToken: connectCts.Token).ConfigureAwait(false);

        if (tunnel is null)
        {
            throw new InvalidOperationException($"Tunnel '{options.TunnelTarget}' was not found or is not accessible.");
        }

        if (!string.IsNullOrWhiteSpace(options.AccessToken))
        {
            tunnel.AccessTokens ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            tunnel.AccessTokens[TunnelAccessScopes.Connect] = options.AccessToken;
        }

        await using ITunnelManagementClient mgmtClient = managementClientFactory.CreateClient();
        await using ITunnelClient client = connectionFactory.CreateClient(mgmtClient, traceBuffer.TraceSource);
        client.AcceptLocalConnectionsForForwardedPorts = false;

        if (client is TunnelConnection conn)
        {
            conn.RetryingTunnelConnection += (_, e) =>
            {
                if (TunnelSessionManager.IsNonTransientConnectException(e.Exception)
                    || e.AttemptNumber >= TunnelSessionManager.MaxInitialConnectRetryAttempts)
                {
                    e.Retry = false;
                }
            };
        }

        TunnelConnectionOptions connOptions = new()
        {
            EnableReconnect = false,
            EnableRetry = true,
        };

        await client.ConnectAsync(tunnel, connOptions, connectCts.Token).ConfigureAwait(false);
        await client.WaitForForwardedPortAsync(options.Port, connectCts.Token).ConfigureAwait(false);

        Stream? tunnelStream = await client.ConnectToForwardedPortAsync(options.Port, connectCts.Token).ConfigureAwait(false);
        if (tunnelStream is null)
        {
            throw new IOException($"Port {options.Port} is not forwarded on tunnel '{options.TunnelTarget}'.");
        }

        await using (tunnelStream.ConfigureAwait(false))
        {
            await PumpBidirectionalAsync(standardInput, standardOutput, tunnelStream, cancellationToken).ConfigureAwait(false);
        }
    }

    public static async Task PumpBidirectionalAsync(
        Stream standardInput,
        Stream standardOutput,
        Stream tunnelStream,
        CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource pumpCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        Task upload = CopyLoopAsync(standardInput, tunnelStream, pumpCts.Token);
        Task download = CopyLoopAsync(tunnelStream, standardOutput, pumpCts.Token);

        Task completed = await Task.WhenAny(upload, download).ConfigureAwait(false);
        await pumpCts.CancelAsync().ConfigureAwait(false);

        // Observe exceptions from the first completed direction if not cancellation.
        if (completed.IsFaulted && !cancellationToken.IsCancellationRequested)
        {
            await completed.ConfigureAwait(false);
        }
    }

    private static async Task CopyLoopAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[16 * 1024];
        try
        {
            while (true)
            {
                int read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown when the opposite direction reaches EOF.
        }
        catch (ObjectDisposedException)
        {
            // Stream closed during teardown.
        }
    }
}
