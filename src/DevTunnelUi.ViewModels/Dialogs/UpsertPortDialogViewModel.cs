using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.Core.Models;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class UpsertPortDialogViewModel : ValidatableDialogViewModel
{
    public UpsertPortDialogViewModel(TunnelPort? existing = null, string defaultProtocol = TunnelProtocol.Auto)
    {
        ProtocolChoices = [TunnelProtocol.Auto, TunnelProtocol.Http, TunnelProtocol.Https, "ssh"];
        Title = existing is null ? "Add Port" : $"Edit Port {existing.PortNumber}";
        IsPortEditable = existing is null;

        if (existing is not null)
        {
            PortNumber = existing.PortNumber;
            SelectedProtocolIndex = ResolveProtocolIndex(existing.Protocol);
            PortName = existing.Name ?? string.Empty;
            Description = existing.Description ?? string.Empty;
            EnableInspection = existing.Options?.IsInspectionEnabled == true;
            HostHeader = existing.Options?.HostHeader ?? string.Empty;
            OriginHeader = existing.Options?.OriginHeader ?? string.Empty;
        }
        else
        {
            PortNumber = 5000;
            SelectedProtocolIndex = ResolveProtocolIndex(defaultProtocol);
            PortName = string.Empty;
            Description = string.Empty;
            HostHeader = string.Empty;
            OriginHeader = string.Empty;
        }

        ValidationMessage = string.Empty;
    }

    public string Title { get; }
    public bool IsPortEditable { get; }
    public IReadOnlyList<string> ProtocolChoices { get; }

    [ObservableProperty]
    public partial double PortNumber { get; set; }

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

    [ObservableProperty]
    public partial string PortName { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; }

    [ObservableProperty]
    public partial bool EnableInspection { get; set; }

    [ObservableProperty]
    public partial string HostHeader { get; set; }

    [ObservableProperty]
    public partial string OriginHeader { get; set; }

    partial void OnPortNumberChanged(double value) => ValidatePortNumber();

    protected override void ValidateAllProperties() => ValidatePortNumber();

    private void ValidatePortNumber()
    {
        string? error = double.IsNaN(PortNumber) || PortNumber < 1 || PortNumber > 65535
            ? "Port number must be between 1 and 65535."
            : null;
        SetPropertyError(nameof(PortNumber), error);
    }

    public UpsertPortRequest BuildRequest() => new()
    {
        PortNumber = (ushort)Math.Clamp((int)PortNumber, 1, 65535),
        Protocol = SelectedProtocolIndex >= 0 && SelectedProtocolIndex < ProtocolChoices.Count
            ? ProtocolChoices[SelectedProtocolIndex]
            : TunnelProtocol.Auto,
        Name = string.IsNullOrWhiteSpace(PortName) ? null : PortName.Trim(),
        Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        IsInspectionEnabled = EnableInspection,
        HostHeader = string.IsNullOrWhiteSpace(HostHeader) ? null : HostHeader.Trim(),
        OriginHeader = string.IsNullOrWhiteSpace(OriginHeader) ? null : OriginHeader.Trim(),
    };

    private int ResolveProtocolIndex(string? protocol)
    {
        for (int i = 0; i < ProtocolChoices.Count; i++)
        {
            if (string.Equals(ProtocolChoices[i], protocol, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }
}
