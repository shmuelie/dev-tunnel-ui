using DevTunnelUi.Core.Ssh;

namespace DevTunnelUi.Tui.Cli;

internal enum TuiCliMode
{
    Interactive,
    Help,
    Version,
    SshProxy,
}

internal sealed record TuiCliOptions(
    TuiCliMode Mode,
    bool ForceDeviceCode = false,
    bool AllowPlaintextTokenCache = false,
    DtsshProxyOptions? ProxyOptions = null)
{
    public const string CommandName = "devtunnel-ui";
    public const string BuiltInProxyCommandToken = "devtunnel-ui ssh-proxy";

    public static string HelpText => $"""
        {CommandName} — Cross-platform Terminal UI for Microsoft Dev Tunnels

        Usage:
          {CommandName} [options]
          {CommandName} ssh-proxy devtunnel connect <tunnel> [-p|--port <port>] [--connect-timeout <seconds>] [--access-token <jwt>]

        Options:
          -h, --help                         Show this help message and exit.
          -v, --version                      Show version information and exit.
          --device-code                      Default Microsoft sign-in to device-code flow.
          --allow-plaintext-token-cache      Opt in to persisting tokens in a 0600 file when no OS keyring is available.

        Subcommands:
          ssh-proxy                          OpenSSH ProxyCommand stdio bridge (reuses DevTunnelUi.Core DtsshProxyBridge).
        """;

    public static bool TryParse(string[] args, out TuiCliOptions? options, out string? error)
    {
        options = null;
        error = null;

        if (args is null || args.Length == 0)
        {
            options = new TuiCliOptions(TuiCliMode.Interactive);
            return true;
        }

        if (string.Equals(args[0], "ssh-proxy", StringComparison.OrdinalIgnoreCase))
        {
            string[] proxyArgs = args.Length > 1 ? args[1..] : [];
            if (!DtsshProxyOptions.TryParse(proxyArgs, out DtsshProxyOptions? proxyOptions, out string? proxyError)
                || proxyOptions is null)
            {
                error = proxyError ?? "Invalid ssh-proxy arguments.";
                return false;
            }

            options = new TuiCliOptions(TuiCliMode.SshProxy, ProxyOptions: proxyOptions);
            return true;
        }

        bool forceDeviceCode = false;
        bool allowPlaintextCache = false;

        foreach (string rawArg in args)
        {
            switch (rawArg)
            {
                case "-h":
                case "--help":
                case "help":
                    options = new TuiCliOptions(TuiCliMode.Help);
                    return true;

                case "-v":
                case "--version":
                    options = new TuiCliOptions(TuiCliMode.Version);
                    return true;

                case "--device-code":
                    forceDeviceCode = true;
                    break;

                case "--allow-plaintext-token-cache":
                    allowPlaintextCache = true;
                    break;

                default:
                    error = $"Unknown argument '{rawArg}'. Run '{CommandName} --help' for usage.";
                    return false;
            }
        }

        options = new TuiCliOptions(
            TuiCliMode.Interactive,
            ForceDeviceCode: forceDeviceCode,
            AllowPlaintextTokenCache: allowPlaintextCache);
        return true;
    }
}
