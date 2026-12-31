using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.Core.Ssh;

public enum SshTunnelAccessLevel
{
    OwnerOnly,
    Shared,
    Anonymous,
}

public sealed record SshTunnelAccessAssessment(
    SshTunnelAccessLevel Level,
    bool BlocksSshHosting,
    bool CanRemoveTunnelAnonymousRule,
    string Title,
    string Message,
    IReadOnlyList<string> NonOwnerPrincipals);

public static class SshTunnelAccessEvaluator
{
    public static SshTunnelAccessAssessment Evaluate(
        Tunnel tunnel,
        ushort? activeSshPort = null,
        bool isSystemServiceMode = false,
        bool? passwordAuthentication = null)
    {
        ArgumentNullException.ThrowIfNull(tunnel);

        TunnelAccessControlEntry[] tunnelEntries = tunnel.AccessControl?.Entries ?? [];
        bool hasTunnelAnonymousDeny = tunnelEntries.Any(IsAnonymousConnectDeny);

        TunnelAccessControlEntry[] tunnelAnonymousAllows = hasTunnelAnonymousDeny
            ? []
            : tunnelEntries.Where(IsAnonymousConnectAllow).ToArray();

        bool hasTunnelAnonymous = tunnelAnonymousAllows.Length > 0;
        bool hasPortAnonymous = false;
        ushort? anonymousPortNumber = null;
        List<TunnelAccessControlEntry> sharedPortEntries = [];

        if (tunnel.Ports is { Length: > 0 })
        {
            foreach (TunnelPort port in tunnel.Ports)
            {
                if (activeSshPort.HasValue && port.PortNumber != activeSshPort.Value)
                {
                    continue;
                }

                TunnelAccessControlEntry[] entries = port.AccessControl?.Entries ?? [];
                if (entries.Length == 0)
                {
                    continue;
                }

                sharedPortEntries.AddRange(entries);

                bool portDenied = hasTunnelAnonymousDeny || entries.Any(IsAnonymousConnectDeny);
                if (!portDenied && entries.Any(IsAnonymousConnectAllow))
                {
                    hasPortAnonymous = true;
                    anonymousPortNumber ??= port.PortNumber;
                }
            }
        }

        string passwordNote = isSystemServiceMode && passwordAuthentication != false
            ? " Windows OpenSSH Server (sshd) allows password authentication by default unless 'PasswordAuthentication no' is configured in sshd_config."
            : string.Empty;

        if (hasTunnelAnonymous || hasPortAnonymous)
        {
            ushort? reportedPort = activeSshPort ?? anonymousPortNumber;
            string scopeLocation = (hasTunnelAnonymous, hasPortAnonymous) switch
            {
                (true, true) when reportedPort.HasValue => $"both the tunnel and port {reportedPort.Value}",
                (true, true) => "both the tunnel and a forwarded port",
                (false, true) when reportedPort.HasValue => $"port {reportedPort.Value}",
                (false, true) => "a forwarded port",
                _ => "this tunnel",
            };

            bool canRemoveTunnelRule = hasTunnelAnonymous
                && !hasPortAnonymous
                && tunnelAnonymousAllows.All(e => !e.IsInherited);

            string remediationHint = canRemoveTunnelRule
                ? " Remove anonymous access below, manage access rules on the Tunnels page, or create a new private owner-only tunnel."
                : " Update the access rules on the Tunnels page or create a new private owner-only tunnel.";

            return new SshTunnelAccessAssessment(
                Level: SshTunnelAccessLevel.Anonymous,
                BlocksSshHosting: true,
                CanRemoveTunnelAnonymousRule: canRemoveTunnelRule,
                Title: "Anonymous access is enabled — SSH hosting blocked",
                Message: $"Anonymous access is enabled on {scopeLocation}, so anyone with the tunnel URL could reach your local sshd.{passwordNote}{remediationHint}",
                NonOwnerPrincipals: ["Anonymous"]);
        }

        List<string> sharedPrincipals = [];
        CollectSharedPrincipals(tunnelEntries, sharedPrincipals);
        CollectSharedPrincipals(sharedPortEntries, sharedPrincipals);

        if (sharedPrincipals.Count > 0)
        {
            string principalList = string.Join(", ", sharedPrincipals);
            return new SshTunnelAccessAssessment(
                Level: SshTunnelAccessLevel.Shared,
                BlocksSshHosting: false,
                CanRemoveTunnelAnonymousRule: false,
                Title: "Selected tunnel is not strictly owner-only",
                Message: $"This tunnel grants access to {principalList}, so those authenticated users can reach your local sshd.{passwordNote} Use Manage Access Control to review rules or create a dedicated private tunnel.",
                NonOwnerPrincipals: sharedPrincipals);
        }

        return new SshTunnelAccessAssessment(
            Level: SshTunnelAccessLevel.OwnerOnly,
            BlocksSshHosting: false,
            CanRemoveTunnelAnonymousRule: false,
            Title: string.Empty,
            Message: string.Empty,
            NonOwnerPrincipals: []);
    }

    public static TunnelAccessControlEntry[] RemoveRemovableTunnelAnonymousEntries(Tunnel tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);
        TunnelAccessControlEntry[] entries = tunnel.AccessControl?.Entries ?? [];
        return entries
            .Where(e => !(IsAnonymousConnectAllow(e) && !e.IsInherited))
            .ToArray();
    }

    public static string FormatPickerSuffix(SshTunnelAccessAssessment assessment) =>
        assessment.Level switch
        {
            SshTunnelAccessLevel.Anonymous => " [Anonymous — blocked]",
            SshTunnelAccessLevel.Shared => " [Shared]",
            _ => string.Empty,
        };

    private static bool IsAnonymousConnectAllow(TunnelAccessControlEntry entry) =>
        !entry.IsDeny
        && entry.Type == TunnelAccessControlEntryType.Anonymous
        && GrantsConnectOrManage(entry);

    private static bool IsAnonymousConnectDeny(TunnelAccessControlEntry entry) =>
        entry.IsDeny
        && entry.Type == TunnelAccessControlEntryType.Anonymous
        && GrantsConnectOrManage(entry);

    private static bool GrantsConnectOrManage(TunnelAccessControlEntry entry)
    {
        if (entry.Scopes is null || entry.Scopes.Length == 0)
        {
            return true;
        }

        foreach (string scope in entry.Scopes)
        {
            if (string.Equals(scope, TunnelAccessScopes.Connect, StringComparison.OrdinalIgnoreCase)
                || string.Equals(scope, TunnelAccessScopes.Manage, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void CollectSharedPrincipals(
        IEnumerable<TunnelAccessControlEntry> entries,
        List<string> destination)
    {
        foreach (TunnelAccessControlEntry entry in entries)
        {
            if (entry.IsDeny
                || entry.Type is TunnelAccessControlEntryType.None or TunnelAccessControlEntryType.Anonymous
                || !GrantsConnectOrManage(entry))
            {
                continue;
            }

            string label = entry.Type switch
            {
                TunnelAccessControlEntryType.Organizations => "Organizations",
                TunnelAccessControlEntryType.Users => "Users",
                TunnelAccessControlEntryType.Groups => "Groups",
                TunnelAccessControlEntryType.Repositories => "Repositories",
                TunnelAccessControlEntryType.PublicKeys => "Public Keys",
                TunnelAccessControlEntryType.IPAddressRanges => "IP Address Ranges",
                _ => entry.Type.ToString(),
            };

            if (!destination.Contains(label, StringComparer.OrdinalIgnoreCase))
            {
                destination.Add(label);
            }
        }
    }
}
