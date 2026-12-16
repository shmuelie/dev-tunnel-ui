using DevTunnelUi.Core.Models;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Abstractions;

public sealed record QuickHostResult(
    ushort[] Ports,
    string Protocol,
    string? TunnelName,
    bool AllowAnonymous);

public sealed record ConnectTunnelResult(
    string TunnelId,
    string? ClusterId,
    string? AccessToken);

public interface IDialogService
{
    Task<CreateTunnelRequest?> ShowCreateTunnelAsync(
        IReadOnlyList<ClusterDetails> clusters,
        string? recommendedClusterId,
        string defaultProtocol);

    Task<UpsertPortRequest?> ShowUpsertPortAsync(
        TunnelPort? existing,
        string defaultProtocol);

    Task<AccessRuleInput?> ShowAddAccessRuleAsync();

    Task<QuickHostResult?> ShowQuickHostAsync(string defaultProtocol);

    Task<ConnectTunnelResult?> ShowConnectTunnelAsync(
        string? defaultTunnelId = null,
        string? defaultClusterId = null);

    Task<string[]?> ShowMintTokenScopesAsync();

    Task<string?> ShowAccessTokenInputAsync();

    Task<SshConfigSaveResult?> ShowSshConfigPreviewAsync(
        string defaultHostAlias,
        string tunnelTarget,
        ushort port,
        string configFilePath,
        string? executablePath = null,
        int? connectTimeoutSeconds = null);

    Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm");
}
