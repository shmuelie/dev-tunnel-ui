using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class ConnectTunnelDialogViewModel : ValidatableDialogViewModel
{
    public ConnectTunnelDialogViewModel(string? defaultTunnelId = null, string? defaultClusterId = null)
    {
        TunnelId = defaultTunnelId ?? string.Empty;
        ClusterId = defaultClusterId ?? string.Empty;
        AccessToken = string.Empty;
    }

    [ObservableProperty]
    public partial string TunnelId { get; set; }

    [ObservableProperty]
    public partial string ClusterId { get; set; }

    [ObservableProperty]
    public partial string AccessToken { get; set; }

    partial void OnTunnelIdChanged(string value) => ValidateTunnelId();

    protected override void ValidateAllProperties() => ValidateTunnelId();

    private void ValidateTunnelId()
    {
        string? error = string.IsNullOrWhiteSpace(TunnelId)
            ? "Tunnel ID or name is required."
            : null;
        SetPropertyError(nameof(TunnelId), error);
    }

    public ConnectTunnelResult BuildResult() => new(
        TunnelId.Trim(),
        string.IsNullOrWhiteSpace(ClusterId) ? null : ClusterId.Trim(),
        string.IsNullOrWhiteSpace(AccessToken) ? null : AccessToken.Trim());
}
