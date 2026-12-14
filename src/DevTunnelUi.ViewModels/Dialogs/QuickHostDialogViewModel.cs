using CommunityToolkit.Mvvm.ComponentModel;
using DevTunnelUi.ViewModels.Abstractions;
using Microsoft.DevTunnels.Contracts;

namespace DevTunnelUi.ViewModels.Dialogs;

public sealed partial class QuickHostDialogViewModel : ValidatableDialogViewModel
{
    public QuickHostDialogViewModel(string defaultProtocol = TunnelProtocol.Auto)
    {
        ProtocolChoices = [TunnelProtocol.Auto, TunnelProtocol.Http, TunnelProtocol.Https, "ssh"];
        PortsText = "5000";
        TunnelName = string.Empty;
        ValidationMessage = string.Empty;

        int idx = 0;
        for (int i = 0; i < ProtocolChoices.Count; i++)
        {
            if (string.Equals(ProtocolChoices[i], defaultProtocol, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }

        SelectedProtocolIndex = idx;
    }

    public IReadOnlyList<string> ProtocolChoices { get; }

    [ObservableProperty]
    public partial string PortsText { get; set; }

    [ObservableProperty]
    public partial int SelectedProtocolIndex { get; set; }

    [ObservableProperty]
    public partial string TunnelName { get; set; }

    [ObservableProperty]
    public partial bool AllowAnonymous { get; set; }

    partial void OnPortsTextChanged(string value) => ValidatePorts();

    public static ushort[] ParsePortList(string? text) =>
        (text ?? string.Empty)
            .Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => ushort.TryParse(s, out ushort p) && p > 0 ? p : (ushort)0)
            .Where(p => p > 0)
            .Distinct()
            .ToArray();

    protected override void ValidateAllProperties() => ValidatePorts();

    private void ValidatePorts()
    {
        string? error;
        if (string.IsNullOrWhiteSpace(PortsText))
        {
            error = "Enter at least one local port number (1-65535).";
        }
        else if (ParsePortList(PortsText).Length == 0)
        {
            error = "Enter at least one valid port number between 1 and 65535.";
        }
        else
        {
            error = null;
        }

        SetPropertyError(nameof(PortsText), error);
    }

    public QuickHostResult BuildResult() => new(
        ParsePortList(PortsText),
        SelectedProtocolIndex >= 0 && SelectedProtocolIndex < ProtocolChoices.Count
            ? ProtocolChoices[SelectedProtocolIndex]
            : TunnelProtocol.Auto,
        string.IsNullOrWhiteSpace(TunnelName) ? null : TunnelName.Trim(),
        AllowAnonymous);
}
