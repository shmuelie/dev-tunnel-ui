using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.ViewModels.Abstractions;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class ConnectTunnelDialogViewModel : ObservableValidator
{
    public ConnectTunnelDialogViewModel(string? defaultTunnelId = null, string? defaultClusterId = null)
    {
        TunnelId = defaultTunnelId ?? string.Empty;
        ClusterId = defaultClusterId ?? string.Empty;
        AccessToken = string.Empty;
        ValidationMessage = string.Empty;
    }

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required(ErrorMessage = "Tunnel ID or name is required.")]
    public partial string TunnelId { get; set; }

    [ObservableProperty]
    public partial string ClusterId { get; set; }

    [ObservableProperty]
    public partial string AccessToken { get; set; }

    [ObservableProperty]
    public partial string ValidationMessage { get; set; }

    public bool ValidateAndReport()
    {
        ValidateAllProperties();
        ValidationMessage = HasErrors
            ? string.Join(" ", GetErrors().Select(e => e.ErrorMessage))
            : string.Empty;
        return !HasErrors;
    }

    public ConnectTunnelResult BuildResult() => new(
        TunnelId.Trim(),
        string.IsNullOrWhiteSpace(ClusterId) ? null : ClusterId.Trim(),
        string.IsNullOrWhiteSpace(AccessToken) ? null : AccessToken.Trim());
}
